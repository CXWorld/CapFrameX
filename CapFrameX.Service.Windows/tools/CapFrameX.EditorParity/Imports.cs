using System.IO;
using CapFrameX.OSD.Controls;
using CapFrameX.OSD.Integration;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.OverlayEditor;
using CapFrameX.View.OverlayDesignAuthoring;

namespace CapFrameX.EditorParity;

/// <summary>
/// Hands designs from one PC to another through the import of CapFrameX 1.x and through that of the service, and compares
/// what each tile then reads there.
/// </summary>
/// <remarks>
/// 1.x writes the sensors of the new PC into the design, the service the meaning of a reading where it has one, so the files
/// differ and the sensors behind them do not. A group of cores it writes by its role, which is compared as it is shown there.
/// Where 1.x finds nothing, the service may still find something: a reading by its meaning on a device of another maker, and
/// every core of a processor whose cores are of other types.
/// </remarks>
internal static class Imports
{
    private const FrameMetrics Frames = (FrameMetrics)~0;

    /// <summary>Compares the imports of all pairs of PCs; says so and returns whether there was no difference.</summary>
    public static bool Compare(string folder)
    {
        var shipped = Directory.GetFiles(folder, "*.json").Order(StringComparer.Ordinal)
            .Select(file => (Name: Path.GetFileNameWithoutExtension(file), Json: File.ReadAllText(file)))
            .Where(file => Opens(file.Json))
            .ToArray();
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var machines = Machine.All;

        for (var from = 0; from < machines.Count; from++)
        {
            var source = machines[from];
            var own = OwnDesigns(source).ToArray();

            // What a user of 1.x has who opened a shipped design there: one that names that PC's sensors.
            var bound = shipped.Select(design => (design.Name, Json: Bound(design.Json, source))).ToArray();

            for (var to = 0; to < machines.Count; to++)
            {
                // The shipped designs hold pictures; two other PCs for each will do.
                foreach (var (name, json) in to == (from + 1) % machines.Count || to == (from + 6) % machines.Count ? own.Concat(bound) : own)
                {
                    if (DifferenceOf(json, machines[to], counts) is { } difference)
                    {
                        Console.WriteLine($"import: {name} from '{source.Name}' to '{machines[to].Name}': {difference}");

                        return false;
                    }

                    Count(counts, "designs");
                }
            }
        }

        Console.WriteLine($"import: {counts["designs"]} designs between {machines.Count} PCs: no difference");
        Console.WriteLine($"  {string.Join(", ", counts.Where(entry => entry.Key != "designs").Select(entry => $"{entry.Key} {entry.Value}"))}");

        return true;
    }

