using System.Text.Json.Nodes;

namespace CapFrameX.Service.Application.Overlay.Rows;

/// <summary>Reads the rows off a design: where each tile is, what is behind it, and what stands beside, above and below it.</summary>
internal sealed class OverlayRowReader
{
    // So many bars in one tile are the cores of a processor or the like, and no row of numbers.
    private const int ManyBars = 3;

    // Of what is this transparent nothing is to be seen.
    private const int Unseen = 24;

    // How wide a letter is, and how high a line, in shares of the size of a font.
    private const double Letter = 0.55;
    private const double Line = 1.3;

    // What these read says itself what it is.
    private static readonly HashSet<string> Plain = new(StringComparer.Ordinal)
    {
        "gpuName", "gpuNameShort", "cpuName", "cpuNameShort", "processName", "graphicsApi", "presentMode", "resolution", "osVersion", "mainboardName",
        "ramDescription", "systemTime", "upscalerVersion", "frameGenerationTechnology", "runHistory", "runAggregation",
    };

    private readonly JsonObject _theme;
    private readonly OverlayRowColor _text, _subtext, _accent, _good, _warn, _bad;
    private readonly double _fontSize, _padding, _gap;

    private readonly List<Tile> _tiles = [];
    private readonly List<Box> _blocks = [];

    /// <summary>Begins with the design's theme, whose defaults are the renderer's.</summary>
    public OverlayRowReader(JsonObject? theme)
    {
        _theme = theme ?? [];
        _text = Themed("text", new(0xEC, 0xEC, 0xF0));
        _subtext = Themed("subtext", new(0x9A, 0xA0, 0xB4));
        _accent = Themed("accent", new(0x4D, 0xA3, 0xFF));
        _good = Themed("good", new(0x5B, 0xD7, 0x5B));
        _warn = Themed("warn", new(0xF2, 0xC1, 0x4E));
        _bad = Themed("bad", new(0xE5, 0x53, 0x4B));
        _fontSize = Number(_theme, "fontSize", 16);
        _padding = Number(_theme, "pad", 12);
        _gap = Number(_theme, "gap", 6);
    }

    /// <summary>The rows, group by group.</summary>
    /// <param name="root">The design's outermost widget.</param>
    public IReadOnlyList<IReadOnlyList<OverlayRow>> Read(JsonObject root)
    {
        var (width, height) = Measure(root);
        Place(root, new Box(0, 0, width, height));

        // An outline, a glow or a shadow is the same once more, a little aside. The last one is on top.
        for (var index = _tiles.Count - 1; index >= 0; index--)
        {
            var tile = _tiles[index];

            if (_tiles.Skip(index + 1).Any(above => IsSame(above.Shown, tile.Shown) && above.Seen.Covers(tile.Seen)))
            {
                _tiles.RemoveAt(index);
            }
        }

        // A gauge or a bar beside its number says nothing new.
        var written = _tiles.Where(tile => tile is { Shown: OverlayRowReading, Repeats: false }).Select(tile => ((OverlayRowReading)tile.Shown).Number.Key).ToHashSet(StringComparer.Ordinal);
        _tiles.RemoveAll(tile => tile is { Repeats: true, Shown: OverlayRowReading reading } && !written.Add(reading.Number.Key));

        // What makes a group is the smallest thing behind a tile that is behind another one as well.
        var blocks = _blocks.Where(block => _tiles.Count(tile => block.Holds(tile.Seen)) > 1).OrderBy(block => block.Width * block.Height).ToArray();
        var groups = _tiles
            .GroupBy(tile => Array.FindIndex(blocks, block => block.Holds(tile.Seen)))
            .Select(group => (Around: Box.Around(group.Select(tile => tile.Seen)), Tiles: group.ToList()))
            .ToList();

        return [.. Lines(groups, group => group.Around).SelectMany(band => Joined(band.Select(group => Rows(group.Tiles)).Where(rows => rows.Count > 0)))];
    }

