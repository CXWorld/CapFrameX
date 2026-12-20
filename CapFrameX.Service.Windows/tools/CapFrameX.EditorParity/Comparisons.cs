using System.IO;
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
    /// <summary>Whether it can be done in a design that arranges its tiles itself, where the window has no places for them.</summary>
    public virtual bool TakesFlowDesigns => false;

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

        // A container scales what it holds, unless somebody switched that off.
        var keep = tile.Kind == "container" && Math.Abs(by.X % 2) < 1;

        window.ScaleContents(!keep);

        if (window.Resize(frame, horizontal, by, free) is not { } theirs)
        {
            return default;
        }

        var wanted = horizontal ? new OverlayFrameDto(frame.X, frame.Y, frame.Width + by.X, frame.Height) : new OverlayFrameDto(frame.X, frame.Y, frame.Width, frame.Height + by.Y);
        var ours = service.Snap(new OverlaySnapRequest(path, horizontal ? OverlayGestures.Width : OverlayGestures.Height, wanted, 6, free, KeepContents: keep), out var refusal);

        if (ours is null || theirs.DifferenceTo(ours) is { })
        {
            return new Step(what, refusal, ours is null ? $"the service does not say where it lands: {refusal}" : theirs.DifferenceTo(ours));
        }

        window.EndResize(horizontal);

        return new Step(what, ours.Frame == frame ? null : service.Edit(new(OverlayEditOperations.PlaceTile, path, Frame: Dto(ours.Frame), KeepContents: keep)));
    }

    private static Step Nudge(DesignerWindow window, ServiceSession service, OsdDesignTile tile, string path, Vector by) =>
        Both($"nudge {tile.Kind}", () => window.Nudge(by), service, new(OverlayEditOperations.Nudge, path, X: by.X, Y: by.Y));

    private static Step Both(string what, Action window, ServiceSession service, OverlayEditOperation operation)
    {
        window();

        return new Step(what, service.Edit(operation));
    }
}

/// <summary>Several selected tiles, containers, and the tiles of other designs.</summary>
/// <param name="folder">The designs tiles are taken from.</param>
/// <param name="sources">What this PC can read.</param>
internal sealed class Containers(string folder, IReadOnlyList<OsdTelemetrySource> sources) : Comparison
{
    private readonly string[] _files = [.. Directory.GetFiles(folder, "*.json").Order(StringComparer.Ordinal)];

    /// <inheritdoc />
    public override Step Next(Random random, DesignerWindow window, ServiceSession service, string level)
    {
        if (random.Next(8) == 0)
        {
            return Merge(random, window, service);
        }

        if (window.Tiles.Count == 0)
        {
            return default;
        }

        var chosen = window.Tiles.Where(tile => tile.Locked != true).OrderBy(_ => random.Next()).Take(random.Next(1, 5)).ToArray();

        if (chosen.Length == 0)
        {
            return default;
        }

        // The window has the topmost one for the one whose fields it shows; so has the service the last one.
        var inOrder = window.Tiles.Where(chosen.Contains).ToArray();
        string[] paths = [.. inOrder.Select(tile => PathOf(level, IndexOf(window, tile)))];
        var by = new Vector(random.Next(-40, 40), random.Next(-40, 40));
        var tile = chosen[0];
        var path = PathOf(level, IndexOf(window, tile));
        var copy = random.Next(3) == 0;

        window.SelectSeveral(inOrder);

        switch (random.Next(8))
        {
            case 0:
                window.Nudge(by);

                return new Step($"nudge {paths.Length}", service.Edit(new(OverlayEditOperations.Nudge, Paths: paths, X: by.X, Y: by.Y)));

            case 1:
                window.RemoveSelected();

                return new Step($"remove {paths.Length}", service.Edit(new(OverlayEditOperations.RemoveTile, Paths: paths)));

            case 2 or 3:
                window.PlaceIntoContainer();

                return new Step($"contain {paths.Length}", service.Edit(new(OverlayEditOperations.PlaceIntoContainer, Paths: paths)));

            case 4 when window.Tiles.FirstOrDefault(other => other is { Kind: "container", Children.Count: > 0 }) is { } container:
                window.Select(container);
                window.Trim();

                return new Step("trim", service.Edit(new(OverlayEditOperations.TrimContainer, PathOf(level, IndexOf(window, container)))));

            case 5 when window.IsInsideContainer:
                window.MoveOut(tile, copy);

                return new Step($"{(copy ? "copy" : "move")} out {tile.Kind}", service.Edit(new(
                    OverlayEditOperations.MoveTile, path, Parent: level[..Math.Max(0, level.LastIndexOf('/'))], Copy: copy)));

            default:
                return Into(random, window, service, level, tile, path, copy);
        }
    }

