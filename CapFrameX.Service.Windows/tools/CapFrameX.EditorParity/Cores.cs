using System.IO;
using System.Text.Json.Nodes;
using CapFrameX.OSD.Controls;
using CapFrameX.OSD.Integration;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.OverlayEditor;

namespace CapFrameX.EditorParity;

/// <summary>
/// Shows every design with groups of CPU cores on PCs of different processors, the way CapFrameX 1.x does and the way the
/// service does, and compares what the renderer is given: where each tile lies, and which cores each group has.
/// </summary>
/// <remarks>
/// 1.x names the sensors of the PC in what it gives the renderer and the service the place of the core in its group, so a
/// key is compared by the sensor behind it. The labels are those of a design nobody has edited.
/// <para>
/// A group that lies on another tile, as on the cards of 2.0's own designs, stays in its frame there, where 1.x would have it grow
/// out of the card. No design of 1.x has one. Of those the frames and the cores are compared, and not the bars.
/// </para>
/// </remarks>
internal static class Cores
{
    private const FrameMetrics Frames = (FrameMetrics)~0;

    // Sums of fractions of a pixel, which the two do in another order.
    private const double Tolerance = 1e-6;

    /// <summary>Compares all designs on all PCs; says so and returns whether there was no difference.</summary>
    public static bool Compare(string folder)
    {
        var designs = Directory.GetFiles(folder, "*.json").Order(StringComparer.Ordinal)
            .Select(file => (Name: Path.GetFileNameWithoutExtension(file), Json: File.ReadAllText(file)))
            .Concat(Gallery())
            .Where(design => design.Json.Contains("\"role:", StringComparison.Ordinal))
            .ToArray();
        var (compared, groups, cores, changed, onCards) = (0, 0, 0, 0, 0);

        foreach (var (name, json) in designs)
        {
            foreach (var machine in Machine.All)
            {
                var theirs = JsonNode.Parse(OverlayRuntimeSourceBinder.Bind(OverlayRuntimeDesign.Parse("design", name, json), machine.Catalog).TemplateJson)!;
                var text = EditingSession.LayOut(json, machine.Sensors);
                var shown = OverlayDesign.Parse("design", text);
                var sensors = OverlayBinding.Create(shown.Keys, machine.Sensors, Frames, null).Sources;

                // Handing such a design on changes nothing in it.
                if (EditingSession.Fit(json, new OverlayHardware(machine.Sensors, Frames, OverlaySources.Groups(machine.Sensors))).Json != json)
                {
                    Console.WriteLine($"cores: {name} on '{machine.Name}': the import changes the file");

                    return false;
                }

                // What is shown is a design of 1.x as well, and once laid out there is nothing left to do.
                var again = text == json ? json : EditingSession.LayOut(text, machine.Sensors);

                var cards = LiesOnCards(json);
                onCards += cards ? 1 : 0;

                if ((cards ? OnCards(json, text, machine) : DifferenceOf(theirs, JsonNode.Parse(shown.TemplateJson)!, "root", machine, sensors)) is { } difference)
                {
                    Console.WriteLine($"cores: {name} on '{machine.Name}': {difference}");

                    return false;
                }

                if (again != text || text != json && OsdDesignDocument.FromJson(text).ToJson() != text)
                {
                    Console.WriteLine($"cores: {name} on '{machine.Name}': {(again != text ? "another picture the second time" : "1.x would write the design another way")}");

                    return false;
                }

                compared++;
                changed += text != json ? 1 : 0;

                foreach (var tile in OsdDesignDocument.FromJson(text).EnumerateTiles().Where(tile => tile.Kind == "group"))
                {
                    groups++;
                    cores += tile.GroupMembers.Count;
                }
            }
        }

        Console.WriteLine($"cores: {designs.Length} designs on {Machine.All.Count} PCs, {compared} pictures: no difference");
        Console.WriteLine($"  groups {groups}, readings in them {cores}, pictures other than the file {changed}, pictures with the groups on cards {onCards}");

        return compared > 0;
    }

    /// <summary>1.x's gallery, as it is in the file and as the designer turns it into a canvas.</summary>
    private static IEnumerable<(string Name, string Json)> Gallery()
    {
        foreach (var preset in OsdDesignPresets.All)
        {
            var flow = preset.CreateDocument();

            yield return ($"{preset.Name} (flow)", flow.ToJson());

            if (!flow.IsCanvas)
            {
                var canvas = preset.CreateDocument();

                canvas.EnableCanvas();

                yield return ($"{preset.Name} (canvas)", canvas.ToJson());
            }
        }
    }