    /// <summary>Groups of one row that stand beside each other in the design do so here too.</summary>
    private static IEnumerable<IReadOnlyList<OverlayRow>> Joined(IEnumerable<List<OverlayRow>> beside)
    {
        List<OverlayRowPart>? row = null;

        foreach (var group in beside)
        {
            if (group is [{ Parts: var parts }] && parts.All(part => part is OverlayRowText or OverlayRowReading))
            {
                (row ??= []).AddRange(parts);
                continue;
            }

            if (row is not null)
            {
                yield return [new OverlayRow(row)];
                row = null;
            }

            yield return group;
        }

        if (row is not null)
        {
            yield return [new OverlayRow(row)];
        }
    }

    private static bool IsSame(OverlayRowPart one, OverlayRowPart other) => (one, other) switch
    {
        (OverlayRowText a, OverlayRowText b) => a.Text == b.Text,
        (OverlayRowReading a, OverlayRowReading b) => a.Number == b.Number && a.Second == b.Second && a.Label == b.Label,
        (OverlayRowChart a, OverlayRowChart b) => a.Series == b.Series,
        _ => false,
    };

    /// <summary>Something of the design with a place.</summary>
    /// <param name="Shown">What it becomes.</param>
    /// <param name="Seen">Where it is drawn, not what room its tile has.</param>
    /// <param name="Repeats">Whether it is a gauge or a bar, which often stands beside its number.</param>
    private sealed record Tile(OverlayRowPart Shown, Box Seen, bool Repeats = false)
    {
        /// <summary>Whether it still lacks a name.</summary>
        public bool WantsName => Shown is OverlayRowReading { Label: null } or OverlayRowChart { Label: null } or OverlayRowCells { Label: null };
    }

    private readonly record struct Box(double X, double Y, double Width, double Height)
    {
        public double Right => X + Width;

        public double Bottom => Y + Height;

        public double Middle => Y + (Height / 2);

        public bool Holds(Box other) => other.X + (other.Width / 2) is var x && x >= X && x <= Right && other.Middle >= Y && other.Middle <= Bottom;

        /// <summary>Whether it lies over most of another one.</summary>
        public bool Covers(Box other) =>
            Math.Min(Right, other.Right) - Math.Max(X, other.X) > other.Width / 2 && Beside(other) > other.Height / 2;

        public double Beside(Box other) => Math.Min(Bottom, other.Bottom) - Math.Max(Y, other.Y);

        public static Box Around(IEnumerable<Box> boxes)
        {
            var all = boxes.ToArray();
            var (x, y) = (all.Min(box => box.X), all.Min(box => box.Y));

            return new Box(x, y, all.Max(box => box.Right) - x, all.Max(box => box.Bottom) - y);
        }
    }

    // ---- The rows of a group.

    private static List<OverlayRow> Rows(List<Tile> tiles)
    {
        tiles = Named(tiles);

        var rows = new List<OverlayRow>();
        var hasName = tiles.Any(tile => tile.Shown is OverlayRowText or OverlayRowReading { Label: not null } or OverlayRowReading { IsText: true });

        foreach (var line in Lines(tiles, tile => tile.Seen))
        {
            var first = line.FindIndex(tile => tile.Shown is not OverlayRowText);

            // What nobody took for a name is an ornament, unless it stands for itself or before a reading.
            var parts = line.Where((tile, index) => tile.Shown is not OverlayRowText || first < 0 || index < first).Select(tile => tile.Shown).ToList();
            var beside = parts.Where(part => part is OverlayRowText or OverlayRowReading).ToList();
            var high = parts.Where(part => part is not (OverlayRowText or OverlayRowReading)).ToList();

            for (var index = 0; index < beside.Count; index++)
            {
                if (beside[index] is OverlayRowReading { Label: null } reading && !IsPlain(reading, hasName || index > 0))
                {
                    beside[index] = reading with { Label = OverlaySources.NameOf(reading.Number.Key) };
                }
            }

            if (beside.Count > 0)
            {
                rows.Add(new OverlayRow(beside));
            }

            // Those are higher than a line and have one of their own.
            foreach (var part in high)
            {
                rows.Add(new OverlayRow([part switch
                {
                    OverlayRowChart { Label: null } chart when tiles.Count == 1 => chart with { Label = OverlaySources.NameOf(chart.Series) },
                    OverlayRowCells { Label: null } cells => cells with { Label = OverlaySources.GroupNameOf(cells.Keys[0].Split('/')[0]) },
                    _ => part,
                }]));
            }
        }

        return rows;
    }

