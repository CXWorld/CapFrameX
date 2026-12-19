using System.Windows;
using CapFrameX.OSD.Controls;
using CapFrameX.Service.Contracts.Overlay;

namespace CapFrameX.EditorParity;

/// <summary>What became of a step.</summary>
/// <param name="What">What was done, for the summary; <c>null</c> when nothing was.</param>
/// <param name="Refusal">Why the service did not do it.</param>
/// <param name="Difference">What the two did differently before the designs are compared.</param>
internal readonly record struct Step(string? What, string? Refusal = null, string? Difference = null);

/// <summary>One sort of thing that is done in both editors.</summary>
internal abstract class Comparison
{
    /// <summary>Does something at random on the level that was entered, in both.</summary>
    /// <param name="random">Says what.</param>
    /// <param name="window">The window, on that level.</param>
    /// <param name="service">The session.</param>
    /// <param name="level">The path of the level; empty for the design itself.</param>
    public abstract Step Next(Random random, DesignerWindow window, ServiceSession service, string level);

    protected static string PathOf(string level, int index) => level.Length == 0 ? $"{index}" : $"{level}/{index}";

    protected static OverlayFrameDto Dto(Rect frame) => new(frame.X, frame.Y, frame.Width, frame.Height);

    protected static double Round(double value) => Math.Round(value, 2);
}

/// <summary>Moves, copies, resizes, nudges, duplicates and removes tiles.</summary>
internal sealed class Gestures : Comparison
{
    /// <summary>A design with more tiles gets no further ones.</summary>
    private const int Many = 40;

    /// <inheritdoc />
    public override Step Next(Random random, DesignerWindow window, ServiceSession service, string level)
    {
        if (window.Tiles.Count == 0)
        {
            return default;
        }

        var index = random.Next(window.Tiles.Count);
        var tile = window.Tiles[index];
        var path = PathOf(level, index);
        var frame = window.Document.TileFrame(tile);

        // Mostly a little, where other tiles catch it.
        var reach = random.Next(3) == 0 ? 500 : 40;
        var by = new Vector(Round((random.NextDouble() - .5) * reach), Round((random.NextDouble() - .5) * reach));
        var free = random.Next(4) == 0;
        var full = window.Document.EnumerateTiles().Count() > Many;

        window.Select(tile);

        return random.Next(8) switch
        {
            0 or 1 or 2 => Move(window, service, tile, path, frame, by, free, copy: !full && random.Next(4) == 0),
            3 or 4 => Resize(window, service, tile, path, frame, by, free, horizontal: random.Next(2) == 0),
            5 when !full => Both($"duplicate {tile.Kind}", window.Duplicate, service, new(OverlayEditOperations.DuplicateTile, path)),
            6 => Both($"remove {tile.Kind}", () => window.Remove(tile), service, new(OverlayEditOperations.RemoveTile, path)),
            _ => Nudge(window, service, tile, path, new Vector(Math.Round(by.X), Math.Round(by.Y))),
        };
    }

    private static Step Move(DesignerWindow window, ServiceSession service, OsdDesignTile tile, string path, Rect frame, Vector by, bool free, bool copy)
    {
        var what = $"{(copy ? "copy" : "move")} {tile.Kind}";
        var point = frame.TopLeft + by;
        var held = window.Held(tile);

        // The service is asked for a tile that cannot be moved as well, but the window not.
        if (tile.Locked == true)
        {
            return new Step($"{what}, locked", service.Edit(new(OverlayEditOperations.PlaceTile, path, Frame: Dto(frame), Copy: copy)));
        }

        var theirs = window.Drag(held, point, copy, free);
        var ours = service.Snap(new OverlaySnapRequest(path, OverlayGestures.Move, new(point.X, point.Y, frame.Width, frame.Height), 6, free, copy), out var refusal);

        if (ours is null || theirs.DifferenceTo(ours) is { })
        {
            return new Step(what, refusal, ours is null ? $"the service does not say where it lands: {refusal}" : theirs.DifferenceTo(ours));
        }

        window.Drop(held, point, copy);

        // A tile that comes back to its place is let go and nothing more.
        return new Step(what, ours.Frame == frame ? null : service.Edit(new(OverlayEditOperations.PlaceTile, path, Frame: Dto(ours.Frame), Copy: copy)));
    }