    private static string? DifferenceOf(string json, Machine target, SortedDictionary<string, int> counts)
    {
        var before = OsdDesignDocument.FromJson(json).EnumerateTiles().ToArray();
        var old = OverlayDesignImportMapper.Map(OsdDesignDocument.FromJson(json), target.Catalog);
        var theirs = OsdDesignDocument.FromJson(old.DesignJson).EnumerateTiles().ToArray();
        var fit = EditingSession.Fit(json, new OverlayHardware(target.Sensors, Frames, OverlaySources.Groups(target.Sensors)));
        var document = OsdDesignDocument.FromJson(fit.Json);

        if (document.ToJson() != fit.Json)
        {
            return "1.x would write the design another way";
        }

        var shownHere = OsdDesignDocument.FromJson(EditingSession.LayOut(fit.Json, target.Sensors));
        var ours = shownHere.EnumerateTiles().ToArray();
        var alike = true;
        var written = document.EnumerateTiles().ToArray();

        for (var index = 0; index < before.Length; index++)
        {
            var (was, their, our) = (before[index], theirs[index], ours[index]);
            var what = $"tile {index} '{was.Label}'";

            if (was.Kind is "metric" or "bar" or "gauge")
            {
                if (Reading(was.Key, their.Key, our.Key) is { } wrong)
                {
                    return $"{what}: {wrong}";
                }

                if (!string.IsNullOrEmpty(was.SecondaryKey) && Reading(was.SecondaryKey, their.SecondaryKey, our.SecondaryKey) is { } second)
                {
                    return $"{what}, second reading: {second}";
                }
            }
            else if (was.Kind == "group" && (Kept(was, written[index]) ?? Group(was, their, our)) is { } wrong)
            {
                return $"{what}: {wrong}";
            }
        }

        // With the same cores in every group the picture is the same as well.
        if (alike && Differences().FirstOrDefault(difference => difference is not null) is { } moved)
        {
            return moved;
        }

        Count(counts, alike ? "designs with the picture of 1.x" : "designs with other groups than in 1.x");

        return null;

        IEnumerable<string?> Differences()
        {
            var theirDocument = OsdDesignDocument.FromJson(old.DesignJson);

            foreach (var (their, our) in theirDocument.EnumerateTiles().Zip(ours))
            {
                yield return shownHere.IsCanvas && theirDocument.TileFrame(their) != shownHere.TileFrame(our)
                    ? $"'{our.Label}' ({our.Kind}) is at {theirDocument.TileFrame(their)} in 1.x and at {shownHere.TileFrame(our)} here" : null;

                if (our is { Kind: "group", GroupDisplay: "bar" } && (theirDocument.GetGroupBarLayout(their), shownHere.GetGroupBarLayout(our)) is var (one, other)
                    && (one.Columns, one.Rows, one.EffectiveWidth, one.TrackHeight) != (other.Columns, other.Rows, other.EffectiveWidth, other.TrackHeight))
                {
                    yield return $"the bars of '{our.Label}' stand in {one.Rows} x {one.Columns} of {one.EffectiveWidth} in 1.x and in {other.Rows} x {other.Columns} of {other.EffectiveWidth} here";
                }
            }
        }

        string? Reading(string was, string their, string our)
        {
            var here = target.Catalog.FirstOrDefault(source => source.Id == their);
            var device = here?.HardwareName;
            var read = OverlayBinding.Create([our], target.Sensors, Frames, device).Sources.GetValueOrDefault(our);

            if (here is null)
            {
                // A reading every PC has, or one 1.x has nothing for.
                if (!OverlayDesignImportMapper.IsHardwareKey(was))
                {
                    Count(counts, "readings by meaning");

                    return our == was ? null : $"reads {our} instead of {was}";
                }

                if (read.Value is null && !fit.Import.Missing.Any(missing => missing.Reading == OverlaySources.NameOf(our)))
                {
                    return $"{our} in place of {was} reads nothing, and the service does not say so";
                }

                if (our == was)
                {
                    Count(counts, "readings nothing stands for");

                    return null;
                }

                // Of two cards alike 1.x takes none. The service names the model, which is then the card the game runs on.
                if (OverlaySensorSources.TryParseSensorId(our, out var model, out var wasType, out var wasName) && target.Devices.Count(device => device.Name == model) > 1
                    && target.Sensors.Any(sensor => sensor.Id == read.Value && sensor.Name == wasName && sensor.Type == wasType))
                {
                    Count(counts, "sensors of either of two cards alike");

                    return null;
                }

                Count(counts, "readings by meaning of another maker's device");

                return OverlaySensorSources.TryParseSensorId(was, out var hardware, out var type, out var sensor)
                    && OverlaySemanticKeys.FindRule(KindOf(before, hardware), type, sensor)?.Key == our
                        ? null
                        : $"1.x finds nothing for {was}, and the service {our}";
            }

            // 1.x has bound what the design read by its meaning; the service leaves that.
            Count(counts, OverlayDesignImportMapper.IsHardwareKey(was) ? our.StartsWith("sensor:", StringComparison.Ordinal) ? "sensors by name" : "sensors by their meaning" : "readings by meaning");

            return target.Sensors.FirstOrDefault(sensor => sensor.Id == read.Value) is { } found
                && found.HardwareName == here.HardwareName && found.Name == here.Name && string.Equals(found.Type, here.SensorType, StringComparison.OrdinalIgnoreCase)
                    ? null
                    : $"{was} is {here.HardwareName}/{here.SensorType}/{here.Name} in 1.x and {our} ({read.Value ?? "nothing"}) here";
        }

        // The number of cores, their names and which are hidden stay in the file; only whose they are is written in another way.
        // A type of core that is hidden beside the one that is shown goes: the group is one of that type then.
        static string? Kept(OsdDesignTile was, OsdDesignTile now) =>
            was.GroupMembers.Where(member => now.GroupKey.Split('|') is not ["role:cpu-loads" or "role:cpu-clocks" or "role:cpu-effective-clocks" or "role:cpu-temperatures" or "role:cpu-core-power", var type] || member.CoreType == type)
                .Select(Told).SequenceEqual(now.GroupMembers.Select(Told)) && (was.X, was.Y, was.FrameWidth, was.FrameHeight) == (now.X, now.Y, now.FrameWidth, now.FrameHeight)
                ? null
                : "the import changes more of the group than its readings";

        static (string, string, string, int?, int?, bool) Told(OsdGroupMember member) =>
            (member.Label, member.SourceName, member.CoreType, member.CoreIndex, member.ThreadIndex, member.IsEnabled);

        string? Group(OsdDesignTile was, OsdDesignTile their, OsdDesignTile our)
        {
            var names = their.GroupMembers.Where(member => member.IsEnabled).Select(member => target.Catalog.FirstOrDefault(source => source.Id == member.Key)?.Name).ToArray();
            var bound = OverlayBinding.Create(our.GroupMembers.Select(member => member.Key), target.Sensors, Frames, null).Sources;
            var shown = our.GroupMembers.Where(member => member.IsEnabled)
                .Select(member => target.Sensors.FirstOrDefault(sensor => sensor.Id == bound.GetValueOrDefault(member.Key).Value)?.Name).ToArray();

            var types = was.GroupMembers.Where(member => member.IsEnabled).Select(member => member.CoreType).ToHashSet();
            var every = was.GroupMembers.All(member => types.Contains(member.CoreType)) && (types.Count > 1 || types.Contains(null)) && our.GroupKey.Split('|').Length == 1;

            if (names.All(name => name is not null))
            {
                // 1.x keeps to the types of core there were. Every core of that processor is every core of this one.
                var more = every && our.GroupMembers.Any(member => !types.Contains(member.CoreType));

                Count(counts, more ? "groups of every core, also of a type there was none of" : "groups");
                alike &= !more;

                return shown.ToHashSet().SetEquals(names) || more && shown.ToHashSet().IsProperSupersetOf(names) ? null : $"1.x shows {string.Join(", ", names)} and the service {string.Join(", ", shown)} of {our.GroupKey}";
            }

            // 1.x leaves the group as it came where it finds nothing.
            alike = false;

            if (shown.Contains(null))
            {
                Count(counts, "groups nothing stands for");

                return fit.Import.Missing.Any(missing => missing.Tile == our.Label) ? null : "has no readings, and the service does not say so";
            }

            // The same types of core of a processor of another maker.
            if (types.SetEquals(our.GroupMembers.Where(member => member.IsEnabled).Select(member => member.CoreType)))
            {
                Count(counts, "groups of the same cores of another maker's processor");

                return null;
            }

            var hidden = was.GroupMembers.Select(member => member.CoreType).ToHashSet();
            hidden.ExceptWith(types);

            // 1.x takes no group of which it misses a type. Here it shows the cores there are, but for the types it hides.
            if (types.Count > 1 && hidden.Count > 0 && our.GroupMembers.All(member => member.IsEnabled != hidden.Contains(member.CoreType)))
            {
                Count(counts, "groups of every core but the types they hide");

                return null;
            }

            Count(counts, "groups of every core");

            // Only a group that showed every type of core there is one of every core here.
            return every
                ? null
                : $"1.x finds nothing for {was.GroupKey}, and the service {our.GroupKey}";
        }
    }