    /// <summary>Whether a reading without a name is understood: by its unit beside something that has one, or by itself.</summary>
    private static bool IsPlain(OverlayRowReading reading, bool beside) =>
        Plain.Contains(OverlaySources.Canonical(reading.Number.Key)) || (!reading.IsText && reading.Number.Unit.Length > 0 && beside);

    /// <summary>
    /// Gives the texts to the readings they are the names of: each to the one it is nearest to, before it, above, below or behind it.
    /// </summary>
    private static List<Tile> Named(List<Tile> tiles)
    {
        var texts = tiles.Where(tile => tile.Shown is OverlayRowText).ToList();
        var wanting = tiles.Where(tile => tile.WantsName && !(tile.Shown is OverlayRowReading { IsText: true } text && Plain.Contains(OverlaySources.Canonical(text.Number.Key)))).ToList();
        var pairs = from tile in wanting
                    from text in texts
                    let says = Says(tile, (OverlayRowText)text.Shown)
                    let distance = Distance(tile, text.Seen, tiles, says ? 2 : 1) * (says ? 0.04 : 1)
                    where distance is not null
                    orderby distance
                    select (tile, text);

        var names = new Dictionary<Tile, OverlayRowText>(ReferenceEqualityComparer.Instance);
        var taken = new HashSet<Tile>(ReferenceEqualityComparer.Instance);

        foreach (var (tile, text) in pairs)
        {
            if (!names.ContainsKey(tile) && taken.Add(text))
            {
                names[tile] = (OverlayRowText)text.Shown;
            }
        }

        return [.. tiles.Where(tile => !taken.Contains(tile)).Select(tile => names.TryGetValue(tile, out var name)
            ? tile with
            {
                Shown = tile.Shown switch
                {
                    OverlayRowReading reading => reading with { Label = name.Text, LabelColor = name.Color },
                    OverlayRowChart chart => chart with { Label = name.Text, LabelColor = name.Color },
                    OverlayRowCells cells => cells with { Label = name.Text, LabelColor = name.Color },
                    var other => other,
                },
            }
            : tile)];
    }

    /// <summary>Whether a text is the unit of a number that is written without one: "FPS" is its name wherever it stands.</summary>
    private static bool Says(Tile tile, OverlayRowText text) =>
        tile.Shown is OverlayRowReading { Number: { Unit.Length: 0, Key: var key } } && string.Equals(OverlaySources.UnitOf(key), text.Text, StringComparison.OrdinalIgnoreCase);

