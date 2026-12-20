using System.Globalization;
using System.Windows;
using CapFrameX.OSD.Controls;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;

namespace CapFrameX.Service.OverlayEditor;

// New tiles: the palette of 1.x's designer. What a new tile looks like is decided in the code of its window
// (OsdEditorControl.CreateCanvasTile, AddWidget and AddSourceGroup) and kept as it is there.
internal sealed partial class EditingSession
{
    /// <summary>A grey square, for a picture nobody has chosen yet.</summary>
    internal const string Placeholder =
        "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAIAAACQkWg2AAAAGUlEQVR42mNsaGhgIAUwMZAIRjWMahg6GgDJTAGg54KQ4AAAAABJRU5ErkJggg==";

    // The block of classic rows is not among them: 2.0 has no row profiles it could show.
    private static readonly string[] NewKinds =
    [
        "metric", "text", "chart", "bar", "gauge", "container", "icon", "image", "runHistory", "group",
        OsdChartPresets.StutterChartsKind, OsdLogoPresets.BannerKind, OsdLogoPresets.LogoKind, .. OsdHardwareBadgePresets.RyzenBadgeKinds,
    ];

    private IReadOnlyList<OsdTelemetrySource> _sources = [];

    // What is written for a sensor of this PC, where it is something else.
    private IReadOnlyDictionary<string, string> _meanings = new Dictionary<string, string>();
    private IReadOnlyList<OsdSourceGroup> _groups = [];

    /// <summary>Whether the session has to be told what this PC can read before it answers.</summary>
    public bool NeedsSourcesFor(OverlaySnapRequest request) => _sources.Count == 0 && request.Tile is { Kind: "metric" or "bar" or "gauge" or "group" };

    private void Add(OverlayEditOperation operation)
    {
        EnterLevel(operation.Path);

        var wanted = operation.Tile ?? throw new EditRefusedException("The operation names no new tile.");

        if (!_state.IsInsideContainer && wanted.Kind == OsdChartPresets.StutterChartsKind && !Document.IsCanvas && operation.Frame is null)
        {
            // A flow design gets the two charts as tiles; a container would turn it into a canvas.
            var charts = OsdChartPresets.CreateStutterChartTiles(Document.Columns);

            RoomFor(charts);

            foreach (var chart in charts)
            {
                _state.EditingTiles.Add(chart);
            }

            _state.SelectedTile = charts[0];

            return;
        }

        if (operation.Frame is { } given)
        {
            var frame = FrameIn(given);

            Document.EnableCanvas(_measured?.Tiles);

            if (!_state.IsInsideContainer)
            {
                GrowCanvas(frame);
            }

            var placed = Create(wanted);
            var natural = Document.TileFrame(placed);

            var bars = placed is { Kind: "group", GroupDisplay: "bar" };

            placed.X = frame.X;
            placed.Y = frame.Y;

            if (bars)
            {
                // Its bars are laid out for a tile that has a place and a size. 1.x gives it neither before, and so
                // refuses every group of bars that is dragged into the picture.
                placed.FrameWidth = natural.Width;
                placed.FrameHeight = Math.Min(natural.Height, frame.Height);
            }

            RoomFor(placed);
            _state.EditingTiles.Add(placed);
            PutIn(placed, () =>
            {
                Resize(placed, frame.Width, frame.Height);

                if (bars)
                {
                    // At least as high as its rows, and the design grows with it.
                    Document.EnsureGroupFits(placed);
                }
            });

            return;
        }

        var tile = Create(wanted);

        RoomFor(tile);

        if (!_state.IsInsideContainer && tile.Kind == "container")
        {
            // Only a canvas holds one.
            Document.EnableCanvas(_measured?.Tiles);
        }

        PutIn(tile, () => PlaceNew(tile));
        _state.EditingTiles.Add(tile);
        _state.SelectedTile = tile;
    }

