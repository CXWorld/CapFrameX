using System.Windows;
using CapFrameX.OSD.Controls;
using CapFrameX.Service.Contracts.Overlay;

namespace CapFrameX.Service.OverlayEditor;

// Several tiles at once, containers, and the tiles of another design. The rules are in the model; what the code of 1.x's
// window adds to them (OsdEditorControl.Selection.cs, TryDropIntoContainer and MoveElementToParent) is kept as it is there.
// Beyond it the pointer moves several selected tiles as one, and what goes into a container is caught by the tiles in it.
internal sealed partial class EditingSession
{
    /// <summary>The designs whose tiles an edit adds, by their ids.</summary>
    private readonly Dictionary<string, OsdDesignDocument> _others = new(StringComparer.Ordinal);

    /// <summary>The designs operations take tiles from, which <see cref="AddOtherAsync"/> has to bring before the edit.</summary>
    public static IEnumerable<string> OthersIn(IEnumerable<OverlayEditOperation> operations) => operations
        .Where(operation => operation.Op == OverlayEditOperations.MergeProfile)
        .Select(operation => operation.Profile)
        .OfType<string>()
        .Distinct(StringComparer.Ordinal);

    /// <summary>Brings a design whose tiles the next edit adds.</summary>
    /// <param name="id">What the edit calls it.</param>
    /// <param name="json">The design as it was saved.</param>
    /// <param name="cancellationToken">Cancels asking the renderer for the places of its tiles.</param>
    /// <exception cref="EditRefusedException">1.x's designer would not open it.</exception>
    public async Task AddOtherAsync(string id, string json, CancellationToken cancellationToken = default)
    {
        try
        {
            var document = OsdDesignDocument.FromJson(json);

            // A flow design gets the places its tiles have, as when it is edited itself.
            await ArrangeAsync(document, _renderer, cancellationToken);
            _others[id] = document;
        }
        catch (Exception exception) when (IsRefusal(exception))
        {
            throw new EditRefusedException(MessageOf(exception));
        }
    }

    private void Merge(OverlayEditOperation operation)
    {
        var other = _others.GetValueOrDefault(operation.Profile ?? string.Empty)
            ?? throw new EditRefusedException("The operation names no other overlay.");

        if (operation.Parts?.Any(part => part < 0 || part >= other.Tiles.Count) == true)
        {
            throw new EditRefusedException("The other overlay has no such tile.");
        }

        // They join the design's own tiles, whatever container is being edited.
        _state.RestoreEditingPath([]);
        Document.EnableCanvas(_measured?.Tiles);
        _state.SelectTiles(Document.Merge(other, operation.Parts?.Distinct().Select(part => other.Tiles[part])));
    }

    private void PlaceIntoContainer(OverlayEditOperation operation)
    {
        var tiles = EnterAll(PathsOf(operation));

        if (tiles.Any(tile => tile.Locked == true) || !_state.CanEditScope)
        {
            throw new EditRefusedException(OsdLocalization.T("Editor_SelectionLocked"));
        }

        RoomFor(new OsdDesignTile());
        Document.EnableCanvas(_measured?.Tiles);
        _state.SelectedTile = Document.GroupIntoContainer(tiles);
    }

    /// <summary>Moves several tiles as one, or copies of them.</summary>
    private void PlaceAll(OverlayEditOperation operation)
    {
        var frame = FrameIn(operation.Frame);
        var tiles = EnterAll(PathsOf(operation)).Select(Free).ToArray();

        Document.EnableCanvas(_measured?.Tiles);

        if (!_state.IsInsideContainer)
        {
            GrowCanvas(frame);
        }

        if (operation.Copy)
        {
            RoomFor(tiles);

            // Above all others, in the order the tiles themselves have.
            var copies = tiles.ToDictionary(tile => tile, tile => tile.Copy());

            foreach (var tile in _state.EditingTiles.Where(copies.ContainsKey).ToArray())
            {
                _state.EditingTiles.Add(copies[tile]);
            }

            tiles = [.. tiles.Select(tile => copies[tile])];
        }

        var box = BoxAround(tiles.Select(Document.TileFrame));

        foreach (var tile in tiles)
        {
            tile.X += frame.X - box.X;
            tile.Y += frame.Y - box.Y;
        }

        _state.SelectTiles(tiles, tiles[^1]);
    }