    private static OverlayDeviceKind KindOf(IEnumerable<OsdDesignTile> tiles, string hardware)
    {
        var names = tiles.SelectMany(tile => (string[])[tile.Key, tile.SecondaryKey, .. tile.GroupMembers?.Select(member => member.Key) ?? []])
            .Select(key => OverlaySensorSources.TryParseSensorId(key, out var device, out _, out var sensor) && device == hardware ? sensor : null)
            .Where(name => name is not null);

        return OverlaySensorSources.InferDeviceKind(hardware, names!);
    }

    private static bool Opens(string json)
    {
        try
        {
            OsdDesignDocument.FromJson(json);

            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string Bound(string json, Machine machine)
    {
        var document = OsdDesignDocument.FromJson(json);

        document.BindPresetSources(machine.EditorSources);

        return document.ToJson();
    }

    /// <summary>Designs that read every sensor of a PC, device by device and all together, and its cores in every way a group can show them.</summary>
    private static IEnumerable<(string Name, string Json)> OwnDesigns(Machine machine)
    {
        foreach (var device in machine.Devices)
        {
            yield return ($"the sensors of {device.Name}", Of(Readings(source => source.HardwareName == device.Name)));
        }

        yield return ("the sensors of every device", Of(machine.Devices.SelectMany(device => Readings(source => source.HardwareName == device.Name).Take(60 / machine.Devices.Count))));

        var groups = OsdSourceGroup.Build(machine.EditorSources);

        yield return ("the groups of cores", Of(groups.Select(group => group.CreateTile(1))));
        yield return ("groups with their first reading alone", Of(groups.Select(group => Hiding(group.CreateTile(1), member => member != 0))));
        yield return ("groups with every second reading", Of(groups.Select(group => Hiding(group.CreateTile(1), member => member % 2 == 1))));

        foreach (var type in groups.SelectMany(group => group.Sources).Select(source => source.CoreType).Where(type => type is not null).Distinct().ToArray())
        {
            var typed = groups.Where(group => group.Sources.Any(source => source.CoreType == type)).ToArray();

            yield return ($"groups of {type}-cores", Of(typed.Select(group => Narrowed(group, type))));
            yield return ($"groups with the {type}-cores hidden", Of(typed.Where(group => group.Sources.Any(source => source.CoreType != type))
                .Select(group => HidingType(group.CreateTile(1), type))));
        }

        IEnumerable<OsdDesignTile> Readings(Func<OverlayTelemetrySource, bool> chosen) => machine.Catalog.Where(chosen).Take(60)
            .Select((source, index) => new OsdDesignTile { Kind = index % 3 == 1 ? "bar" : "metric", Label = source.Name, Key = source.Id, Unit = source.Unit });

        static string Of(IEnumerable<OsdDesignTile> tiles)
        {
            var document = new OsdDesignDocument { Name = "Handed over", Columns = 2, Width = 900 };

            // A design needs a tile; this one reads what every PC has.
            document.Tiles.Add(new OsdDesignTile { Kind = "metric", Label = "FPS", Key = "fps", Unit = "FPS" });

            foreach (var tile in tiles)
            {
                document.Tiles.Add(tile);
            }

            return document.ToJson();
        }

        static OsdDesignTile Hiding(OsdDesignTile tile, Func<int, bool> hidden)
        {
            for (var index = 0; index < tile.GroupMembers.Count; index++)
            {
                tile.GroupMembers[index].IsEnabled = !hidden(index);
            }

            return tile;
        }

        static OsdDesignTile HidingType(OsdDesignTile tile, string? type)
        {
            foreach (var member in tile.GroupMembers)
            {
                member.IsEnabled = member.CoreType != type;
            }

            return tile;
        }

        static OsdDesignTile Narrowed(OsdSourceGroup group, string? type)
        {
            var tile = group.CreateTile(1);

            tile.Key = tile.GroupKey = $"{group.Key}|{type}";
            tile.GroupMembers = [.. tile.GroupMembers.Where(member => member.CoreType == type)];

            return tile;
        }
    }

    private static void Count(SortedDictionary<string, int> counts, string what) => counts[what] = counts.GetValueOrDefault(what) + 1;
}