    /// <summary>How far a text is from being the name of a tile; <c>null</c> where it is none.</summary>
    private static double? Distance(Tile tile, Box text, List<Tile> all, double reach)
    {
        var place = tile.Seen;
        var high = Math.Max(place.Height, text.Height);

        // What is a line of frames shows by itself, a number does not: it comes first.
        var last = tile.Shown is OverlayRowChart ? 30 : 0;
        var aside = Math.Abs(text.Middle - place.Middle);

        if (aside <= high / 2)
        {
            if (text.Right <= place.X + (place.Height / 4) && !IsBetween(text.Right, place.X))
            {
                return last + Math.Max(0, place.X - text.Right) + aside;
            }

            // "144 FPS" in two tiles. A text reading has its name before it.
            if (text.X >= place.Right - (place.Height / 4) && tile.Shown is OverlayRowReading { IsText: false } && !IsBetween(place.Right, text.X)
                && text.X - place.Right <= high * reach)
            {
                return 60 + Math.Max(0, text.X - place.Right) + aside;
            }
        }

        if (text.X < place.Right && text.Right > place.X)
        {
            var shift = Math.Min(Math.Abs(text.X - place.X), Math.Abs(text.Right - place.Right)) / 2;

            if (text.Bottom <= place.Y + (place.Height * 0.4) && place.Y - text.Bottom <= text.Height * 1.5)
            {
                return last + 10 + Math.Max(0, place.Y - text.Bottom) + shift;
            }

            if (text.Y >= place.Bottom - (place.Height * 0.4) && text.Y - place.Bottom <= text.Height && tile.Shown is OverlayRowReading { IsText: false })
            {
                return 40 + Math.Max(0, text.Y - place.Bottom) + shift;
            }
        }

        return null;

        bool IsBetween(double from, double to) => all.Any(other =>
            !ReferenceEquals(other, tile) && other.Shown is not OverlayRowText && other.Seen.Beside(text) > 0
            && other.Seen.X + (other.Seen.Width / 2) is var x && x > from && x < to);
    }

    /// <summary>What stands beside each other, from the top, and each line from the left.</summary>
    private static List<List<T>> Lines<T>(IReadOnlyList<T> things, Func<T, Box> place)
    {
        var lines = new List<(double Top, double Bottom, List<T> Things)>();

        // The low ones make the lines. A high one, such as a large number beside two small ones, belongs to the first it touches.
        foreach (var thing in things.OrderBy(thing => place(thing).Height).ThenBy(thing => place(thing).Y))
        {
            var box = place(thing);
            var touched = lines
                .Select((line, index) => (Index: index, line.Top, Height: line.Bottom - line.Top, Shared: Math.Min(line.Bottom, box.Bottom) - Math.Max(line.Top, box.Y)))
                .Where(line => line.Shared >= Math.Min(line.Height, box.Height) / 2)
                .ToList();

            if (touched.Count == 0)
            {
                lines.Add((box.Y, box.Bottom, [thing]));
                continue;
            }

            var isHigh = box.Height > touched.Min(line => line.Height) * 1.6;
            var chosen = (isHigh ? touched.MinBy(line => line.Top) : touched.MaxBy(line => line.Shared)).Index;
            var (top, bottom, there) = lines[chosen];

            there.Add(thing);
            lines[chosen] = isHigh ? (top, bottom, there) : (Math.Min(top, box.Y), Math.Max(bottom, box.Bottom), there);
        }

        return [.. lines.OrderBy(line => line.Top).Select(line => line.Things.OrderBy(thing => place(thing).X).ToList())];
    }

    // ---- The tiles of the design. Sizes and places are the renderer's (Widget.cpp), those of texts estimated.

