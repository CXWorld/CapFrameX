using System.Text.Json;

namespace CapFrameX.Service.Contracts.Overlay;

/// <summary>What a tile can read.</summary>
/// <param name="Sources">The readings every PC has first, then this PC's sensors.</param>
/// <param name="Groups">What a tile can show many of at once.</param>
public sealed record OverlaySourcesResponse(IReadOnlyList<OverlaySourceDto> Sources, IReadOnlyList<OverlaySourceGroupDto> Groups);

/// <summary>Something a tile can read.</summary>
/// <param name="Key">What a design writes for it.</param>
/// <param name="Name">What it is called.</param>
/// <param name="Unit">The unit of its values; empty without one.</param>
/// <param name="Category">What it belongs to.</param>
/// <param name="Device">The hardware of a single sensor; <c>null</c> for a reading every PC has by its meaning.</param>
/// <param name="IsText">Whether it is a text and no number.</param>
/// <param name="Available">Whether this PC has it.</param>
/// <param name="Meaning">
/// The key of the reading by its meaning that a tile gets when this sensor is chosen for it: every PC has that, and here it is this sensor.
/// <c>null</c> for a sensor that is written by its name.
/// </param>
public sealed record OverlaySourceDto(string Key, string Name, string Unit, string Category, string? Device, bool IsText, bool Available, string? Meaning = null);

/// <summary>Readings of one sort, one for each core or thread of the processor, for a group tile.</summary>
/// <param name="Key">What a design writes for it, on any PC: <c>role:cpu-loads</c>, or <c>role:cpu-loads|P</c> for the P-cores.</param>
/// <param name="Name">What it is called.</param>
/// <param name="Unit">The unit of its values.</param>
/// <param name="Members">What this PC has of it.</param>
public sealed record OverlaySourceGroupDto(string Key, string Name, string Unit, IReadOnlyList<OverlaySourceGroupMemberDto> Members);

/// <summary>A reading of a group.</summary>
/// <param name="Key">What a design writes for it: <c>role:cpu-loads/3</c> is the third one, whichever processor it is.</param>
/// <param name="Name">What the sensor behind it is called here.</param>
/// <param name="CoreType"><c>P</c>, <c>E</c>, <c>LPE</c>, <c>D</c> or <c>LP</c>; <c>null</c> where the cores are all alike.</param>
/// <param name="Core">The number of the core.</param>
/// <param name="Thread">The number of its thread; <c>null</c> for a reading of the whole core.</param>
public sealed record OverlaySourceGroupMemberDto(string Key, string Name, string? CoreType, int Core, int? Thread);

/// <summary>The fonts a design can name.</summary>
/// <param name="Fonts">By name.</param>
public sealed record OverlayFontsResponse(IReadOnlyList<OverlayFontDto> Fonts);

/// <summary>A font the overlay draws on this PC.</summary>
/// <param name="Name">What a design writes for it.</param>
/// <param name="Everywhere">Whether the overlay looks the same with it on Windows and on Linux. Elsewhere another font may take its place.</param>
public sealed record OverlayFontDto(string Name, bool Everywhere);

/// <summary>The templates a new design can begin with.</summary>
/// <param name="Templates">The empty one first.</param>
public sealed record OverlayTemplatesResponse(IReadOnlyList<OverlayTemplateDto> Templates);

