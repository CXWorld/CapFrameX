using System.Text.Json;

namespace CapFrameX.Service.Contracts.Overlay;

/// <summary>A picture of a design, with sample readings or those of this PC.</summary>
/// <param name="ProfileId">The design: the id of a profile or of a shipped one. This, <paramref name="EditorId"/> or <paramref name="Design"/>.</param>
/// <param name="EditorId">The design of an editing session, as it stands; instead of the two.</param>
/// <param name="TemplateId">A template for a new design; instead of the others.</param>
/// <param name="Design">The design itself, saved or not, in the format of <see cref="OverlayProfileDto.Design"/>.</param>
/// <param name="ZoomPercent">The size the overlay is built at, 50 to 300; 100 is the design's own.</param>
/// <param name="Width">
/// The picture's width, 16 to 4096. Left out, what the design needs. A design that does not fit is drawn
/// smaller, so a width alone makes a thumbnail; it is never drawn larger.
/// </param>
/// <param name="Height">The picture's height, likewise.</param>
/// <param name="Margin">Pixels that stay free on every side.</param>
/// <param name="Background">One of <see cref="OverlayPreviewBackgrounds"/>.</param>
/// <param name="Stress">Readings of a PC that overheats and stutters, with frame generation on, in place of ordinary ones.</param>
/// <param name="Time">The moment of the sample readings in seconds. A caller that passes growing ones gets a moving preview.</param>
/// <param name="Live">
/// What this PC reads now in place of the sample: its sensors, and the frames of the capture target. <paramref name="Stress"/>
/// and <paramref name="Time"/> mean nothing then. The answer names the game in the header <see cref="OverlayPreviewHeaders.Game"/>.
/// </param>
/// <param name="Rows">The design as the rows of text RTSS gets of it, and not as it is drawn elsewhere.</param>
/// <param name="Values">Readings the caller knows better, by the design's key: a number, a text, or null for none.</param>
public sealed record OverlayPreviewRequest(
    string? ProfileId = null,
    string? EditorId = null,
    string? TemplateId = null,
    JsonElement? Design = null,
    int ZoomPercent = 100,
    int? Width = null,
    int? Height = null,
    int Margin = 0,
    string Background = OverlayPreviewBackgrounds.Transparent,
    bool Stress = false,
    double Time = 0,
    bool Live = false,
    bool Rows = false,
    IReadOnlyDictionary<string, JsonElement>? Values = null);

/// <summary>What the answer with a picture says beside it.</summary>
public static class OverlayPreviewHeaders
{
    /// <summary>
    /// The game whose frames a live preview shows, percent-encoded; empty while none presents. Not there for a preview with
    /// sample readings.
    /// </summary>
    public const string Game = "CapFrameX-Preview-Game";
}

/// <summary>What lies behind a preview.</summary>
public static class OverlayPreviewBackgrounds
{
    /// <summary>Nothing: the picture is the overlay as it is laid over the game.</summary>
    public const string Transparent = "transparent";

    /// <summary>The checkerboard of CapFrameX 1.x's designer.</summary>
    public const string Checkerboard = "checkerboard";
}

/// <summary>Where a design lies on its preview, in pixels of the picture.</summary>
/// <param name="Width">The picture's width.</param>
/// <param name="Height">Its height.</param>
/// <param name="Scale">How much smaller than at its zoom the design is drawn to fit; 1 where it fits.</param>
/// <param name="Panel">The design.</param>
/// <param name="Tiles">The entries of the design's <c>root.children</c>, in their order.</param>
/// <param name="Problem">Something of the design that is not shown, in words; <c>null</c> when all is.</param>
/// <param name="FullWidth">Whether the design spans the game's picture between the left and the right margin.</param>
/// <param name="Edge">
/// The edge such a design sits at whatever corner the user chose, <c>top</c> or <c>bottom</c>; <c>null</c>
/// where it follows the corner.
/// </param>
public sealed record OverlayPreviewLayoutDto(
    int Width,
    int Height,
    double Scale,
    OverlayPreviewBoundsDto Panel,
    IReadOnlyList<OverlayPreviewBoundsDto> Tiles,
    string? Problem,
    bool FullWidth = false,
    string? Edge = null);

/// <summary>A rectangle.</summary>
/// <param name="X">Its left edge.</param>
/// <param name="Y">Its top edge.</param>
/// <param name="Width">Its width.</param>
/// <param name="Height">Its height.</param>
public sealed record OverlayPreviewBoundsDto(double X, double Y, double Width, double Height);