    private void Place(JsonObject widget, Box box)
    {
        switch (Text(widget, "type"))
        {
            case "panel" or "grid" or "hstack":
                PlacePanel(widget, box);
                break;

            case "text" when Text(widget, "text") is { } text && !string.IsNullOrWhiteSpace(text) && Seen(widget, "color", _text) is { } color:
                Add(new OverlayRowText(OneLine(text), color), Aligned(box, text.Length * Letter * Size(widget), Text(widget, "align")));
                break;

            case "metric":
                PlaceMetric(widget, box);
                break;

            case "bar" or "gauge" when Text(widget, "key") is { Length: > 0 } key:
                Add(
                    new OverlayRowReading(
                        Name(widget, "label"),
                        new OverlayRowNumber(key, Text(widget, "unit") ?? string.Empty, $"%.{Math.Clamp((int)Number(widget, "digits", 0), 0, 6)}f"),
                        null,
                        string.Empty,
                        false,
                        Colour(widget, _subtext, "labelColor"),
                        Colour(widget, _text, "valueColor"),
                        Colour(widget, _text, "valueColor"),
                        null),
                    box,
                    repeats: true);
                break;

            case "heatmap" when widget["keys"] is JsonArray cells && Keys(cells) is { Count: > 0 } keys:
                Add(
                    new OverlayRowCells(Name(widget, "title"), keys, Number(widget, "min", 0), Number(widget, "max", 100), Colour(widget, _accent, "titleColor"), Colour(widget, _text, "color")),
                    box);
                break;

            case "chart":
                Add(new OverlayRowChart(Name(widget, "title"), Text(widget, "series") ?? "frametimes", Colour(widget, _subtext, "labelColor"), Colour(widget, _accent, "color")), box);
                break;

            case "runHistory":
                Add(
                    new OverlayRowRuns(
                        Text(widget, "key") is { Length: > 0 } table ? table : "runHistoryTable",
                        OneLine(Text(widget, "title") ?? "Run History"),
                        Colour(widget, _accent, "titleColor"),
                        Colour(widget, _subtext, "labelColor"),
                        Colour(widget, _text, "valueColor"),
                        Colour(widget, _bad, "outlierColor")),
                    box);
                break;

            case "image":
                _blocks.Add(box);
                break;
        }
    }

    private void PlaceMetric(JsonObject widget, Box box)
    {
        if (Text(widget, "key") is not { Length: > 0 } key || Seen(widget, widget.ContainsKey("valueColor") ? "valueColor" : "color", _text) is not { } color)
        {
            return;
        }

        var isText = OverlaySources.IsText(key);
        var hasOwnColor = widget.ContainsKey("valueColor") || widget.ContainsKey("color");
        var second = Text(widget, "secondaryKey") is { Length: > 0 } other
            ? new OverlayRowNumber(other, Text(widget, "secondaryUnit") ?? string.Empty, $"%.{Math.Clamp((int)Number(widget, "secondaryDigits", 0), 0, 6)}f", Number(widget, "secondaryScale", 1))
            : null;
        var limits = !hasOwnColor && widget["thresholds"] is JsonObject between
            ? new OverlayRowLimits(Number(between, "warn", 0), Number(between, "bad", 0), between["higherIsBetter"] is not JsonValue better || !better.TryGetValue<bool>(out var is1) || is1, _good, _warn, _bad)
            : null;

        // A text without a colour of its own is as quiet as a label in a design.
        color = isText && !hasOwnColor ? _subtext : color;

        var reading = new OverlayRowReading(
            Text(widget, "labelPosition") == "none" ? null : Name(widget, "label"),
            new OverlayRowNumber(key, Text(widget, "unit") ?? string.Empty, Text(widget, "format") ?? "%.0f", Number(widget, "valueScale", 1), Text(widget, "valueFormat") == "duration"),
            second,
            Text(widget, "separator") ?? " / ",
            isText,
            Colour(widget, _subtext, "labelColor"),
            color,
            Colour(widget, color, "unitColor"),
            limits);

        // About as wide as "144 FPS", or as a name.
        var letters = isText ? 12 : 3.5 + reading.Number.Unit.Length + (second is null ? 0 : 6);

        Add(reading, Aligned(box, letters * Letter * Number(widget, "valueSize", Size(widget)), Text(widget, "align")));
    }

