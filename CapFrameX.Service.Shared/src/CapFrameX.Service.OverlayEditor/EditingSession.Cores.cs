using System.Globalization;
using System.Text.RegularExpressions;
using CapFrameX.OSD.Controls;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.OverlayEditor;

// Groups of CPU cores. A design names them by their role ("role:cpu-loads|E"), and how many there are is up to the processor
// it is shown on. 1.x lays such a group out whenever it shows a design (OverlayRuntimeSourceBinder), and once its designer
// opens one nobody has edited (OsdDesignDocument.BindPresetSources); this is the second, which 1.x keeps equal to the first.
//
// A group that needs more room grows there, and what lies below it moves down. That leaves a group that lies on another tile,
// as on the cards of the designs 2.0 ships, hanging out of it. Such a group stays in its frame and its bars get narrower.
internal sealed partial class EditingSession
{
    private const string Role = "role:";

    /// <summary>The narrowest and the lowest bar without a caption that still reads as one, in units of the design.</summary>
    private const double NarrowestBar = 3;
    private const double LowestBar = 6;

    /// <summary>As many readings as the model takes in one group.</summary>
    private const int MaximumMembers = 128;

    /// <summary>Whether a design may have groups of cores, so that somebody has to ask for the sensors.</summary>
    /// <param name="json">The design.</param>
    public static bool NeedsCores(string json) => json.Contains($"\"{Role}", StringComparison.Ordinal);

    /// <summary>Gives the groups of cores of a design the cores of this processor, and the tiles around them their room.</summary>
    /// <param name="json">The design.</param>
    /// <param name="sensors">The sensors of this PC.</param>
    /// <returns>The design to show; the same text where there is nothing to lay out, or no room for it.</returns>
    public static string LayOut(string json, IReadOnlyList<SensorDescriptor> sensors)
    {
        if (sensors.Count == 0 || !NeedsCores(json))
        {
            return json;
        }

        try
        {
            var document = OsdDesignDocument.FromJson(json);

            return LayOut(document, sensors) ? Write(document) : json;
        }
        catch (Exception exception) when (IsRefusal(exception))
        {
            // More cores than the design has room for, or a design 1.x's designer does not open. It is shown as it is.
            return json;
        }
    }

    private static bool LayOut(OsdDesignDocument document, IReadOnlyList<SensorDescriptor> sensors)
    {
        var tiles = document.EnumerateTiles().ToArray();
        var groups = tiles
            .Where(tile => tile.Kind == "group" && IsRole(tile.GroupKey))
            .Select(tile => (Tile: tile, Key: tile.GroupKey, Cores: CoresOf(tile.GroupKey, sensors), Before: tile.GroupMembers.ToArray(),
                Bars: tile.GroupDisplay == "bar" && LiesOnAnother(document, tile) ? document.GetGroupBarLayout(tile) : null))
            // One the editor has laid out on this PC stays as the user left it.
            .Where(group => group.Cores.Count > 0 && !Shows(group.Before, group.Cores))
            .ToArray();

        if (groups.Length == 0)
        {
            return false;
        }

        // The model also finds out how many bars without a size of their own stand in a row. What it is not to touch is out of its sight.
        var others = tiles.Where(tile => IsRole(tile.GroupKey) && !groups.Any(group => group.Bars is null && group.Tile == tile)).Select(tile => (Tile: tile, Key: tile.GroupKey)).ToArray();
        var frames = tiles.Select(tile => (Tile: tile, tile.X, tile.Y, tile.FrameWidth, tile.FrameHeight)).ToArray();
        var canvasHeight = document.CanvasHeight;

        foreach (var (tile, key) in others)
        {
            tile.GroupKey = $"not now:{key}";
        }

        document.BindPresetSources(groups.Where(group => group.Bars is null).SelectMany(group => FamilyOf(group.Key, sensors)).DistinctBy(source => source.Key));

        foreach (var (tile, key) in others)
        {
            tile.GroupKey = key;
        }

        // It makes room for every core, and some may be hidden: that comes after.
        foreach (var (tile, x, y, width, height) in frames)
        {
            (tile.X, tile.Y, tile.FrameWidth, tile.FrameHeight) = (x, y, width, height);
        }

        document.CanvasHeight = canvasHeight;

        foreach (var (tile, key, cores, before, bars) in groups)
        {
            tile.Key = tile.GroupKey = key;
            tile.Unit = cores[0].Unit ?? string.Empty;
            tile.GroupMembers = [.. cores.Select(OsdSourceGroup.CreateMember)];
            TakeOver(tile, before);

            if (bars is null || !StayInFrame(document, tile, bars))
            {
                document.EnsureGroupFits(tile);
            }
        }

        return true;
    }

