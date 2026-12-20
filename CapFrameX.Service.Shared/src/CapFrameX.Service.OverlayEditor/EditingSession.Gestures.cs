using System.Windows;
using CapFrameX.OSD.Controls;
using CapFrameX.Service.Contracts.Overlay;

namespace CapFrameX.Service.OverlayEditor;

// What 1.x's designer decides in the code of its window, where its model cannot be asked: how far a design grows with a
// tile that is moved past its edge, how small a tile gets, where a new one goes. Kept as it is there
// (OsdEditorControl.Canvas.cs, .Composite.cs and .Interactions.cs).
internal sealed partial class EditingSession
{
    /// <summary>The design's size; of a flow design the room its tiles get when one is moved.</summary>
    private Size CanvasSize
    {
        get
        {
            if (Document.IsCanvas)
            {
                return new Size(Document.Width, Document.CanvasHeight);
            }

            var cell = Document.GridSize;
            var right = _measured?.Tiles.Max(frame => frame.Right) ?? Document.Width;
            var bottom = _measured?.Tiles.Max(frame => frame.Bottom) ?? 320;

            return new Size(
                Math.Max(Document.Width, Math.Ceiling(right / cell) * cell),
                Math.Max(320, Math.Ceiling((bottom + (cell * 4)) / cell) * cell));
        }
    }

    /// <summary>Says where a tile lands, and why there.</summary>
    /// <exception cref="EditRefusedException">There is no such tile, or it cannot be moved.</exception>
    public OverlaySnapDto Snap(OverlaySnapRequest request)
    {
        if (request.Gesture == OverlayGestures.Add)
        {
            return SnapNew(request);
        }

        if (request.Parent is { } parent)
        {
            return SnapInto(request, parent);
        }

        _state.ScaleContainerContents = !request.KeepContents;

        var tiles = EnterAll(request.Paths ?? [request.Path]).Select(Free).ToArray();
        var given = request.Frame;

        if (given is null || !double.IsFinite(given.X + given.Y + given.Width + given.Height + request.Tolerance))
        {
            throw new EditRefusedException("The request needs a frame.");
        }

        var root = !_state.IsInsideContainer;
        var canvas = root ? CanvasSize : Document.CanvasSize(_state.EditingContainer);
        var others = request.Free || (root && !Document.IsCanvas && _measured is null)
            ? null
            : _state.EditingTiles.Where(other => request.Copy || !tiles.Contains(other)).Select(FrameOf).ToArray();
        var original = BoxAround(tiles.Select(FrameOf));

        return Answer(request.Gesture switch
        {
            OverlayGestures.Move => Moved(original, given, others, canvas, root, request.Tolerance),
            _ when tiles.Length > 1 => throw new EditRefusedException("Only one tile at a time can be resized."),
            OverlayGestures.Width => Resized(tiles[0], original, given, others, canvas, root, request.Tolerance, horizontal: true),
            OverlayGestures.Height => Resized(tiles[0], original, given, others, canvas, root, request.Tolerance, horizontal: false),
            _ => throw new EditRefusedException($"The editor does not know the gesture '{request.Gesture}'."),
        });
    }

    private static OverlaySnapDto Answer((Rect Frame, IReadOnlyList<OsdSnapGuide> Guides) landing) => new(
        Dto(landing.Frame),
        [.. landing.Guides.Select(guide => new OverlayGuideDto(guide.Kind == OsdSnapGuideKind.Distance, guide.From.X, guide.From.Y, guide.To.X, guide.To.Y))]);

    private Rect FrameOf(OsdDesignTile tile) => !_state.IsInsideContainer && !Document.IsCanvas && _measured is { } measured
        ? measured.Tiles[Document.Tiles.IndexOf(tile)]
        : Document.TileFrame(tile);

    private (Rect Frame, IReadOnlyList<OsdSnapGuide> Guides) Moved(Rect original, OverlayFrameDto given, Rect[]? others, Size canvas, bool root, double tolerance)
    {
        var maximumWidth = root ? MaximumWidth(canvas.Height) : canvas.Width;
        var width = Math.Min(maximumWidth, original.Width);

        // An axis the pointer did not move on keeps its coordinate.
        var x = Math.Abs(given.X - original.X) < .001
            ? original.X
            : (others is null ? null : OsdTileSnapping.SnapX(new Rect(given.X, given.Y, width, original.Height), others, canvas, Document.Gap, tolerance, maximumWidth))
                ?? Document.Snap(given.X);
        x = Math.Clamp(x, 0, Math.Max(0, maximumWidth - width));

        var grownWidth = x + width > canvas.Width
            ? Math.Min(maximumWidth, Math.Ceiling((x + width) / Document.GridSize) * Document.GridSize)
            : canvas.Width;
        var maximumHeight = root ? MaximumHeight(grownWidth) : canvas.Height;
        var height = Math.Min(maximumHeight, original.Height);
        var y = Math.Abs(given.Y - original.Y) < .001
            ? original.Y
            : (others is null ? null : OsdTileSnapping.SnapY(new Rect(x, given.Y, width, height), others, canvas, Document.Gap, tolerance, maximumHeight))
                ?? Document.Snap(given.Y);
        y = Math.Clamp(y, 0, Math.Max(0, maximumHeight - height));

        var frame = new Rect(x, y, width, height);

        return (frame, others is null ? [] : OsdTileSnapping.MoveGuides(frame, others, canvas, Document.Gap));
    }