    private void PlacePanel(JsonObject panel, Box box)
    {
        var children = Children(panel);
        var layout = Layout(panel);

        // What is seen behind tiles, and what holds them together.
        if (layout != "vertical" || (panel["background"] is not JsonValue drawn || !drawn.TryGetValue<bool>(out var isDrawn) || isDrawn))
        {
            _ = OverlayRowColor.Read(panel["color"], out var alpha);

            if (layout != "vertical" || alpha >= Unseen)
            {
                _blocks.Add(box);
            }
        }

        if (children.Count >= ManyBars && children.All(child => Text(Inner(child), "type") == "bar" && Name(Inner(child), "label") is null && !IsShown(Inner(child))))
        {
            var first = Inner(children[0]);

            Add(
                new OverlayRowCells(
                    null,
                    [.. children.Select(child => Text(Inner(child), "key")).OfType<string>()],
                    Number(first, "min", 0),
                    Number(first, "max", 100),
                    _subtext,
                    Colour(first, _accent, "color")),
                box);
            return;
        }

        var (padding, gap) = (Number(panel, "padding", _padding) is >= 0 and var inside ? inside : _padding, Number(panel, "gap", _gap) is >= 0 and var between ? between : _gap);
        var (x, y, width) = (box.X + padding, box.Y + padding, Math.Max(0, box.Width - (2 * padding)));

        if (layout == "canvas")
        {
            foreach (var child in children)
            {
                var (natural, high) = Measure(child);

                Place(child, new Box(
                    x + Number(child, "x", 0),
                    y + Number(child, "y", 0),
                    Number(child, "frameWidth", 0) is > 0 and var frameWidth ? frameWidth : natural,
                    Number(child, "frameHeight", 0) is > 0 and var frameHeight ? frameHeight : high));
            }

            return;
        }

        if (layout == "vertical")
        {
            foreach (var child in children)
            {
                var high = Measure(child).Height;
                Place(child, new Box(x, y, width, high));
                y += high + gap;
            }

            return;
        }

        var columns = layout == "horizontal" ? Math.Max(1, children.Count) : Math.Max(1, (int)Number(panel, "columns", 2));
        var cell = (width - (gap * (columns - 1))) / columns;
        var (column, highest) = (0, 0.0);

        foreach (var child in children)
        {
            var span = layout == "horizontal" ? 1 : Math.Clamp((int)Number(child, "colSpan", 1), 1, columns);

            if (column + span > columns)
            {
                y += highest + gap;
                (column, highest) = (0, 0);
            }

            var high = Measure(child).Height;
            Place(child, new Box(x + (column * (cell + gap)), y, (span * cell) + ((span - 1) * gap), high));
            highest = Math.Max(highest, high);
            column += span;
        }
    }

    private (double Width, double Height) Measure(JsonObject widget)
    {
        switch (Text(widget, "type"))
        {
            case "panel" or "grid" or "hstack":
                var (padding, gap) = (Number(widget, "padding", _padding) is >= 0 and var inside ? inside : _padding, Number(widget, "gap", _gap) is >= 0 and var between ? between : _gap);
                var children = Children(widget).Select(child => (Widget: child, Size: Measure(child))).ToList();
                var layout = Layout(widget);
                var (width, height) = (Number(widget, "width", 0), layout == "canvas" ? Number(widget, "height", 0) : 0);

                if (layout == "canvas")
                {
                    foreach (var (child, size) in children)
                    {
                        width = Math.Max(width, Number(child, "x", 0) + (Number(child, "frameWidth", 0) is > 0 and var wide ? wide : size.Width) + (2 * padding));
                        height = Math.Max(height, Number(child, "y", 0) + (Number(child, "frameHeight", 0) is > 0 and var high ? high : size.Height) + (2 * padding));
                    }

                    return (width, height);
                }

                if (children.Count == 0)
                {
                    return (Math.Max(width, 2 * padding), 2 * padding);
                }

                if (layout == "vertical")
                {
                    return (Math.Max(width, children.Max(child => child.Size.Width) + (2 * padding)), children.Sum(child => child.Size.Height) + (gap * (children.Count - 1)) + (2 * padding));
                }

                var columns = layout == "horizontal" ? children.Count : Math.Max(1, (int)Number(widget, "columns", 2));
                var rows = children.Chunk(columns).Select(row => row.Max(child => child.Size.Height)).ToList();

                return (Math.Max(width, (children.Max(child => child.Size.Width) * columns) + (gap * (columns - 1)) + (2 * padding)), rows.Sum() + (gap * (rows.Count - 1)) + (2 * padding));

            case "text":
                return ((Text(widget, "text") ?? string.Empty).Length * Letter * Size(widget), Line * Size(widget));

            case "metric":
                var above = Text(widget, "labelPosition") is "top" or "bottom" or "below" && Name(widget, "label") is not null ? (Line * Size(widget)) + 3 : 0;
                var number = Number(widget, "valueSize", Size(widget));

                return (Math.Max(Number(widget, "width", 0), 6 * Letter * number), (Line * Math.Max(number, Number(widget, "unitSize", 0)) * Math.Max(1, Number(widget, "valueLines", 1))) + above);

            case "bar":
                var captioned = Name(widget, "label") is not null || IsShown(widget) ? (Line * _fontSize) + 4 : 0;

                return (Number(widget, "width", 180), Number(widget, "height", 8) + captioned);

            case "gauge":
                return (Number(widget, "diameter", 64), Number(widget, "diameter", 64));

            case "chart":
                return (Number(widget, "width", 248), Number(widget, "height", 74));

            case "heatmap":
                return (Number(widget, "width", 240), Number(widget, "height", 48));

            case "runHistory":
                return (Number(widget, "width", 280), Number(widget, "height", 0) is > 0 and var tall ? tall : (Number(widget, "runs", 3) + 3) * 1.6 * Size(widget));

            case "image":
                return (Number(widget, "width", 128), Number(widget, "height", 128));

            default:
                return (Size(widget), Size(widget));
        }
    }

