using System.Text.Json;

namespace CapFrameX.Service.Contracts.Overlay;

/// <summary>Opens a design of the user's for editing.</summary>
/// <param name="ProfileId">The profile. A shipped design is copied first.</param>
public sealed record OpenOverlayEditorRequest(string ProfileId);

/// <summary>The designs that are being edited.</summary>
/// <param name="Sessions">One entry each.</param>
public sealed record OverlayEditorsResponse(IReadOnlyList<OverlayEditorSummaryDto> Sessions);

/// <summary>That a design is being edited.</summary>
/// <param name="Id">The editing session.</param>
/// <param name="ProfileId">The profile it saves to.</param>
/// <param name="Dirty">Whether there is something to save.</param>
public sealed record OverlayEditorSummaryDto(string Id, string ProfileId, bool Dirty);

/// <summary>A design that is being edited, as it stands.</summary>
/// <param name="Id">The editing session.</param>
/// <param name="ProfileId">The profile it saves to.</param>
/// <param name="Revision">Grows with every change. An edit names the one it was made on.</param>
/// <param name="Dirty">Whether there is something to save.</param>
/// <param name="CanUndo">Whether there is an edit to take back.</param>
/// <param name="CanRedo">Whether there is one to bring back.</param>
/// <param name="Document">What belongs to the design as a whole.</param>
/// <param name="Tiles">Its tiles, the first one drawn first.</param>
/// <param name="Selection">The paths of the tiles the last edit leaves selected.</param>
public sealed record OverlayEditorDto(
    string Id,
    string ProfileId,
    int Revision,
    bool Dirty,
    bool CanUndo,
    bool CanRedo,
    OverlayEditorDocumentDto Document,
    IReadOnlyList<OverlayEditorTileDto> Tiles,
    IReadOnlyList<string> Selection);

/// <summary>What belongs to a design as a whole, in its own units and under the names of CapFrameX 1.x.</summary>
/// <param name="Layout">One of <see cref="OverlayEditorLayouts"/>.</param>
/// <param name="Width">How wide it is.</param>
/// <param name="CanvasHeight">How high it is.</param>
/// <param name="Scale">How large a unit is drawn at 100 %.</param>
/// <param name="GridSize">The cell of the grid tiles snap to.</param>
/// <param name="ShowGrid">Whether the editor shows the grid.</param>
/// <param name="SnapToGrid">Whether a moved tile lands on the grid.</param>
/// <param name="FullWidth">Whether it spans the game's picture between the margins.</param>
public sealed record OverlayEditorDocumentDto(
    string Layout,
    double Width,
    double CanvasHeight,
    double Scale,
    double GridSize,
    bool ShowGrid,
    bool SnapToGrid,
    bool FullWidth);

/// <summary>How a design arranges its tiles.</summary>
public static class OverlayEditorLayouts
{
    /// <summary>Every tile has a place and a size.</summary>
    public const string Canvas = "canvas";

    /// <summary>The tiles follow each other in columns. Moving one turns the design into a canvas.</summary>
    public const string Grid = "grid";
}

/// <summary>A tile of a design that is being edited.</summary>
/// <param name="Path">Its place: <c>2</c> is the third tile, <c>2/0</c> the first one in that container.</param>
/// <param name="Kind">What it is, for example <c>metric</c>.</param>
/// <param name="Frame">Where it lies, in units of the design, within its container.</param>
/// <param name="Bounds">Where it lies in the design.</param>
/// <param name="Locked">Whether it is protected from being moved and changed. The tiles of a locked container are too.</param>
/// <param name="FixedHeight">Whether its height follows from its content.</param>
/// <param name="Fields">Its fields under the names of CapFrameX 1.x, without pictures and without the tiles it holds.</param>
/// <param name="Children">The tiles it holds.</param>
public sealed record OverlayEditorTileDto(
    string Path,
    string Kind,
    OverlayFrameDto Frame,
    OverlayFrameDto Bounds,
    bool Locked,
    bool FixedHeight,
    JsonElement Fields,
    IReadOnlyList<OverlayEditorTileDto> Children);

/// <summary>A rectangle in units of the design.</summary>
/// <param name="X">Its left edge.</param>
/// <param name="Y">Its top edge.</param>
/// <param name="Width">How wide it is.</param>
/// <param name="Height">How high it is.</param>
public sealed record OverlayFrameDto(double X, double Y, double Width, double Height);

/// <summary>Changes a design that is being edited: all of it or nothing, and one step to take back.</summary>
/// <param name="Revision">The revision the edit was made on.</param>
/// <param name="Operations">What to do, in this order.</param>
/// <param name="Continues">Whether it goes on with the last edit, as a key held down does. Both are then one step.</param>
public sealed record OverlayEditRequest(int Revision, IReadOnlyList<OverlayEditOperation> Operations, bool Continues = false);