    private static Step Into(Random random, DesignerWindow window, ServiceSession service, string level, OsdDesignTile tile, string path, bool copy)
    {
        var containers = window.Tiles.Where(other => other is { Kind: "container", Locked: not true } && other != tile).ToArray();

        if (containers.Length == 0)
        {
            return default;
        }

        var container = containers[random.Next(containers.Length)];
        var frame = window.Document.AbsoluteTileFrame(container);
        var padding = window.Document.EffectivePadding(container);
        var pointer = new Point(Round(frame.X + (random.NextDouble() * frame.Width)), Round(frame.Y + (random.NextDouble() * frame.Height)));
        var grasp = new Vector(Round(random.NextDouble() * tile.FrameWidth!.Value), Round(random.NextDouble() * tile.FrameHeight!.Value));
        var what = $"{(copy ? "copy" : "move")} {tile.Kind} into";

        // Under another tile the window does not see the container.
        if (window.At(pointer) != container)
        {
            return default;
        }

        // The window asks no other tile where it lands in there; held with Alt the service does not either.
        var parent = PathOf(level, IndexOf(window, container));
        var wanted = new OverlayFrameDto(pointer.X - frame.X - padding - grasp.X, pointer.Y - frame.Y - padding - grasp.Y, 1, 1);
        var landing = service.Snap(new OverlaySnapRequest(path, OverlayGestures.Move, wanted, 6, Free: true, copy, Parent: parent), out var refusal);

        window.DropInto(tile, pointer, grasp, copy);

        return new Step(what, landing is null ? refusal : service.Edit(new(OverlayEditOperations.MoveTile, path, Frame: Dto(landing.Frame), Copy: copy, Parent: parent)));
    }

    private Step Merge(Random random, DesignerWindow window, ServiceSession service)
    {
        var file = _files[random.Next(_files.Length)];
        OsdDesignDocument other;

        try
        {
            other = OsdDesignDocument.FromJson(File.ReadAllText(file));
        }
        catch (FormatException)
        {
            return default;
        }

        if (!other.IsCanvas)
        {
            return default;
        }

        // The window binds what it adds to the PC, the service leaves it to its meaning: so it is bound before.
        other.BindPresetSources(sources);

        var json = other.ToJson();
        int[]? parts = random.Next(3) == 0 ? null : [.. Enumerable.Range(0, other.Tiles.Count).OrderBy(_ => random.Next()).Take(random.Next(1, 4))];

        window.Merge(json, parts);
        service.Bring(file, json);

        return new Step($"merge {(parts is null ? "all" : "some")}", service.Edit(new(OverlayEditOperations.MergeProfile, Profile: file, Parts: parts)));
    }

    private static int IndexOf(DesignerWindow window, OsdDesignTile tile) => window.Tiles.TakeWhile(other => other != tile).Count();
}