    private static bool LiesOnCards(string json)
    {
        var document = OsdDesignDocument.FromJson(json);

        return document.IsCanvas && document.EnumerateTiles().Any(tile => tile.Kind == "group"
            && (document.GetParent(tile)?.Children ?? (IEnumerable<OsdDesignTile>)document.Tiles).TakeWhile(other => other != tile).Any(other => document.TileFrame(other).Contains(document.TileFrame(tile))));
    }

    /// <summary>What has to be so of groups on cards: every frame as in the file, the bars inside, and the cores 1.x shows.</summary>
    private static string? OnCards(string json, string text, Machine machine)
    {
        var (file, ours, theirs) = (OsdDesignDocument.FromJson(json), OsdDesignDocument.FromJson(text), OsdDesignDocument.FromJson(json));

        theirs.BindPresetSources(machine.EditorSources);

        foreach (var (was, our, their) in file.EnumerateTiles().Zip(ours.EnumerateTiles(), theirs.EnumerateTiles()))
        {
            if (file.TileFrame(was) != ours.TileFrame(our))
            {
                return $"'{was.Label}' ({was.Kind}) has another frame than in the file";
            }

            if (our.Kind != "group")
            {
                continue;
            }

            if (!our.GroupMembers.Select(member => (member.SourceName, member.Label, member.IsEnabled)).SequenceEqual(their.GroupMembers.Select(member => (member.SourceName, member.Label, member.IsEnabled))))
            {
                return $"{our.GroupKey} has other cores than in 1.x";
            }

            if (our.GroupDisplay == "bar" && ours.GetGroupBarLayout(our).ContentHeight > ours.TileFrame(our).Height - 2 * ours.EffectivePadding(our) + Tolerance)
            {
                return $"the bars of {our.GroupKey} do not fit into their frame";
            }
        }

        return null;
    }

    private static string? DifferenceOf(JsonNode? their, JsonNode? our, string path, Machine machine, IReadOnlyDictionary<string, OverlaySource> sensors)
    {
        switch (their, our)
        {
            case (JsonObject theirs, JsonObject ours):
                foreach (var name in theirs.Select(entry => entry.Key).Union(ours.Select(entry => entry.Key)))
                {
                    // 1.x writes the sensor of each reading with its unit; the service reads it by its meaning.
                    if (name is "key" or "secondaryKey" or "unit" or "secondaryUnit" && !IsCore(ours))
                    {
                        continue;
                    }

                    if (DifferenceOf(theirs[name], ours[name], $"{path}.{name}", machine, sensors) is { } difference)
                    {
                        return difference;
                    }
                }

                return null;

            case (JsonArray theirs, JsonArray ours):
                return theirs.Count != ours.Count
                    ? $"{path} has {theirs.Count} parts in 1.x and {ours.Count} here"
                    : theirs.Select((part, index) => DifferenceOf(part, ours[index], $"{path}[{index}]", machine, sensors)).FirstOrDefault(difference => difference is not null);

            case (JsonValue theirs, JsonValue ours) when theirs.TryGetValue<double>(out var one) && ours.TryGetValue<double>(out var other):
                return Math.Abs(one - other) <= Tolerance ? null : $"{path} is {one} in 1.x and {other} here";

            case (JsonValue theirs, JsonValue ours) when theirs.TryGetValue<string>(out var one) && ours.TryGetValue<string>(out var other):
                return one == other || SensorOf(one) is { } sensor && sensor == Read(other) ? null : $"{path} is '{one}' in 1.x and '{other}' ({Read(other)}) here";

            default:
                return JsonNode.DeepEquals(their, our) ? null : $"{path} is {their?.ToJsonString() ?? "not there"} in 1.x and {our?.ToJsonString() ?? "not there"} here";
        }

        static bool IsCore(JsonObject widget) => ((string?)widget["key"])?.Contains("role:", StringComparison.Ordinal) == true;

        // "avg:10:sensor:…" in a heatmap.
        static string Plain(string key) => key.StartsWith("avg:", StringComparison.Ordinal) ? key[(key.IndexOf(':', 4) + 1)..] : key;

        static string Seconds(string key) => key[..^Plain(key).Length];

        string? SensorOf(string key) => machine.Catalog.FirstOrDefault(source => source.Id == Plain(key)) is { } source ? Seconds(key) + source.Identifier : null;

        string? Read(string key) => sensors.TryGetValue(key, out var source) && source.Kind is OverlaySourceKind.Sensor or OverlaySourceKind.SensorAverage ? Seconds(key) + source.Value : null;
    }
}