/// <summary>One operation of an edit.</summary>
/// <param name="Op">One of <see cref="OverlayEditOperations"/>.</param>
/// <param name="Path">The tile.</param>
/// <param name="Paths">The tiles, all of one level.</param>
/// <param name="Frame">Where the tile lies afterwards.</param>
/// <param name="Copy">Whether a copy is placed and the tile stays.</param>
/// <param name="X">How far to the right.</param>
/// <param name="Y">How far down.</param>
/// <param name="Index">The place in the drawing order, 0 for the first one drawn.</param>
/// <param name="Values">Fields by name. <c>null</c> takes a value away.</param>
public sealed record OverlayEditOperation(
    string Op,
    string? Path = null,
    IReadOnlyList<string>? Paths = null,
    OverlayFrameDto? Frame = null,
    bool Copy = false,
    double X = 0,
    double Y = 0,
    int? Index = null,
    IReadOnlyDictionary<string, JsonElement>? Values = null);

/// <summary>What an edit can do. The names are those of CapFrameX 1.x's MCP tools where they have the operation.</summary>
public static class OverlayEditOperations
{
    /// <summary>Places a tile, or a copy of it, at <c>frame</c>: what a drag and a resize end with.</summary>
    public const string PlaceTile = "placeTile";

    /// <summary>Moves the tiles of <c>paths</c> by <c>x</c> and <c>y</c>, as far as the design reaches.</summary>
    public const string Nudge = "nudge";

    /// <summary>Changes fields of a tile to <c>values</c>.</summary>
    public const string UpdateTile = "updateTile";

    /// <summary>Copies a tile to the first free place.</summary>
    public const string DuplicateTile = "duplicateTile";

    /// <summary>Removes the tiles of <c>paths</c>.</summary>
    public const string RemoveTile = "removeTile";

    /// <summary>Puts a tile at <c>index</c> of the drawing order.</summary>
    public const string MoveTile = "moveTile";

    /// <summary>Changes fields of the design to <c>values</c>.</summary>
    public const string SetDocument = "setDocument";

    /// <summary>Gives every tile of a flow design the place it has.</summary>
    public const string EnableCanvas = "enableCanvas";
}

/// <summary>Takes back, or brings back, the last edit.</summary>
/// <param name="Revision">The revision the request was made on.</param>
public sealed record OverlayEditorStepRequest(int Revision);

/// <summary>Saves a design that is being edited to its profile.</summary>
/// <param name="Revision">The revision to save.</param>
/// <param name="Overwrite">Saves also when the profile was changed elsewhere meanwhile.</param>
public sealed record SaveOverlayEditorRequest(int Revision, bool Overwrite = false);

/// <summary>Asks where a tile lands that is being moved or resized. Nothing changes.</summary>
/// <param name="Path">The tile.</param>
/// <param name="Gesture">One of <see cref="OverlayGestures"/>.</param>
/// <param name="Frame">Where the pointer has it, in units of its level.</param>
/// <param name="Tolerance">From how far away another tile catches it, in units of the design.</param>
/// <param name="Free">Whether other tiles do not catch it. The grid still does.</param>
/// <param name="Copy">Whether the tile itself stays, and may catch its copy.</param>
public sealed record OverlaySnapRequest(
    string Path,
    string Gesture,
    OverlayFrameDto Frame,
    double Tolerance = 6,
    bool Free = false,
    bool Copy = false);

/// <summary>What the pointer does to a tile.</summary>
public static class OverlayGestures
{
    /// <summary>It moves it.</summary>
    public const string Move = "move";

    /// <summary>It drags its right edge.</summary>
    public const string Width = "width";

    /// <summary>It drags its bottom edge.</summary>
    public const string Height = "height";
}

/// <summary>Where a tile lands, and why there.</summary>
/// <param name="Frame">Its frame, in units of its level.</param>
/// <param name="Guides">Lines that show what it aligns with.</param>
public sealed record OverlaySnapDto(OverlayFrameDto Frame, IReadOnlyList<OverlayGuideDto> Guides);

/// <summary>A line of the editor, in units of the level.</summary>
/// <param name="Distance">A distance that equals another one; else edges or centres that align.</param>
/// <param name="X1">Where it begins.</param>
/// <param name="Y1">Where it begins.</param>
/// <param name="X2">Where it ends.</param>
/// <param name="Y2">Where it ends.</param>
public sealed record OverlayGuideDto(bool Distance, double X1, double Y1, double X2, double Y2);

/// <summary>An editing session changed, or ended.</summary>
/// <param name="Id">The session.</param>
/// <param name="Revision">Its revision, or <c>null</c> when it ended.</param>
public sealed record OverlayEditorChangedDto(string Id, int? Revision);