    private static Step Resize(DesignerWindow window, ServiceSession service, OsdDesignTile tile, string path, Rect frame, Vector by, bool free, bool horizontal)
    {
        var what = $"{(horizontal ? "widen" : "heighten")} {tile.Kind}";

        if (window.Resize(frame, horizontal, by, free) is not { } theirs)
        {
            return default;
        }

        var wanted = horizontal ? new OverlayFrameDto(frame.X, frame.Y, frame.Width + by.X, frame.Height) : new OverlayFrameDto(frame.X, frame.Y, frame.Width, frame.Height + by.Y);
        var ours = service.Snap(new OverlaySnapRequest(path, horizontal ? OverlayGestures.Width : OverlayGestures.Height, wanted, 6, free), out var refusal);

        if (ours is null || theirs.DifferenceTo(ours) is { })
        {
            return new Step(what, refusal, ours is null ? $"the service does not say where it lands: {refusal}" : theirs.DifferenceTo(ours));
        }

        window.EndResize(horizontal);

        return new Step(what, ours.Frame == frame ? null : service.Edit(new(OverlayEditOperations.PlaceTile, path, Frame: Dto(ours.Frame))));
    }

    private static Step Nudge(DesignerWindow window, ServiceSession service, OsdDesignTile tile, string path, Vector by) =>
        Both($"nudge {tile.Kind}", () => window.Nudge(by), service, new(OverlayEditOperations.Nudge, path, X: by.X, Y: by.Y));

    private static Step Both(string what, Action window, ServiceSession service, OverlayEditOperation operation)
    {
        window();

        return new Step(what, service.Edit(operation));
    }
}

/// <summary>Changes the fields of the inspector.</summary>
internal sealed class Fields : Comparison
{
    private static readonly string[] Kinds = ["metric", "text", "chart", "bar", "gauge", "runHistory"];

    /// <inheritdoc />
    public override Step Next(Random random, DesignerWindow window, ServiceSession service, string level)
    {
        if (window.Tiles.Count == 0)
        {
            return default;
        }

        var index = random.Next(window.Tiles.Count);
        var tile = window.Tiles[index];

        // Neither editor offers the fields of a locked tile.
        if (tile.Locked == true || Choose(random, tile) is not { } change)
        {
            return default;
        }

        var (field, value) = change;
        var path = PathOf(level, index);

        window.Select(tile);

        // The window's list has the two directions with a capital.
        window.SetField(tile, field, field == "orientation" ? (string)value! == "vertical" ? "Vertical" : "Horizontal" : value);

        return new Step($"{field} of {tile.Kind}", service.Edit(field is "copyStyle" or "resetColors" ? new(field, path) : ServiceSession.Update(path, field, value)));
    }

    /// <summary>A field that tile has, and a value that may be too large for it.</summary>
    private static (string Field, object? Value)? Choose(Random random, OsdDesignTile tile)
    {
        var isNumber = tile.Kind is "metric" or "bar" or "gauge";
        var hasRange = tile.Kind is "bar" or "gauge";

        return random.Next(14) switch
        {
            0 when Kinds.Contains(tile.Kind) => ("kind", Kinds[random.Next(Kinds.Length)]),
            1 => ("label", $"L{random.Next(100)}"),
            2 or 3 or 4 => Color(),
            5 => ("padding", Maybe(Number(0, 45))),
            6 => ("borderWidth", Maybe(Number(0, 40))),
            7 => (random.Next(2) == 0 ? "copyStyle" : "resetColors", null),
            8 when tile.Kind is "metric" or "text" or "icon" or "runHistory" => ("valueSize", Number(6, 140)),
            8 when tile.Kind == "gauge" => ("gaugeValueSize", Maybe(Number(6, 140))),
            9 when isNumber => random.Next(2) == 0 ? ("digits", random.Next(5)) : ("unit", $"u{random.Next(9)}"),
            9 when tile.Kind == "text" => ("text", $"T\n{random.Next(9)}"),
            10 when hasRange => (random.Next(2) == 0 ? "minimum" : "maximum", Number(-50, 200)),
            10 when tile.Kind == "metric" => ("labelPosition", One("top", "left", "bottom", "none")),
            11 when tile.Kind == "bar" && random.Next(2) == 0 => ("orientation", tile.IsVerticalBar ? "horizontal" : "vertical"),
            11 when tile.Kind == "bar" && !tile.IsVerticalBar => ("thickness", Number(1, 140)),
            11 when tile.Kind == "gauge" => (One("startAngle", "sweepAngle", "thickness"), Maybe(Number(1, 380))),
            11 when tile.Kind == "metric" => (One("labelSize", "unitSize", "valueScale"), Maybe(Number(1, 80))),
            12 when hasRange => ("showValue", random.Next(2) == 0),
            12 when tile.Kind is "metric" or "text" => ("align", Maybe(One("left", "center", "right"))),
            12 when tile.Kind == "image" => ("opacity", Number(0, 1)),
            13 when tile.Kind == "metric" => ("valueFormat", Maybe(One("number", "duration"))),
            13 when tile.Kind == "image" => ("fit", One("contain", "cover", "stretch")),
            _ => null,
        };

        (string, object?) Color()
        {
            var parts = OsdTileStyle.PartsOf(tile);
            var alpha = random.Next(2) == 0 ? string.Empty : $"{random.Next(256):X2}";

            return (parts[random.Next(parts.Count)].Field, Maybe($"#{random.Next(0x1000000):X6}{alpha}"));
        }

        double Number(double from, double to) => Math.Round(from + (random.NextDouble() * (to - from)), random.Next(3));
        object? Maybe(object value) => random.Next(4) == 0 ? null : value;
        string One(params string[] values) => values[random.Next(values.Length)];
    }
}