    /// <summary>
    /// Gives a new tile its size. A container does not grow with what is put into it, and the rules only say which number
    /// is wrong then.
    /// </summary>
    private void PutIn(OsdDesignTile tile, Action size)
    {
        var fits = false;

        try
        {
            size();

            var room = Document.CanvasSize(_state.EditingContainer);
            fits = !_state.IsInsideContainer || (tile.FrameWidth <= room.Width + .001 && tile.FrameHeight <= room.Height + .001 && !IsTiny(tile));
        }
        catch (FormatException) when (_state.IsInsideContainer)
        {
            // Said below.
        }

        if (!fits)
        {
            throw NoRoom("it");
        }

        _state.SelectedTile = tile;

        static bool IsTiny(OsdDesignTile tile) => tile.FrameWidth < 8 || tile.FrameHeight < 8 || tile.Children.Any(IsTiny);
    }

    private EditRefusedException NoRoom(string what)
    {
        var room = Document.CanvasSize(_state.EditingContainer);

        return new EditRefusedException(string.Create(
            CultureInfo.InvariantCulture,
            $"There is no room for {what} in this container, which is {Math.Floor(room.Width)} × {Math.Floor(room.Height)} inside."));
    }

    /// <summary>Gives a tile a reading the way a new one gets it: with its name, its unit and a range it stays within.</summary>
    private void BindAnew(OverlayEditOperation operation)
    {
        var tile = Free(Enter(operation.Path));
        var source = SourceOf(operation.Tile?.Key ?? throw new EditRefusedException("The operation names no reading."));

        if (tile.Kind is not ("metric" or "bar" or "gauge"))
        {
            throw new EditRefusedException("This tile reads nothing.");
        }

        if (source.IsText && tile.Kind != "metric")
        {
            throw new EditRefusedException(OsdLocalization.T("Editor_271"));
        }

        Read(tile, source);
        _state.SelectedTile = tile;
    }

    /// <summary>Says where a tile would land that is not there yet.</summary>
    private OverlaySnapDto SnapNew(OverlaySnapRequest request)
    {
        EnterLevel(request.Path);

        var tile = Create(request.Tile ?? throw new EditRefusedException("The request names no new tile."));
        var given = request.Frame;

        if (given is null || !double.IsFinite(given.X + given.Y + request.Tolerance))
        {
            throw new EditRefusedException("The request needs a place.");
        }

        var root = !_state.IsInsideContainer;
        var canvas = root ? CanvasSize : Document.CanvasSize(_state.EditingContainer);
        var others = request.Free || (root && !Document.IsCanvas && _measured is null) ? null : _state.EditingTiles.Select(FrameOf).ToArray();

        return Answer(Moved(Document.TileFrame(tile), given, others, canvas, root, request.Tolerance));
    }

    /// <summary>Goes to the tiles of the design, or of a container.</summary>
    private void EnterLevel(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            _state.RestoreEditingPath([]);
        }
        else if (Enter(path) is { Kind: "container" } container)
        {
            _state.EnterContainer(container);
        }
        else
        {
            throw new EditRefusedException("Only a container holds tiles.");
        }