/// <summary>A template.</summary>
/// <param name="Id">Its identity.</param>
/// <param name="Name">What it is called.</param>
/// <param name="Category">What it belongs to.</param>
/// <param name="Description">What it shows.</param>
public sealed record OverlayTemplateDto(string Id, string Name, string Category, string Description);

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
/// <param name="Selection">The paths of the tiles the last edit leaves selected, the one whose fields are shown last.</param>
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
/// <param name="OwnWidth">The width it was given. One that arranges its tiles itself is wider where they need more.</param>
/// <param name="Columns">In how many columns a design arranges its tiles that does so itself.</param>
/// <param name="Scale">How large a unit is drawn at 100 %.</param>
/// <param name="Gap">How far apart tiles are put.</param>
/// <param name="Padding">How far from its edge a tile's content begins, where the tile has no padding of its own.</param>
/// <param name="Radius">How round the corners of the tiles are.</param>
/// <param name="GridSize">The cell of the grid tiles snap to.</param>
/// <param name="ShowGrid">Whether the editor shows the grid.</param>
/// <param name="SnapToGrid">Whether a moved tile lands on the grid.</param>
/// <param name="FullWidth">Whether it spans the game's picture between the margins.</param>
/// <param name="Edge">Where such a design lies: <c>top</c>, <c>bottom</c>, or with <c>anchor</c> where the overlay is put.</param>
/// <param name="PixelShiftEnabled">Whether it asks to be moved by a pixel now and then, which spares an OLED screen.</param>
/// <param name="PixelShiftInterval">How many seconds lie between two moves.</param>
/// <param name="PixelShiftRadius">How many pixels it moves away at most.</param>
/// <param name="FontFamily">The font of every text.</param>
/// <param name="TileOpacity">How opaque the backgrounds of the tiles are, 0 to 1, on top of their own.</param>
/// <param name="Palette">The colours the design has, the most frequent one first.</param>
public sealed record OverlayEditorDocumentDto(
    string Layout,
    double Width,
    double CanvasHeight,
    double OwnWidth,
    int Columns,
    double Scale,
    double Gap,
    double Padding,
    double Radius,
    double GridSize,
    bool ShowGrid,
    bool SnapToGrid,
    bool FullWidth,
    string Edge,
    bool PixelShiftEnabled,
    int PixelShiftInterval,
    int PixelShiftRadius,
    string FontFamily,
    double TileOpacity,
    IReadOnlyList<string> Palette);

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
/// <param name="Editable">The names of those that mean something for it as it is set up, and can be changed.</param>
/// <param name="Reading">What it reads; <c>null</c> for a tile that reads nothing.</param>
/// <param name="SecondReading">What it reads beside that.</param>
/// <param name="Colors">The colours it draws.</param>
/// <param name="Picture">What is known of the picture it shows; <c>null</c> for another tile.</param>
/// <param name="Group">The readings of a group tile and how it arranges them; <c>null</c> for another tile.</param>
/// <param name="Chart">The lines of a chart; <c>null</c> for another tile.</param>
/// <param name="Children">The tiles it holds.</param>
public sealed record OverlayEditorTileDto(
    string Path,
    string Kind,
    OverlayFrameDto Frame,
    OverlayFrameDto Bounds,
    bool Locked,
    bool FixedHeight,
    JsonElement Fields,
    IReadOnlyList<string> Editable,
    OverlayEditorReadingDto? Reading,
    OverlayEditorReadingDto? SecondReading,
    IReadOnlyList<OverlayEditorColorDto> Colors,
    OverlayEditorPictureDto? Picture,
    OverlayEditorGroupDto? Group,
    OverlayEditorChartDto? Chart,
    IReadOnlyList<OverlayEditorTileDto> Children);

/// <summary>The lines of a chart.</summary>
/// <param name="Lines">They share one axis. None for a chart with the single line of its field <c>key</c>.</param>
/// <param name="CanAddLine">Whether there is room for another one.</param>
/// <param name="CanAddThreshold">Whether there is for a stutter threshold, which frame rates have none of.</param>
public sealed record OverlayEditorChartDto(IReadOnlyList<OverlayEditorChartLineDto> Lines, bool CanAddLine, bool CanAddThreshold);

/// <summary>A line of a chart.</summary>
/// <param name="Series">What it follows: <c>frametimes</c>, <c>displaytimes</c>, <c>framerates</c> or <c>framespersecond</c>.</param>
/// <param name="Kind"><c>value</c> for the series itself, <c>stutter</c> for the threshold above which a frame counts as a stutter.</param>
/// <param name="Factor">How many times the moving average the threshold lies at; <c>null</c> for another line.</param>
/// <param name="Label">What the legend calls it.</param>
/// <param name="Color">Its own colour; <c>null</c> for the default.</param>
/// <param name="Effective">The colour it is drawn in.</param>
/// <param name="SeriesChoices">What it could follow beside the other lines.</param>
/// <param name="KindChoices">What it could be beside them.</param>
public sealed record OverlayEditorChartLineDto(
    string Series,
    string Kind,
    double? Factor,
    string Label,
    string? Color,
    string Effective,
    IReadOnlyList<string> SeriesChoices,
    IReadOnlyList<string> KindChoices);

