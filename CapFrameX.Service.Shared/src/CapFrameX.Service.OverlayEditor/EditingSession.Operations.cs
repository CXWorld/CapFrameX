using System.Globalization;
using System.Text.Json;
using System.Windows;
using CapFrameX.OSD.Controls;
using CapFrameX.Service.Contracts.Overlay;

namespace CapFrameX.Service.OverlayEditor;

internal sealed partial class EditingSession
{
    private void Apply(OverlayEditOperation operation)
    {
        _state.ScaleContainerContents = !operation.KeepContents;

        switch (operation.Op)
        {
            case OverlayEditOperations.PlaceTile:
                Place(operation);
                break;

            case OverlayEditOperations.Nudge:
                Nudge(operation);
                break;

            case OverlayEditOperations.UpdateTile:
                Update(operation);
                break;

            case OverlayEditOperations.AddTile:
                Add(operation);
                break;

            case OverlayEditOperations.BindTile:
                BindAnew(operation);
                break;

            case OverlayEditOperations.DuplicateTile:
                Duplicate(Free(Enter(operation.Path)));
                break;

            case OverlayEditOperations.RemoveTile:
                Remove(operation);
                break;

            case OverlayEditOperations.MoveTile when operation.Parent is not null:
                PutInto(operation, operation.Parent);
                break;

            case OverlayEditOperations.MoveTile:
                var moved = Free(Enter(operation.Path));
                var to = operation.Index ?? throw new EditRefusedException("The operation needs an index.");
                _state.EditingTiles.Move(_state.EditingTiles.IndexOf(moved), Math.Clamp(to, 0, _state.EditingTiles.Count - 1));
                _state.SelectedTile = moved;
                break;

            case OverlayEditOperations.ResetColors:
                OsdTileStyle.Reset(Free(Enter(operation.Path)));
                break;

            case OverlayEditOperations.CopyStyle:
                Free(Enter(operation.Path));
                _state.CopyStyleToSameKind();
                break;

            case OverlayEditOperations.SetDocument:
                SetDocument(operation);
                break;

            case OverlayEditOperations.EnableCanvas:
                Document.EnableCanvas(_measured?.Tiles);
                break;

            case OverlayEditOperations.PlaceIntoContainer:
                PlaceIntoContainer(operation);
                break;

            case OverlayEditOperations.TrimContainer:
                Document.TrimContainer(Free(Enter(operation.Path)) is { Kind: "container" } container
                    ? container
                    : throw new EditRefusedException("This tile is no container."));
                break;

            case OverlayEditOperations.MergeProfile:
                Merge(operation);
                break;

            case OverlayEditOperations.UpdateGroupMembers:
                UpdateMembers(operation);
                break;

            case OverlayEditOperations.ShowGroupMembers:
                ShowMembers(EnterGroup(operation));
                break;

            case OverlayEditOperations.RefreshGroupMembers:
                RefreshMembers(EnterGroup(operation));
                break;

            case OverlayEditOperations.NumberGroupMembers:
                Document.NumberGroupMembers(EnterGroup(operation));
                break;

            case OverlayEditOperations.ResetGroupMemberLabels:
                ResetMemberLabels(EnterGroup(operation));
                break;

            case OverlayEditOperations.FitGroupToContent:
                FitGroup(EnterGroup(operation));
                break;

            default:
                throw new EditRefusedException($"The editor does not know the operation '{operation.Op}'.");
        }
    }

    /// <summary>Goes to the level of a tile and selects it.</summary>
    private OsdDesignTile Enter(string? path)
    {
        var parts = (path ?? string.Empty).Split('/');
        var indices = new int[parts.Length];

        for (var index = 0; index < parts.Length; index++)
        {
            if (!int.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out indices[index]))
            {
                throw new EditRefusedException($"'{path}' is not the path of a tile.");
            }
        }

        var level = indices[..^1];

        if (!_state.CaptureEditingPath().SequenceEqual(level))
        {
            _state.RestoreEditingPath(level);
        }

        if (!_state.CaptureEditingPath().SequenceEqual(level) || _state.EditingTiles.ElementAtOrDefault(indices[^1]) is not { } tile)
        {
            throw new EditRefusedException($"The design has no tile '{path}'.");
        }

        _state.SelectedTile = tile;