    private (Rect Frame, IReadOnlyList<OsdSnapGuide> Guides) Resized(
        OsdDesignTile tile,
        Rect original,
        OverlayFrameDto given,
        Rect[]? others,
        Size canvas,
        bool root,
        double tolerance,
        bool horizontal)
    {
        var frame = original;
        var maximumWidth = root ? MaximumWidth(canvas.Height) : canvas.Width;
        var maximumHeight = root ? MaximumHeight(canvas.Width) : canvas.Height;
        var padding = 2 * Document.EffectivePadding(tile);
        var minimumWidth = MinimumWidth(tile);
        var minimumHeight = MinimumHeight(tile);
        var holds = tile is { Kind: "container", Children.Count: > 0 };

        if (holds && !_state.ScaleContainerContents)
        {
            // What it holds stays where it is, so its frame reaches at least as far.
            var contents = Document.ContainerContentBounds(tile);

            minimumWidth = Math.Max(minimumWidth, contents.Right + padding);
            minimumHeight = Math.Max(minimumHeight, contents.Bottom + padding);
        }

        if (horizontal && Math.Abs(given.Width - original.Width) > .001)
        {
            var upper = Math.Max(minimumWidth, maximumWidth - frame.X);
            var caught = others is null
                ? null
                : OsdTileSnapping.SnapWidth(new Rect(frame.X, frame.Y, Math.Max(0, given.Width), frame.Height), others, canvas, Document.Gap, tolerance, minimumWidth, upper);
            frame.Width = Math.Clamp(caught ?? Document.Snap(given.Width), minimumWidth, upper);
        }
        else if (!horizontal && Math.Abs(given.Height - original.Height) > .001)
        {
            var upper = Math.Max(minimumHeight, maximumHeight - frame.Y);
            var caught = others is null
                ? null
                : OsdTileSnapping.SnapHeight(new Rect(frame.X, frame.Y, frame.Width, Math.Max(0, given.Height)), others, canvas, Document.Gap, tolerance, minimumHeight, upper);
            frame.Height = Math.Clamp(caught ?? Document.Snap(given.Height), minimumHeight, upper);
        }

        if (tile.IsRunHistory)
        {
            frame.Height = original.Height;
        }

        if (tile.Kind == "icon" && frame != original)
        {
            // A glyph: both sides grow together, or only an empty box would.
            var factor = horizontal ? frame.Width / original.Width : frame.Height / original.Height;
            var minimum = Math.Max(minimumWidth / original.Width, minimumHeight / original.Height);
            var maximum = Math.Min((maximumWidth - frame.X) / original.Width, (maximumHeight - frame.Y) / original.Height);
            factor = Math.Clamp(factor, Math.Min(minimum, maximum), maximum);
            frame.Width = original.Width * factor;
            frame.Height = original.Height * factor;
        }
        else if (holds && _state.ScaleContainerContents && frame != original)
        {
            // What it holds scales evenly, so the canvas inside its padding keeps its proportions.
            double innerWidth = original.Width - padding, innerHeight = original.Height - padding;
            var factor = horizontal ? (frame.Width - padding) / innerWidth : (frame.Height - padding) / innerHeight;
            var minimum = Math.Max((minimumWidth - padding) / innerWidth, (minimumHeight - padding) / innerHeight);
            var maximum = Math.Min((maximumWidth - frame.X - padding) / innerWidth, (maximumHeight - frame.Y - padding) / innerHeight);
            factor = Math.Clamp(factor, Math.Min(minimum, maximum), maximum);

            if (horizontal)
            {
                frame.Width = (innerWidth * factor) + padding;
                frame.Height = Math.Min(Math.Max(Math.Round((innerHeight * factor) + padding, 2), minimumHeight), maximumHeight - frame.Y);
            }
            else
            {
                frame.Height = (innerHeight * factor) + padding;
                frame.Width = Math.Min(Math.Max(Math.Round((innerWidth * factor) + padding, 2), minimumWidth), maximumWidth - frame.X);
            }
        }

        return (frame, others is null || frame == original ? [] : OsdTileSnapping.ResizeGuides(frame, horizontal, others, canvas, Document.Gap));
    }

    private double MinimumWidth(OsdDesignTile tile) =>
        (_state.IsInsideContainer || tile.Kind is "container" or "icon" or "image" || tile.IsVerticalBar ? 8 : 64) + (2 * Document.EffectivePadding(tile));