/// <summary>What a group tile shows.</summary>
/// <param name="Readings">Where its readings come from, spelled as in <see cref="OverlaySourceGroupDto.Key"/> unless it names one PC's.</param>
/// <param name="Members">Its readings, also those it does not show.</param>
/// <param name="Bars">How its bars are laid out; <c>null</c> unless it shows bars.</param>
/// <param name="CanFit">Whether its height can be fitted to what it shows. A group of bars with a size of their own always fits.</param>
public sealed record OverlayEditorGroupDto(
    OverlayEditorReadingDto Readings,
    IReadOnlyList<OverlayEditorGroupMemberDto> Members,
    OverlayEditorGroupBarsDto? Bars,
    bool CanFit);

/// <summary>One reading of a group tile.</summary>
/// <param name="Key">The reading.</param>
/// <param name="Name">What it is called, also where this PC does not have it.</param>
/// <param name="Label">What the tile writes beside it.</param>
/// <param name="Shown">Whether the tile shows it.</param>
public sealed record OverlayEditorGroupMemberDto(string Key, string Name, string Label, bool Shown);

/// <summary>The bars of a group tile, in units of the design.</summary>
/// <param name="Width">How wide one is wanted.</param>
/// <param name="DrawnWidth">How wide one is drawn: no wider than the tile.</param>
/// <param name="Height">How high its track is.</param>
/// <param name="Columns">How many stand beside each other.</param>
/// <param name="Rows">How many rows that makes.</param>
/// <param name="RowChoices">The numbers of rows the tile has the width for.</param>
public sealed record OverlayEditorGroupBarsDto(double Width, double DrawnWidth, double Height, int Columns, int Rows, IReadOnlyList<int> RowChoices);

/// <summary>A picture of a design, without the picture.</summary>
/// <param name="Width">Its width in pixels.</param>
/// <param name="Height">Its height in pixels.</param>
/// <param name="Bytes">The size of its file.</param>
public sealed record OverlayEditorPictureDto(int Width, int Height, int Bytes);

/// <summary>What a tile reads.</summary>
/// <param name="Key">The reading, spelled as in <see cref="OverlaySourceDto.Key"/>.</param>
/// <param name="Name">What it is called, also where this PC does not have it.</param>
public sealed record OverlayEditorReadingDto(string Key, string Name);

/// <summary>A colour a tile draws.</summary>
/// <param name="Field">The field it is stored in.</param>
/// <param name="Caption">What it colours.</param>
/// <param name="Value">The tile's own colour, <c>#RRGGBB</c> or <c>#RRGGBBAA</c>; <c>null</c> for the default.</param>
/// <param name="Effective">The colour it draws.</param>
public sealed record OverlayEditorColorDto(string Field, string Caption, string? Value, string Effective);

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
/// <param name="Path">The tile; for <c>addTile</c> the container that gets one, empty for the design itself.</param>
/// <param name="Paths">The tiles, all of one level.</param>
/// <param name="Frame">
/// Where the tile lies afterwards; of several tiles the box around them. A new one without it goes to the first free place,
/// one that changes its container keeps the place it has in the picture, as far as there is room.
/// </param>
/// <param name="Copy">Whether a copy is placed and the tile stays.</param>
/// <param name="X">How far to the right.</param>
/// <param name="Y">How far down.</param>
/// <param name="Index">The place in the drawing order, 0 for the first one drawn; or which line of a chart.</param>
/// <param name="Values">Fields by name. <c>null</c> takes a value away.</param>
/// <param name="Tile">The new tile, or what a tile is to read.</param>
/// <param name="Parent">The container the tiles go to, empty for the design itself; left out, they stay where they are.</param>
/// <param name="KeepContents">Whether only the frame of a container changes its size, and not what it holds.</param>
/// <param name="Members">What changes about the readings of a group.</param>
/// <param name="Profile">The design whose tiles are added: a profile, or a shipped one.</param>
/// <param name="Parts">Which of its tiles, by their place in it; left out, all.</param>
public sealed record OverlayEditOperation(
    string Op,
    string? Path = null,
    IReadOnlyList<string>? Paths = null,
    OverlayFrameDto? Frame = null,
    bool Copy = false,
    double X = 0,
    double Y = 0,
    int? Index = null,
    IReadOnlyDictionary<string, JsonElement>? Values = null,
    OverlayNewTileDto? Tile = null,
    string? Parent = null,
    bool KeepContents = false,
    IReadOnlyList<OverlayGroupMemberChangeDto>? Members = null,
    string? Profile = null,
    IReadOnlyList<int>? Parts = null);