/// <summary>Groups of readings: how they are shown, and which.</summary>
internal sealed class Groups : Comparison
{
    /// <inheritdoc />
    public override Step Next(Random random, DesignerWindow window, ServiceSession service, string level)
    {
        var groups = window.Groups;
        var index = window.Tiles.TakeWhile(tile => tile.Kind != "group" || tile.Locked == true).Count();

        if (index == window.Tiles.Count)
        {
            // One is added where there is none.
            var group = groups[random.Next(groups.Count)];

            window.Add("group", null, group);

            return new Step("add group", service.Edit(new(OverlayEditOperations.AddTile, level, Tile: new OverlayNewTileDto("group", group.Key))));
        }

        var several = window.Tiles.Select((tile, place) => (tile, place)).Where(entry => entry.tile is { Kind: "group", Locked: not true }).ToArray();

        (var chosen, index) = several[random.Next(several.Length)];

        var path = PathOf(level, index);

        window.Select(chosen);

        var shown = chosen.GroupMembers.Count;

        switch (random.Next(16))
        {
            case 0:
                var readings = groups[random.Next(groups.Count)];
                var types = ServiceSession.TypesOf(readings);
                var type = types.Count > 0 && random.Next(2) == 0 ? types[random.Next(types.Count)] : null;

                window.SetReadings(readings, type);

                return new Step($"{chosen.GroupDisplay} readings", service.Edit(ServiceSession.Update(path, "groupKey", ServiceSession.KeyOf(readings, type))));

            case 1 or 2:
                var member = random.Next(shown);
                var on = random.Next(2) == 0;

                window.ShowMember(chosen, member, on);

                return new Step("member", service.Edit(new(OverlayEditOperations.UpdateGroupMembers, path, Members: [new(member, Shown: on)])));

            case 3:
                var labelled = random.Next(shown);
                var label = random.Next(4) == 0 ? "" : $" L{random.Next(1000)} ";

                window.LabelMember(chosen, labelled, label);

                return new Step("label", service.Edit(new(OverlayEditOperations.UpdateGroupMembers, path, Members: [new(labelled, Label: label)])));

            case 4:
                return Pressed("all", "OnSelectAllGroupMembers", OverlayEditOperations.ShowGroupMembers);

            case 5:
                return Pressed("refresh", "OnRefreshGroupMembers", OverlayEditOperations.RefreshGroupMembers);

            case 6:
                return Pressed("number", "OnNumberGroupMembers", OverlayEditOperations.NumberGroupMembers);

            case 7:
                return Pressed("default labels", "OnResetGroupMemberLabels", OverlayEditOperations.ResetGroupMemberLabels);

            case 8 when !chosen.HasExplicitGroupBarLayout:
                return Pressed("fit", "OnFitGroupToContent", OverlayEditOperations.FitGroupToContent);

            default:
                return Field();
        }

        Step Pressed(string what, string handler, string operation)
        {
            window.Press(handler);

            return new Step(what, service.Edit(new(operation, path)));
        }

        Step Field()
        {
            var (field, value) = Choose(random, window, chosen);

            if (field is null)
            {
                return default;
            }

            window.SetField(chosen, field, field == "groupBarOrientation" ? (string)value! == "vertical" ? "Vertical" : "Horizontal" : value);

            return new Step(field, service.Edit(ServiceSession.Update(path, field, value)));
        }
    }

    private static (string? Field, object? Value) Choose(Random random, DesignerWindow window, OsdDesignTile tile)
    {
        var bars = tile.GroupDisplay == "bar";

        switch (random.Next(12))
        {
            case 0:
                return ("groupDisplay", new[] { "metric", "bar", "heatmap" }[random.Next(3)]);

            case 1 when bars:
                return ("groupBarOrientation", tile.IsVerticalGroupBar ? "horizontal" : "vertical");

            case 2 or 3 when bars:
                return ("groupBarWidth", Math.Round(random.NextDouble() * 160, 1));

            case 4 or 5 when bars:
                return ("groupBarHeight", Math.Round(random.NextDouble() * 90, 1));

            case 6 when bars:
                var rows = window.Document.GetGroupBarRowChoices(tile).ToArray();

                return ("groupRows", rows[random.Next(rows.Length)]);

            case 7 when bars && tile.GroupMembers.Any(member => member.CoreType is not null):
                return ("groupByCoreType", random.Next(2) == 0);

            case 8 when bars:
                return ("groupShowValues", random.Next(2) == 0);

            case 8 or 9 when tile.GroupDisplay == "metric":
                return ("groupColumns", random.Next(1, 9));

            case 8 or 9 when tile.GroupDisplay == "heatmap":
                return ("groupWindowSeconds", random.Next(0, 700));

            case 10 when tile.GroupDisplay != "heatmap":
                return ("groupShowLabels", random.Next(2) == 0);

            case 11:
                return ("unit", $"u{random.Next(9)}");

            default:
                return default;
        }
    }
}