        if (!_state.CanEditScope)
        {
            throw new EditRefusedException("The container is locked.");
        }
    }

    private OsdDesignTile Create(OverlayNewTileDto wanted)
    {
        var kind = wanted.Kind;

        if (!NewKinds.Contains(kind))
        {
            throw new EditRefusedException($"The editor has no tile of the kind '{kind}'.");
        }

        var inside = _state.IsInsideContainer;
        var inner = inside ? Document.CanvasSize(_state.EditingContainer) : default;
        var room = inside ? inner : new Size(Document.Width, Document.IsCanvas ? Document.CanvasHeight : 320);

        if (OsdHardwareBadgePresets.IsRyzenBadgeKind(kind))
        {
            return OsdHardwareBadgePresets.CreateRyzenBadge(kind, room.Width, room.Height);
        }

        if (kind == OsdChartPresets.StutterChartsKind)
        {
            return OsdChartPresets.CreateStutterCharts(room.Width, room.Height);
        }

        if (OsdLogoPresets.IsLogoKind(kind))
        {
            // A flow design sizes it by its columns as they were laid out; a canvas grows with it, a container does not.
            return !inside && !Document.IsCanvas ? OsdLogoPresets.CreateGridTile(kind, Document, _measured?.Width ?? 0)
                : OsdLogoPresets.CreateCanvasTile(kind, inside ? inner.Width : Document.Width, inside ? inner.Height : double.PositiveInfinity);
        }

        if (kind == "group")
        {
            return Grouped(wanted.Key).CreateTile(Document.Columns);
        }

        var tile = new OsdDesignTile { Kind = kind, Label = kind == "text" ? "Heading" : "Metric" };

        switch (kind)
        {
            case "chart":
                tile.Key = "frametimes";
                tile.Label = "Frametime";
                tile.Unit = "ms";
                tile.ColumnSpan = Document.Columns;
                break;

            case "metric" or "bar" or "gauge":
                Read(tile, wanted.Key is { } key ? SourceOf(key) : FirstSource(numbers: kind != "metric"));
                break;

            case "container":
                tile.Label = "Container";
                tile.Key = null;
                tile.FrameWidth = 320;
                tile.FrameHeight = 220;
                break;

            case "runHistory":
                OsdDesignDocument.InitializeRunHistory(tile, [], _state.NewRunHistoryRuns);
                tile.ColumnSpan = Document.Columns;

                // Its width, where a tile has one; its height is always the room of its runs.
                if (Document.IsCanvas || inside)
                {
                    tile.FrameWidth = Math.Min(OsdDesignDocument.DefaultRunHistoryWidth, inside ? inner.Width : Document.Width);
                }

                break;

            case "icon":
                tile.Label = "Icon";
                tile.Key = null;
                tile.Glyph = "\uE7F4";
                tile.Family = "Segoe MDL2 Assets";
                tile.FrameWidth = 40;
                tile.FrameHeight = 40;
                tile.Padding = 0;
                break;

            case "image":
                tile.Label = "Image";
                tile.Key = null;
                tile.DataUri = wanted.DataUri ?? Placeholder;
                tile.Fit = "contain";
                tile.Opacity = 1;
                tile.FrameWidth = 96;
                tile.FrameHeight = 64;
                tile.Padding = 0;
                break;
        }

        if (inside)
        {
            tile.Padding = 0;
            tile.BackgroundColor = "#00000000";
        }

        return tile;
    }

    private void Read(OsdDesignTile tile, OsdTelemetrySource source)
    {
        if (source.IsText && tile.Kind != "metric")
        {
            throw new EditRefusedException(OsdLocalization.T("Editor_271"));
        }

        tile.Key = source.Key;
        tile.Unit = source.Unit ?? string.Empty;
        tile.Label = source.Name;
        source.ApplyTextLayout(tile);

        if (tile.Kind != "metric")
        {
            tile.Minimum = 0;
            tile.Maximum = tile.Unit switch
            {
                "W" => 600,
                "MHz" => 6000,
                "GB" => 32,
                "ms" => 50,
                _ => 100,
            };
        }
    }

    private OsdTelemetrySource FirstSource(bool numbers) =>
        _sources.FirstOrDefault(source => source.IsAvailable && (!numbers || !source.IsText))
        ?? throw new EditRefusedException("Nothing on this PC can be read.");

    private OsdSourceGroup Grouped(string? key) =>
        _groups.FirstOrDefault(group => group.Key == key) ?? throw new EditRefusedException($"This PC has no group of readings '{key}'.");

    /// <summary>The groups as 1.x's designer builds its own, only under the key every PC knows.</summary>
    private static IReadOnlyList<OsdSourceGroup> Build(IReadOnlyList<OverlaySourceGroupDto> groups) =>
    [
        .. groups.Select(group => new OsdSourceGroup
        {
            Key = group.Key,
            Name = group.Name,
            Category = "CPU",
            Unit = group.Unit,
            Sources =
            [
                .. group.Members.Select(member => new OsdTelemetrySource
                {
                    Key = member.Key,
                    Name = member.Name,
                    Unit = group.Unit,
                    CoreType = member.CoreType,
                    CoreIndex = member.Core,
                    ThreadIndex = member.Thread,
                }),
            ],
        }),
    ];

    private static Rect FrameIn(OverlayFrameDto? frame) =>
        frame is { Width: > 0, Height: > 0 } given && double.IsFinite(given.X + given.Y + given.Width + given.Height)
            ? new Rect(given.X, given.Y, given.Width, given.Height)
            : throw new EditRefusedException("The operation needs a frame.");
}