    /// <summary>Whether something is drawn behind a tile, or behind a container it is in: a card, or a picture behind the whole design.</summary>
    private static bool LiesOnAnother(OsdDesignDocument document, OsdDesignTile tile)
    {
        const double tolerance = .01;

        for (var above = document.IsCanvas ? tile : null; above is not null; above = document.GetParent(above))
        {
            var frame = document.TileFrame(above);

            foreach (var behind in (document.GetParent(above)?.Children ?? (IEnumerable<OsdDesignTile>)document.Tiles).TakeWhile(other => other != above).Select(document.TileFrame))
            {
                if (behind.X <= frame.X + tolerance && behind.Y <= frame.Y + tolerance && behind.Right >= frame.Right - tolerance && behind.Bottom >= frame.Bottom - tolerance)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Gives the bars of a group the room they had together, in as few rows as they can be read in.</summary>
    /// <param name="document">The design.</param>
    /// <param name="tile">The group with the cores of this processor.</param>
    /// <param name="before">How its bars lay with the cores of the file.</param>
    /// <returns>Whether there is enough of it.</returns>
    private static bool StayInFrame(OsdDesignDocument document, OsdDesignTile tile, GroupBarLayout before)
    {
        var now = document.GetGroupBarLayout(tile);
        var (gap, caption) = (now.Gap, now.CellHeight - now.TrackHeight);
        var frame = document.TileFrame(tile);
        var padding = 2 * document.EffectivePadding(tile);
        var width = frame.Width - padding;
        var height = Math.Min(before.GridHeight, frame.Height - padding - (now.ContentHeight - now.GridHeight));

        // Bars somebody made narrower than the tile stay as they are while they fit.
        if (tile.GroupBarWidth is not null && before.Columns * (before.EffectiveWidth + gap) < width && now.GridHeight <= height + .001)
        {
            return true;
        }

        var sections = tile.GroupMembers.Where(member => member.IsEnabled)
            .GroupBy(member => tile.GroupByCoreType == true ? OsdSourceGroup.NormalizeCoreType(member.CoreType) : null).Select(section => section.Count()).ToArray();
        var narrowest = NarrowestBarOf(tile);

        // Fewer columns are wider bars, so of those that make the same number of rows the fewest are wanted.
        foreach (var (rows, columns) in Enumerable.Range(1, sections.Max())
            .Select(columns => (Rows: sections.Sum(count => (count + columns - 1) / columns), Columns: columns))
            .GroupBy(choice => choice.Rows).Select(choices => choices.MinBy(choice => choice.Columns)).OrderBy(choice => choice.Rows))
        {
            var bar = (Width: (width - (gap * (columns - 1))) / columns, Height: ((height - (gap * (rows - 1))) / rows) - caption);

            if (bar.Width < narrowest || bar.Height < Math.Min(LowestBar, before.TrackHeight))
            {
                continue;
            }

            // The model counts the columns itself while its bars are not narrower than it takes them.
            tile.GroupBarWidth = null;
            tile.GroupColumns = Math.Min(columns, 32);

            if (Math.Abs(bar.Height - now.TrackHeight) > .001)
            {
                tile.GroupBarHeight = bar.Height;
            }

            if (document.GetGroupBarLayout(tile) is var drawn && (drawn.Columns != columns || Math.Abs(drawn.EffectiveWidth - bar.Width) > .001))
            {
                tile.GroupBarWidth = bar.Width;
            }

            return true;
        }

        return false;
    }

    /// <summary>As narrow as a bar can be without its captions being cut off, as 1.x reckons it.</summary>
    private static double NarrowestBarOf(OsdDesignTile tile)
    {
        var label = tile.GroupShowLabels == false ? 0 : tile.GroupMembers.Where(member => member.IsEnabled).Max(member => member.Label?.Length ?? 0);
        var format = string.Create(CultureInfo.InvariantCulture, $"F{tile.Digits}");
        var value = tile.GroupShowValues == false ? 0
            : Math.Max(tile.Minimum.ToString(format, CultureInfo.InvariantCulture).Length, tile.Maximum.ToString(format, CultureInfo.InvariantCulture).Length) + (tile.Unit?.Length ?? 0) + 1;

        return label + value == 0 ? NarrowestBar
            : tile.GroupBarOrientation == "vertical" ? (Math.Max(label, value) * 6.6) + 2
            : ((label + value + 1) * 8) + 12;
    }

    private static bool IsRole(string? groupKey) => groupKey?.StartsWith(Role, StringComparison.Ordinal) == true;

    /// <summary>The cores a group stands for on this PC; none where 1.x would leave the group as it is.</summary>
    /// <param name="groupKey">What the design writes for them: <c>role:cpu-loads|P</c>.</param>
    /// <param name="sensors">The sensors of this PC.</param>
    internal static IReadOnlyList<OsdTelemetrySource> CoresOf(string groupKey, IReadOnlyList<SensorDescriptor> sensors)
    {
        var type = OsdSourceGroup.CoreTypeOf(groupKey, out _);

        return
        [
            .. FamilyOf(groupKey, sensors)
                .Where(source => type is null || OsdSourceGroup.NormalizeCoreType(source.CoreType) == type)
                .Select((source, index) => new OsdTelemetrySource
                {
                    Key = string.Create(CultureInfo.InvariantCulture, $"{groupKey}/{index + 1}"),
                    Name = source.Name,
                    Unit = source.Unit,
                    CoreType = source.CoreType,
                    CoreIndex = source.CoreIndex,
                    ThreadIndex = source.ThreadIndex,
                }),
        ];
    }

    /// <summary>The readings of every core of a family, as the model takes them from the telemetry of a PC.</summary>
    private static IReadOnlyList<OsdTelemetrySource> FamilyOf(string groupKey, IReadOnlyList<SensorDescriptor> sensors)
    {
        OsdSourceGroup.CoreTypeOf(groupKey, out var role);

        var family = role[Role.Length..];
        var readings = OverlayBinding.CoresOf(family, sensors);

        // One reading is no group, as in 1.x.
        return readings.Count < 2 ? [] :
        [
            .. readings.Take(MaximumMembers).Select((reading, index) => new OsdTelemetrySource
            {
                Key = string.Create(CultureInfo.InvariantCulture, $"{role}/{index + 1}"),
                Name = reading.Sensor.Name,
                Unit = reading.Sensor.Unit,
                Category = "CPU",
                DeviceKey = "cpu",
                GroupKey = family,
                GroupOrder = index,
                CoreType = string.IsNullOrEmpty(reading.Core.CoreType) ? null : reading.Core.CoreType,
                CoreIndex = reading.Core.Core,
                ThreadIndex = reading.Core.Thread,
                IsAvailable = true,
            }),
        ];
    }

    /// <summary>Whether a group has these cores already, each under its name here.</summary>
    private static bool Shows(OsdGroupMember[] members, IReadOnlyList<OsdTelemetrySource> cores) =>
        members.Length == cores.Count && members.Zip(cores).All(pair => pair.First.Key == pair.Second.Key
            && pair.First.SourceName == pair.Second.Name
            && OsdSourceGroup.NormalizeCoreType(pair.First.CoreType) == OsdSourceGroup.NormalizeCoreType(pair.Second.CoreType)
            && pair.First.CoreIndex == pair.Second.CoreIndex
            && pair.First.ThreadIndex == pair.Second.ThreadIndex);

    /// <summary>
    /// Whether a member only keeps the place of a core and is none of some processor: "Preview core 1 · waiting for an unambiguous
    /// hardware group" in a shipped design, "CPU thread 1" in a template.
    /// </summary>
    private static bool IsStandIn(OsdGroupMember member) => member.SourceName is null || OverlayBinding.CoreNamed(member.SourceName) is null;

    /// <summary>
    /// What a user did to the cores of another processor, by the rules of 1.x's import: the core of the same name keeps its
    /// label and whether it is shown, and a type of core of which nothing was shown is not shown here either.
    /// </summary>
    private static void TakeOver(OsdDesignTile tile, OsdGroupMember[] before)
    {
        var known = before.GroupBy(member => IsStandIn(member) ? member.Key : member.SourceName, StringComparer.Ordinal).ToDictionary(named => named.Key, named => named.First(), StringComparer.Ordinal);
        var hidden = before.GroupBy(member => OsdSourceGroup.NormalizeCoreType(member.CoreType) ?? string.Empty, StringComparer.Ordinal)
            .Where(type => type.All(member => !member.IsEnabled)).Select(type => type.Key).ToHashSet(StringComparer.Ordinal);
        var numbered = before.Where(member => member.IsEnabled).All(member => int.TryParse(member.Label, NumberStyles.None, CultureInfo.InvariantCulture, out _));

        for (var index = 0; index < tile.GroupMembers.Count; index++)
        {
            var member = tile.GroupMembers[index];
            var old = known.GetValueOrDefault(member.SourceName) ?? known.GetValueOrDefault(member.Key);

            member.IsEnabled = old?.IsEnabled ?? !hidden.Contains(OsdSourceGroup.NormalizeCoreType(member.CoreType) ?? string.Empty);

            if (numbered)
            {
                member.Label = (index + 1).ToString(CultureInfo.InvariantCulture);
            }
            else if (old is not null && !DefaultLabel().IsMatch(old.Label ?? string.Empty))
            {
                member.Label = old.Label;
            }
        }

        if (!tile.GroupMembers.Any(member => member.IsEnabled))
        {
            tile.GroupMembers[0].IsEnabled = true;
        }
    }

    /// <summary>The labels the model gives a core: "P C1 T2", and "C1" in a shipped design.</summary>
    [GeneratedRegex(@"^(?:(?:P|E|LP-E|D|LP) )?(?:C\d+(?: T\d+)?|T\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex DefaultLabel();
}

/// <summary>Lays designs out with 1.x's model.</summary>
internal sealed class CoreLayout : IOverlayCoreLayout
{
    /// <inheritdoc />
    public string LayOut(string json, IReadOnlyList<SensorDescriptor> sensors) => EditingSession.LayOut(json, sensors);
}