/// <summary>Changes the fields of the inspector.</summary>
internal sealed class Fields : Comparison
{
    /// <inheritdoc />
    public override bool TakesFlowDesigns => true;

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

/// <summary>Charts with their lines, and run histories with the tiles below them.</summary>
internal sealed class Charts : Comparison
{
    /// <inheritdoc />
    public override bool TakesFlowDesigns => true;

    /// <inheritdoc />
    public override Step Next(Random random, DesignerWindow window, ServiceSession service, string level)
    {
        var several = window.Tiles.Select((tile, place) => (tile, place)).Where(entry => entry.tile is { Kind: "chart" or "runHistory", Locked: not true }).ToArray();

        if (several.Length < 2 && level.Length > 0)
        {
            // Most containers have no room for another one.
            return default;
        }

        if (several.Length < 2)
        {
            // Both are added where there are none.
            var kind = several.Any(entry => entry.tile.Kind == "chart") ? "runHistory" : "chart";

            window.Add(kind, null, null);

            return new Step($"add {kind}", service.Edit(new(OverlayEditOperations.AddTile, level, Tile: new OverlayNewTileDto(kind))));
        }

        var (chosen, index) = several[random.Next(several.Length)];
        var path = PathOf(level, index);

        window.Select(chosen);

        return chosen.IsRunHistory ? History(random, window, service, chosen, path) : Chart(random, window, service, chosen, path);
    }

    private static Step History(Random random, DesignerWindow window, ServiceSession service, OsdDesignTile tile, string path) => Field(window, service, tile, path, random.Next(5) switch
    {
        0 or 1 => ("runs", random.Next(0, 23)),
        2 => ("showResult", random.Next(2) == 0),
        3 => ("showDeviation", random.Next(2) == 0),
        _ => ("valueSize", (object?)Math.Round(8 + (random.NextDouble() * 30), 1)),
    });

    private static Step Chart(Random random, DesignerWindow window, ServiceSession service, OsdDesignTile chart, string path)
    {
        switch (random.Next(10))
        {
            case 0 or 1:
                window.Press("OnAddChartLine");

                return new Step("add line", service.Edit(new(OverlayEditOperations.AddChartLine, path)));

            case 2:
                window.Press("OnAddStutterLine");

                return new Step("add threshold", service.Edit(new(OverlayEditOperations.AddChartLine, path, Values: ServiceSession.Values("kind", "stutter"))));

            case 3 when chart.ChartLines is { } lines:
                var gone = random.Next(lines.Count);

                window.RemoveLine(lines[gone]);

                return new Step("remove line", service.Edit(new(OverlayEditOperations.RemoveChartLine, path, Index: gone)));

            case 4 or 5 or 6 when chart.ChartLines is { } lines:
                var at = random.Next(lines.Count);
                var line = lines[at];
                var (field, value) = random.Next(4) switch
                {
                    0 => ("series", OsdDesignDocument.ChartSeries[random.Next(4)]),
                    1 => ("kind", OsdChartLine.Kinds[random.Next(2)]),
                    2 => ("factor", Math.Round(random.NextDouble() * 11, 1)),
                    _ => ("color", (object?)$"#{random.Next(0x1000000):X6}"),
                };

                // The one thing the service does on purpose: the name of a counted frame rate follows its line, too.
                if (field is "series" or "kind" && line.Series == "framespersecond")
                {
                    return default;
                }

                window.SetLine(line, field, value);

                return new Step($"{field} of a line", service.Edit(new(OverlayEditOperations.UpdateChartLine, path, Index: at, Values: ServiceSession.Values(field, value))));

            case 4 or 5 or 6:
                return Field(window, service, chart, path, ("key", OsdDesignDocument.ChartSeries[random.Next(4)]));

            case 7:
                return Field(window, service, chart, path, (random.Next(2) == 0 ? "chartLineWidth" : "chartBorderWidth", random.Next(4) == 0 ? null : Math.Round(random.NextDouble() * 9, 1)));

            case var other:
                var switches = (string[])["showBackground", "showBorder", "showLabels", "currentValue", "showGridLines"];

                return other > 7 ? Field(window, service, chart, path, (switches[random.Next(switches.Length)], random.Next(2) == 0)) : default;
        }
    }