/// <summary>Adds everything the palette has, by a double click or dragged into the picture.</summary>
/// <param name="sources">What this PC can read.</param>
internal sealed class Adding(IReadOnlyList<OsdTelemetrySource> sources) : Comparison
{
    private static readonly string[] Kinds =
    [
        "metric", "text", "chart", "bar", "gauge", "container", "icon", "image", "runHistory",
        "stutterCharts", "cfxBanner", "cfxLogo", "ryzen5Badge", "ryzen7Badge", "ryzen9Badge",
    ];

    /// <inheritdoc />
    public override Step Next(Random random, DesignerWindow window, ServiceSession service, string level)
    {
        var kind = Kinds[random.Next(Kinds.Length)];
        var drop = random.Next(2) == 0;
        OsdTelemetrySource? source = null;
        OsdSourceGroup? group = null;

        switch (random.Next(6))
        {
            case 0:
                // A reading of the palette becomes a metric. Gauges and bars, whose range follows from the unit, the
                // window makes of one all the same.
                source = sources[random.Next(sources.Count)];
                kind = drop ? "metric" : new[] { "metric", "bar", "gauge" }[random.Next(3)];
                break;

            case 1:
                group = window.Groups[random.Next(window.Groups.Count)];
                kind = "group";
                break;
        }

        // The window offers no reading this PC does not have. A text of several lines is 1.x's alone.
        if (source is { IsAvailable: false } or { SuggestedValueLines: > 1 })
        {
            source = null;
        }

        var tile = new OverlayNewTileDto(kind, group?.Key ?? source?.Key);

        if (!drop)
        {
            window.Add(kind, source, group);

            return new Step($"add {kind}", service.Edit(new(OverlayEditOperations.AddTile, level, Tile: tile)));
        }

        var what = $"drop {kind}";
        var held = window.Held(kind, source, group);
        var free = random.Next(4) == 0;

        // Beyond every edge as well.
        var point = new Point(
            Round((random.NextDouble() * window.Room.Width * 1.2) - 20),
            Round((random.NextDouble() * window.Room.Height * 1.2) - 20));
        var theirs = window.Drag(held, point, copy: false, free);
        var ours = service.Snap(new OverlaySnapRequest(level, OverlayGestures.Add, new(point.X, point.Y, 0, 0), 6, free, Tile: tile), out var refusal);

        if (ours is null || theirs.DifferenceTo(ours) is { })
        {
            return new Step(what, refusal, ours is null ? $"the service does not say where it lands: {refusal}" : theirs.DifferenceTo(ours));
        }

        window.Drop(held, point, copy: false);

        return new Step(what, service.Edit(new(OverlayEditOperations.AddTile, level, Frame: Dto(ours.Frame), Tile: tile)));
    }
}