    private double MinimumHeight(OsdDesignTile tile) => _state.IsInsideContainer ? 8 + (2 * Document.EffectivePadding(tile)) : 24;

    private static Rect BoxAround(IEnumerable<Rect> frames)
    {
        var box = Rect.Empty;

        foreach (var frame in frames)
        {
            box.Union(frame);
        }

        return box;
    }

    private void GrowCanvas(Rect frame)
    {
        var step = Math.Max(1, Document.GridSize);

        if (frame.Right > Document.Width)
        {
            Document.Width = Math.Min(MaximumWidth(Document.CanvasHeight), Math.Ceiling(frame.Right / step) * step);
        }

        if (frame.Bottom > Document.CanvasHeight)
        {
            Document.CanvasHeight = Math.Min(MaximumHeight(Document.Width), Math.Ceiling(frame.Bottom / step) * step);
        }
    }

    // The renderer's limits: 8192 pixels a side and 16 million in all.
    private double MaximumWidth(double height)
    {
        var maximum = Math.Min(1600, Math.Floor(Math.Floor(16777216 / Math.Ceiling(Math.Max(64, height) * Document.Scale)) / Document.Scale));

        return Document.Width > maximum && Fits(Document.Width, height) ? Document.Width : maximum;
    }

    private double MaximumHeight(double width)
    {
        var maximum = Math.Min(4096, Math.Floor(Math.Floor(16777216 / Math.Ceiling(Math.Max(220, width) * Document.Scale)) / Document.Scale));

        return Document.CanvasHeight > maximum && Fits(width, Document.CanvasHeight) ? Document.CanvasHeight : maximum;
    }

    private bool Fits(double width, double height) =>
        width <= 1600 && height <= 4096 && width * Document.Scale <= 8192 && height * Document.Scale <= 8192
        && Math.Ceiling(width * Document.Scale) * Math.Ceiling(height * Document.Scale) <= 16777216;

    private void Resize(OsdDesignTile tile, double width, double height)
    {
        if (tile.FrameWidth == width && tile.FrameHeight == height)
        {
            return;
        }

        switch (tile)
        {
            case { Kind: "container", Children.Count: > 0 }:
                _state.ResizeContainerTile(tile, width, height);
                break;

            case { Kind: "group", GroupDisplay: "bar" }:
                _state.ResizeGroupBarTile(tile, width, height);
                break;

            case { Kind: "icon" }:
                _state.ResizeIconTile(tile, width, height);
                break;

            case { IsRunHistory: true }:
                // As tall as its rows: only its width follows the frame.
                tile.FrameWidth = width;
                tile.FrameHeight = Document.RunHistoryFrameHeight(tile);
                break;

            default:
                tile.FrameWidth = width;
                tile.FrameHeight = height;
                break;
        }
    }

    private void PlaceNew(OsdDesignTile tile)
    {
        if (!_state.IsInsideContainer)
        {
            if (Document.IsCanvas)
            {
                if (tile.FrameWidth is { } width)
                {
                    tile.FrameWidth = Math.Clamp(width, MinimumWidth(tile), Document.Width);
                }

                if (tile.FrameHeight is { } height)
                {
                    tile.FrameHeight = Math.Max(24, height);
                }

                Document.PlaceTile(tile, Document.NextFreePosition(tile));
            }

            return;
        }

        tile.Padding ??= 0;
        tile.BackgroundColor ??= "#00000000";

        var available = Document.CanvasSize(_state.EditingContainer);
        var natural = Document.DefaultFrame(tile);

        Resize(tile, Math.Min(available.Width, tile.FrameWidth ?? natural.Width), Math.Min(available.Height, tile.FrameHeight ?? natural.Height));

        var size = new Size(tile.FrameWidth!.Value, tile.FrameHeight!.Value);
        var occupied = _state.EditingTiles.Where(other => !ReferenceEquals(other, tile)).Select(Document.TileFrame).ToArray();
        var step = Math.Max(1, Document.GridSize);
        var xs = occupied.Select(frame => Math.Ceiling((frame.Right + step) / step) * step).Prepend(0).Distinct().Order().ToArray();
        var ys = occupied.Select(frame => Math.Ceiling((frame.Bottom + step) / step) * step).Prepend(0).Distinct().Order().ToArray();

        // Where nothing is free the copy lies on the others: layers may overlap, and nothing makes room.
        var place = ys.SelectMany(y => xs.Select(x => new Rect(x, y, size.Width, size.Height)))
            .Where(candidate => candidate.Right <= available.Width && candidate.Bottom <= available.Height && !occupied.Any(frame => frame.IntersectsWith(candidate)))
            .FirstOrDefault();

        tile.X = Math.Clamp(Document.Snap(place.X), 0, Math.Max(0, available.Width - size.Width));
        tile.Y = Math.Clamp(Document.Snap(place.Y), 0, Math.Max(0, available.Height - size.Height));
    }
}