    private void Add(OverlayRowPart shown, Box box, bool repeats = false) => _tiles.Add(new Tile(shown, box, repeats));

    private static Box Aligned(Box box, double width, string? align)
    {
        width = Math.Min(width, box.Width);

        return new Box(box.X + (align switch { "center" => (box.Width - width) / 2, "right" => box.Width - width, _ => 0 }), box.Y, width, box.Height);
    }

    /// <summary>A tile of one thing is a panel around it.</summary>
    private static JsonObject Inner(JsonObject widget) => Text(widget, "type") == "panel" && Children(widget) is [var only] ? Inner(only) : widget;

    private static List<JsonObject> Children(JsonObject panel) => panel["children"] is JsonArray children ? [.. children.OfType<JsonObject>()] : [];

    private static string Layout(JsonObject panel) =>
        Text(panel, "layout") ?? Text(panel, "type") switch { "grid" => "grid", "hstack" => "horizontal", _ => "vertical" };

    private static List<string> Keys(JsonArray cells) =>
        [.. cells.Select(cell => cell is JsonValue value && value.TryGetValue<string>(out var key) ? key : null).OfType<string>().Where(key => key.Length > 0)];

    private static bool IsShown(JsonObject bar) => bar["showValue"] is not JsonValue value || !value.TryGetValue<bool>(out var shown) || shown;

    private double Size(JsonObject widget) => Number(widget, "size", 0) is > 0 and var size ? size : _fontSize;

    private static string? Name(JsonObject widget, string field) => Text(widget, field) is { } text && !string.IsNullOrWhiteSpace(text) ? OneLine(text) : null;

    private static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private OverlayRowColor Themed(string name, OverlayRowColor otherwise) => (OverlayRowColor.Read(_theme[name], out _) ?? otherwise).Readable();

    private static OverlayRowColor Colour(JsonObject widget, OverlayRowColor otherwise, string field) => (OverlayRowColor.Read(widget[field], out _) ?? otherwise).Readable();

    /// <summary>The colour of something; <c>null</c> where a design hides it.</summary>
    private static OverlayRowColor? Seen(JsonObject widget, string field, OverlayRowColor otherwise) =>
        OverlayRowColor.Read(widget[field], out var alpha) is not { } color ? otherwise : alpha < Unseen ? null : color.Readable();

    private static string? Text(JsonObject widget, string field) => widget[field] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static double Number(JsonObject widget, string field, double otherwise) =>
        widget[field] is JsonValue value && value.TryGetValue<double>(out var number) && double.IsFinite(number) ? number : otherwise;
}