/// <summary>Changes one reading of a group tile.</summary>
/// <param name="Index">Its place in <see cref="OverlayEditorGroupDto.Members"/>.</param>
/// <param name="Shown">Whether the tile shows it.</param>
/// <param name="Label">What the tile writes beside it.</param>
public sealed record OverlayGroupMemberChangeDto(int Index, bool? Shown = null, string? Label = null);

/// <summary>The tiles of a design, for somebody who takes some of them into another one.</summary>
/// <param name="Document">What belongs to that design as a whole.</param>
/// <param name="Tiles">Its tiles, the first one drawn first.</param>
public sealed record OverlayContentsDto(OverlayEditorDocumentDto Document, IReadOnlyList<OverlayEditorTileDto> Tiles);

/// <summary>A tile that is not there yet.</summary>
/// <param name="Kind">
/// What it is: <c>metric</c>, <c>text</c>, <c>chart</c>, <c>bar</c>, <c>gauge</c>, <c>container</c>, <c>icon</c>, <c>image</c>,
/// <c>runHistory</c>, <c>group</c>, or a ready-made one: <c>stutterCharts</c>, <c>cfxBanner</c>, <c>cfxLogo</c>,
/// <c>ryzen5Badge</c>, <c>ryzen7Badge</c>, <c>ryzen9Badge</c>.
/// </param>
/// <param name="Key">
/// What it reads (<see cref="OverlaySourceDto.Key"/>, for a group <see cref="OverlaySourceGroupDto.Key"/>); left out, the
/// first reading this PC has.
/// </param>
/// <param name="DataUri">The picture, a PNG or JPEG of at most 128 KB as a data URI; left out, a grey square.</param>
public sealed record OverlayNewTileDto(string Kind, string? Key = null, string? DataUri = null);

/// <summary>What an edit can do. The names are those of CapFrameX 1.x's MCP tools where they have the operation.</summary>
public static class OverlayEditOperations
{
    /// <summary>
    /// Places a tile, or a copy of it, at <c>frame</c>: what a drag and a resize end with. Several tiles, those of <c>paths</c>,
    /// are moved as one and keep their sizes.
    /// </summary>
    public const string PlaceTile = "placeTile";

    /// <summary>Moves the tiles of <c>paths</c> by <c>x</c> and <c>y</c>, as far as the design reaches.</summary>
    public const string Nudge = "nudge";

    /// <summary>Changes fields of a tile to <c>values</c>.</summary>
    public const string UpdateTile = "updateTile";

    /// <summary>Adds <c>tile</c> to the design or the container at <c>path</c>.</summary>
    public const string AddTile = "addTile";

    /// <summary>Gives a tile the reading of <c>tile</c> with its name, unit and range: what dropping one on it does.</summary>
    public const string BindTile = "bindTile";

    /// <summary>Copies a tile to the first free place.</summary>
    public const string DuplicateTile = "duplicateTile";

    /// <summary>Removes the tiles of <c>paths</c>.</summary>
    public const string RemoveTile = "removeTile";

    /// <summary>
    /// Puts a tile at <c>index</c> of the drawing order, or with <c>parent</c> the tiles of <c>paths</c> into another container
    /// or out of theirs.
    /// </summary>
    public const string MoveTile = "moveTile";

    /// <summary>Changes fields of the design to <c>values</c>.</summary>
    public const string SetDocument = "setDocument";

    /// <summary>Takes a tile's own colours away, so that it draws the defaults.</summary>
    public const string ResetColors = "resetColors";

    /// <summary>Gives a tile's colours and border to the others of its kind on its level.</summary>
    public const string CopyStyle = "copyStyle";

    /// <summary>Gives every tile of a flow design the place it has.</summary>
    public const string EnableCanvas = "enableCanvas";