    private static Step Field(DesignerWindow window, ServiceSession service, OsdDesignTile tile, string path, (string Name, object? Value) field)
    {
        window.SetField(tile, field.Name, field.Value);

        return new Step($"{field.Name} of {tile.Kind}", service.Edit(ServiceSession.Update(path, field.Name, field.Value)));
    }
}

/// <summary>The design as a whole: its size, its spacings, how it arranges its tiles.</summary>
internal sealed class Design : Comparison
{
    /// <inheritdoc />
    public override bool TakesFlowDesigns => true;

    /// <inheritdoc />
    public override Step Next(Random random, DesignerWindow window, ServiceSession service, string level)
    {
        var flows = !window.Document.IsCanvas;

        switch (random.Next(flows ? 19 : 14))
        {
            case 0:
                return Set("width", Number(200, 1000));

            case 1 when !flows:
                return Set("canvasHeight", Number(200, 1800));

            case 2:
                return Set("scale", Math.Round(random.Next(9, 42) * .05, 2));

            case 3:
                return Set("gap", (double)random.Next(0, 42));

            case 4 or 5:
                return Set("padding", (double)random.Next(0, 42));

            case 6:
                return Set("radius", (double)random.Next(0, 34));

            case 7:
                return Set("fullWidth", random.Next(2) == 0);

            case 8 when window.Document.FullWidth:
                return Set("edge", OsdDesignDocument.Edges[random.Next(3)]);

            case 9 or 10 when !flows:
                window.Press("OnFitCanvas");

                return new Step("fit", service.Edit(new(OverlayEditOperations.FitCanvas)));

            case 11:
                return Set("pixelShiftEnabled", random.Next(2) == 0);

            case 12 when window.Document.PixelShiftEnabled:
                return random.Next(2) == 0 ? Set("pixelShiftInterval", random.Next(5, 3700)) : Set("pixelShiftRadius", random.Next(0, 34));

            case 13 when random.Next(2) == 0:
                return Set("gridSize", (double)random.Next(1, 33));

            case 14 or 15:
                return Set("columns", random.Next(1, 5));

            case 16 or 17:
                var index = random.Next(window.Tiles.Count);
                var tile = window.Tiles[index];
                var (field, value) = tile.Kind is "chart" or "gauge" && random.Next(2) == 0 ? ("height", (object)(double)random.Next(20, 260)) : ("columnSpan", random.Next(1, 5));

                if (tile.Locked == true)
                {
                    return default;
                }

                window.Select(tile);
                window.SetField(tile, field, value);

                return new Step($"{field} of {tile.Kind}", service.Edit(ServiceSession.Update(PathOf(level, index), field, value)));

            case 18 when random.Next(6) == 0:
                window.Press("OnEnableCanvas");

                return new Step("enable canvas", service.Edit(new(OverlayEditOperations.EnableCanvas)));

            default:
                return default;
        }

        double Number(double from, double to) => Math.Round(from + (random.NextDouble() * (to - from)), random.Next(2));

        Step Set(string field, object value)
        {
            window.SetDesign(field, value);

            return new Step(field, service.Edit(new(OverlayEditOperations.SetDocument, Values: ServiceSession.Values(field, value))));
        }
    }
}