    /// <summary>Puts tiles, or copies of them, into another container or out of theirs.</summary>
    private void PutInto(OverlayEditOperation operation, string parent)
    {
        var paths = PathsOf(operation);
        var tiles = EnterAll(paths).Select(Free).ToArray();
        var from = _state.EditingTiles;

        var inwards = EnterOther(paths, parent);

        if (operation.Copy)
        {
            RoomFor(tiles);
        }

        // In the order they are drawn in, with the place they have in the picture.
        var moved = from.Where(tiles.Contains)
            .Select(tile => (Original: tile, Tile: operation.Copy ? tile.Copy() : tile, Frame: Document.AbsoluteTileFrame(tile)))
            .ToArray();

        if (!operation.Copy)
        {
            foreach (var tile in tiles)
            {
                from.Remove(tile);
            }
        }

        var index = Math.Clamp(operation.Index ?? int.MaxValue, 0, _state.EditingTiles.Count);

        foreach (var (_, tile, frame) in moved)
        {
            var size = SizeHere(tile, frame, inwards);

            // Where the others are is said when all have their size; until then nothing is past the edge.
            tile.X = tile.Y = 0;
            _state.EditingTiles.Insert(index++, tile);
            PutIn(tile, () => Resize(tile, size.Width, size.Height));
        }

        var container = _state.EditingContainer;
        var room = CanvasHere;
        var inner = container is null ? default : InnerCorner(container);
        var box = BoxAround(moved.Select(entry => new Rect(entry.Frame.X, entry.Frame.Y, entry.Tile.FrameWidth!.Value, entry.Tile.FrameHeight!.Value)));

        if (box.Width > room.Width + .001 || box.Height > room.Height + .001)
        {
            throw container is null ? new EditRefusedException("The design is too small for them.") : NoRoom("them");
        }

        Point place;

        if (operation.Frame is not null)
        {
            place = new Point(operation.Frame.X, operation.Frame.Y);

            if (container is null)
            {
                GrowCanvas(new Rect(place.X, place.Y, box.Width, box.Height));
            }
        }
        else
        {
            place = new Point(
                Math.Clamp(Document.Snap(box.X - inner.X), 0, Math.Max(0, room.Width - box.Width)),
                Math.Clamp(Document.Snap(box.Y - inner.Y), 0, Math.Max(0, room.Height - box.Height)));
        }

        foreach (var (_, tile, frame) in moved)
        {
            tile.X = place.X + (frame.X - box.X);
            tile.Y = place.Y + (frame.Y - box.Y);
        }

        _state.SelectTiles(moved.Select(entry => entry.Tile), moved.Single(entry => ReferenceEquals(entry.Original, tiles[^1])).Tile);
    }

    /// <summary>Says where tiles would land in a container they are not in.</summary>
    private OverlaySnapDto SnapInto(OverlaySnapRequest request, string parent)
    {
        var paths = request.Paths ?? [request.Path];
        var tiles = EnterAll(paths).Select(Free).ToArray();

        if (request.Gesture != OverlayGestures.Move || request.Frame is not { } given || !double.IsFinite(given.X + given.Y + request.Tolerance))
        {
            throw new EditRefusedException("The request needs a tile that is moved, and a place.");
        }

        var frames = tiles.Select(Document.AbsoluteTileFrame).ToArray();

        var inwards = EnterOther(paths, parent);
        var root = !_state.IsInsideContainer;
        var room = CanvasHere;
        var box = BoxAround(tiles.Zip(frames, (tile, frame) => SizeHere(tile.Copy(), frame, inwards) is var size ? new Rect(frame.X, frame.Y, size.Width, size.Height) : default));

        if (!root && (box.Width > room.Width + .001 || box.Height > room.Height + .001))
        {
            throw NoRoom("them");
        }

        // It comes from elsewhere: there is no coordinate here it could keep.
        return Answer(Moved(
            new Rect(double.MinValue, double.MinValue, box.Width, box.Height),
            given,
            request.Free ? null : [.. _state.EditingTiles.Select(Document.TileFrame)],
            room,
            root,
            request.Tolerance));
    }

    /// <summary>The size of the level being edited, in a design whose tiles have places.</summary>
    private Size CanvasHere => _state.EditingContainer is { } container ? Document.CanvasSize(container) : new Size(Document.Width, Document.CanvasHeight);

    private Point InnerCorner(OsdDesignTile container)
    {
        var frame = Document.AbsoluteTileFrame(container);
        var padding = Document.EffectivePadding(container);

        return new Point(frame.X + padding, frame.Y + padding);
    }

    /// <summary>Goes to another level than that of the tiles.</summary>
    /// <returns>Whether it is one in a container of their level, and not around it or beside it.</returns>
    private bool EnterOther(IReadOnlyList<string> paths, string parent)
    {
        if (paths.Any(path => parent == path || parent.StartsWith(path + '/', StringComparison.Ordinal)))
        {
            throw new EditRefusedException("A container cannot go into itself.");
        }

        // With the slash, which that of the design itself has not.
        var level = paths[0][..(paths[0].LastIndexOf('/') + 1)];

        if (level.TrimEnd('/') == parent)
        {
            throw new EditRefusedException("It is there already.");
        }

        EnterLevel(parent);

        return parent.StartsWith(level, StringComparison.Ordinal);
    }

    /// <summary>
    /// The size of a tile that arrives at the level being edited: no larger than that, and large enough to be read there. One
    /// that goes into a container lies on it, without the design's background and spacing, unless somebody chose them for it.
    /// </summary>
    private Size SizeHere(OsdDesignTile tile, Rect frame, bool inwards)
    {
        if (inwards)
        {
            tile.Padding ??= 0;
            tile.BackgroundColor ??= "#00000000";
        }

        var room = CanvasHere;
        var width = Math.Min(Math.Max(frame.Width, MinimumWidth(tile)), room.Width);
        var height = Math.Min(Math.Max(frame.Height, MinimumHeight(tile)), room.Height);

        if (tile.IsRunHistory)
        {
            return new Size(width, Document.RunHistoryFrameHeight(tile));
        }

        if (tile is { Kind: "container", Children.Count: > 0 } && _state.ScaleContainerContents && width != frame.Width != (height != frame.Height))
        {
            // One side alone takes the other one along, so that what it holds keeps its proportions (ResizeContainerTile).
            var padding = 2 * Document.EffectivePadding(tile);
            var factor = width != frame.Width ? (width - padding) / (frame.Width - padding) : (height - padding) / (frame.Height - padding);

            return width != frame.Width
                ? new Size(width, Math.Round(((frame.Height - padding) * factor) + padding, 2))
                : new Size(Math.Round(((frame.Width - padding) * factor) + padding, 2), height);
        }

        return new Size(width, height);
    }
}