    /// <summary>Makes a design as large as its tiles need it: never wider, and with two cells of the grid left below them.</summary>
    public const string FitCanvas = "fitCanvas";

    /// <summary>
    /// Adds a line to a chart: a series of the same unit it does not show yet, or with <c>kind</c> <c>stutter</c> in
    /// <c>values</c> the threshold of the one it shows.
    /// </summary>
    public const string AddChartLine = "addChartLine";

    /// <summary>Changes the line at <c>index</c> to <c>values</c>: <c>series</c>, <c>kind</c>, <c>factor</c>, <c>color</c>, <c>label</c>.</summary>
    public const string UpdateChartLine = "updateChartLine";

    /// <summary>Takes the line at <c>index</c> out of a chart. With one line left it is a chart of a single line again.</summary>
    public const string RemoveChartLine = "removeChartLine";

    /// <summary>Puts the tiles of <c>paths</c> into a new container around them. The picture stays as it was.</summary>
    public const string PlaceIntoContainer = "placeIntoContainer";

    /// <summary>Makes a container as small as what it holds, which keeps its place.</summary>
    public const string TrimContainer = "trimContainer";

    /// <summary>Adds the tiles of another design below those of this one, with the look they have there.</summary>
    public const string MergeProfile = "mergeProfile";

    /// <summary>Changes readings of a group to <c>members</c>.</summary>
    public const string UpdateGroupMembers = "updateGroupMembers";

    /// <summary>Shows every reading of a group.</summary>
    public const string ShowGroupMembers = "showGroupMembers";

    /// <summary>Adds the readings to a group this PC has of its sort and the group not.</summary>
    public const string RefreshGroupMembers = "refreshGroupMembers";

    /// <summary>Writes 1, 2, 3 beside the readings a group shows.</summary>
    public const string NumberGroupMembers = "numberGroupMembers";

    /// <summary>Writes beside the readings of a group what a new one has there.</summary>
    public const string ResetGroupMemberLabels = "resetGroupMemberLabels";

    /// <summary>Makes a group as high as what it shows.</summary>
    public const string FitGroupToContent = "fitGroupToContent";
}

/// <summary>Takes back, or brings back, the last edit.</summary>
/// <param name="Revision">The revision the request was made on.</param>
public sealed record OverlayEditorStepRequest(int Revision);

/// <summary>Saves a design that is being edited to its profile.</summary>
/// <param name="Revision">The revision to save.</param>
/// <param name="Overwrite">Saves also when the profile was changed elsewhere meanwhile.</param>
public sealed record SaveOverlayEditorRequest(int Revision, bool Overwrite = false);

/// <summary>Asks where a tile lands that is being moved or resized. Nothing changes.</summary>
/// <param name="Path">The tile; for <c>add</c> the container that gets one, empty for the design itself.</param>
/// <param name="Gesture">One of <see cref="OverlayGestures"/>.</param>
/// <param name="Frame">Where the pointer has it, in units of its level.</param>
/// <param name="Tolerance">From how far away another tile catches it, in units of the design.</param>
/// <param name="Free">Whether other tiles do not catch it. The grid still does.</param>
/// <param name="Copy">Whether the tile itself stays, and may catch its copy.</param>
/// <param name="Tile">The new tile, whose size the answer has.</param>
/// <param name="Paths">Several tiles that are moved as one, instead of <paramref name="Path"/>. The frame is the box around them.</param>
/// <param name="Parent">The container the tile is over and would go into. The frame is then in units of that one.</param>
/// <param name="KeepContents">Whether a container that is resized does not scale what it holds, and ends at its contents.</param>
public sealed record OverlaySnapRequest(
    string Path,
    string Gesture,
    OverlayFrameDto Frame,
    double Tolerance = 6,
    bool Free = false,
    bool Copy = false,
    OverlayNewTileDto? Tile = null,
    IReadOnlyList<string>? Paths = null,
    string? Parent = null,
    bool KeepContents = false);

/// <summary>What the pointer does to a tile.</summary>
public static class OverlayGestures
{
    /// <summary>It moves it.</summary>
    public const string Move = "move";

    /// <summary>It brings a new one, whose top left corner it holds.</summary>
    public const string Add = "add";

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