        return tile;
    }

    private static IReadOnlyList<string> PathsOf(OverlayEditOperation operation) => operation.Paths ?? (operation.Path is { } path ? [path] : []);

    private OsdDesignTile[] EnterAll(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            throw new EditRefusedException("The operation names no tile.");
        }

        if (paths.Select(path => path[..Math.Max(0, path.LastIndexOf('/'))]).Distinct().Count() > 1)
        {
            throw new EditRefusedException("The tiles are not of one level.");
        }

        return [.. paths.Distinct().Select(Enter)];
    }

    private OsdDesignTile Free(OsdDesignTile tile) =>
        tile.Locked == true || !_state.CanEditScope ? throw new EditRefusedException("The tile is locked.") : tile;

    private void Place(OverlayEditOperation operation)
    {
        if (operation.Paths is { Count: > 1 })
        {
            PlaceAll(operation);

            return;
        }

        var frame = FrameIn(operation.Frame);
        var tile = Free(EnterAll(PathsOf(operation))[0]);

        Document.EnableCanvas(_measured?.Tiles);

        if (!_state.IsInsideContainer)
        {
            GrowCanvas(frame);
        }

        if (operation.Copy)
        {
            RoomFor(tile);
            tile = tile.Copy();
            _state.EditingTiles.Add(tile);
        }

        Resize(tile, frame.Width, frame.Height);

        // The frame was caught and kept inside when the pointer was there; once more would move it off its outline.
        tile.X = frame.X;
        tile.Y = frame.Y;
        _state.SelectedTile = tile;
    }

    private void Nudge(OverlayEditOperation operation)
    {
        var tiles = EnterAll(PathsOf(operation)).Where(tile => tile.Locked != true && _state.CanEditScope).ToArray();

        if (tiles.Length == 0)
        {
            throw new EditRefusedException("The tile is locked.");
        }

        if (!_state.IsCanvasLayout)
        {
            throw new EditRefusedException("The design arranges its tiles itself. Move one with the pointer first.");
        }

        // Several tiles move as one: by what the tile nearest to the edge still can.
        var size = Document.CanvasSize(_state.EditingContainer);
        double x = operation.X, y = operation.Y;

        foreach (var frame in tiles.Select(Document.TileFrame))
        {
            x = Math.Clamp(x, Math.Min(0, -frame.X), Math.Max(0, size.Width - frame.Right));
            y = Math.Clamp(y, Math.Min(0, -frame.Y), Math.Max(0, size.Height - frame.Bottom));
        }

        foreach (var tile in tiles)
        {
            tile.X += x;
            tile.Y += y;
        }

        _state.SelectTiles(tiles, tiles[^1]);
    }

    private void Update(OverlayEditOperation operation)
    {
        var tile = Enter(operation.Path);

        foreach (var (name, value) in operation.Values ?? throw new EditRefusedException("The operation needs values."))
        {
            if (name == "locked")
            {
                // The one thing a locked tile lets be changed, but not inside a locked container.
                if (!_state.CanEditScope)
                {
                    throw new EditRefusedException("The tile is in a locked container.");
                }

                tile.Locked = Flag(name, value) ? true : null;
                continue;
            }

            Free(tile);

            if (name is "x" or "y" or "frameWidth" or "frameHeight")
            {
                Document.EnableCanvas(_measured?.Tiles);
            }

            switch (name)
            {
                case "x":
                    tile.X = Number(name, value);
                    break;

                case "y":
                    tile.Y = Number(name, value);
                    break;

                case "frameWidth":
                    _state.SelectedFrameWidth = Number(name, value);
                    break;

                case "frameHeight":
                    _state.SelectedFrameHeight = Number(name, value);
                    break;

                default:
                    SetField(tile, name, value);
                    break;
            }
        }
    }

    private void SetDocument(OverlayEditOperation operation)
    {
        foreach (var (name, value) in operation.Values ?? throw new EditRefusedException("The operation needs values."))
        {
            switch (name)
            {
                case "gridSize":
                    Document.GridSize = Number(name, value);
                    break;

                case "showGrid":
                    Document.ShowGrid = Flag(name, value);
                    break;

                case "snapToGrid":
                    Document.SnapToGrid = Flag(name, value);
                    break;

                case "fontFamily":
                    Document.FontFamily = Text(name, value);
                    break;

                case "tileOpacity":
                    Document.TileOpacity = Number(name, value);
                    break;

                default:
                    throw new EditRefusedException($"The field '{name}' of a design cannot be changed here.");
            }
        }
    }

    private void Remove(OverlayEditOperation operation)
    {
        var tiles = EnterAll(PathsOf(operation));

        if (tiles.Any(tile => tile.Locked == true) || !_state.CanEditScope)
        {
            throw new EditRefusedException(tiles.Length > 1 ? OsdLocalization.T("Editor_SelectionLocked") : "The tile is locked.");
        }

        if (!_state.IsInsideContainer && _state.EditingTiles.Count <= tiles.Length)
        {
            throw new EditRefusedException(OsdLocalization.T("Editor_269"));
        }

        var first = tiles.Min(_state.EditingTiles.IndexOf);

        foreach (var tile in tiles)
        {
            _state.EditingTiles.Remove(tile);
        }

        _state.SelectedTile = _state.EditingTiles.ElementAtOrDefault(Math.Min(first, _state.EditingTiles.Count - 1));
    }

    private void Duplicate(OsdDesignTile tile)
    {
        RoomFor(tile);

        var copy = tile.Copy();

        PlaceNew(copy);
        _state.EditingTiles.Insert(_state.EditingTiles.IndexOf(tile) + 1, copy);
        _state.SelectedTile = copy;
    }

    private void RoomFor(params OsdDesignTile[] tiles)
    {
        if (Document.EnumerateTiles().Count() > OsdDesignDocument.MaximumTiles - tiles.Sum(Count))
        {
            throw new EditRefusedException(OsdLocalization.T("Editor_228"));
        }

        static int Count(OsdDesignTile tile) => 1 + tile.Children.Sum(Count);
    }

    private static double Number(string name, JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number)
            ? number
            : throw new EditRefusedException($"The field '{name}' needs a number.");

    private static bool Flag(string name, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False or JsonValueKind.Null => false,
        _ => throw new EditRefusedException($"The field '{name}' is either on or off."),
    };

    private static string Text(string name, JsonElement value) => value.ValueKind == JsonValueKind.String
        ? value.GetString()!
        : throw new EditRefusedException($"The field '{name}' needs a text.");
}
