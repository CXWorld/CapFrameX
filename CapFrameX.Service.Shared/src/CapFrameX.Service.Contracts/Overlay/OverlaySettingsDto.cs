namespace CapFrameX.Service.Contracts.Overlay;

/// <summary>
/// Size and place of the overlay, whichever design it shows, and its way to the screen: the placement options of CapFrameX 1.x and
/// its choice of a renderer.
/// </summary>
/// <remarks>
/// Settings and not members of a design, as in 1.x: a design names a corner and margins as well, but 1.x
/// reads them from nowhere, and its import refuses a design that names others than its editor writes. The
/// defaults are 1.x's.
/// </remarks>
/// <param name="ZoomPercent">The overlay's size in percent.</param>
/// <param name="ScaleWithResolution">Whether size and margins follow the height of the game's picture, 1080 lines being 100 %.</param>
/// <param name="Anchor">Where it sits: one of <see cref="OverlaySettingValues.Anchors"/>.</param>
/// <param name="MarginX">Pixels from that corner, horizontally.</param>
/// <param name="MarginY">Pixels from that corner, vertically.</param>
/// <param name="Delivery">Its way to the screen: one of <see cref="OverlaySettingValues.Deliveries"/>. Which ones a service has is in <see cref="OverlayWaysResponse"/>.</param>
/// <param name="Display">The display for a window above the game; <c>null</c> for the one the game is on.</param>
public sealed record OverlaySettingsDto(
    int ZoomPercent,
    bool ScaleWithResolution,
    string Anchor,
    int MarginX,
    int MarginY,
    string Delivery = OverlaySettingValues.InGame,
    string? Display = null);

/// <summary>Changes to size and place of the overlay; a field left out is left alone.</summary>
/// <param name="ZoomPercent">The overlay's size in percent.</param>
/// <param name="ScaleWithResolution">Whether size and margins follow the height of the game's picture.</param>
/// <param name="Anchor">Where it sits.</param>
/// <param name="MarginX">Pixels from that corner, horizontally.</param>
/// <param name="MarginY">Pixels from that corner, vertically.</param>
/// <param name="Delivery">Its way to the screen.</param>
/// <param name="Display">The display for a window above the game; an empty text for the one the game is on.</param>
public sealed record OverlaySettingsPatch(
    int? ZoomPercent = null,
    bool? ScaleWithResolution = null,
    string? Anchor = null,
    int? MarginX = null,
    int? MarginY = null,
    string? Delivery = null,
    string? Display = null);

/// <summary>The values the placement options accept.</summary>
public static class OverlaySettingValues
{
    /// <summary>The top left corner.</summary>
    public const string TopLeft = "topLeft";

    /// <summary>The top right corner.</summary>
    public const string TopRight = "topRight";

    /// <summary>The bottom left corner.</summary>
    public const string BottomLeft = "bottomLeft";

    /// <summary>The bottom right corner.</summary>
    public const string BottomRight = "bottomRight";

    /// <summary>The middle of the top edge.</summary>
    public const string TopCenter = "topCenter";

    /// <summary>All places, in 1.x's order.</summary>
    public static IReadOnlyList<string> Anchors { get; } = [TopLeft, TopRight, BottomLeft, BottomRight, TopCenter];

    /// <summary>
    /// Drawn in the game. Where nothing of CapFrameX can ever be in one, a service that has the window puts that above it instead.
    /// </summary>
    public const string InGame = "inGame";

    /// <summary>A window above the game, whatever the game is.</summary>
    public const string HookFree = "hookFree";

    /// <summary>RTSS shows the readings of the design as rows of text (Windows).</summary>
    public const string Rtss = "rtss";

    /// <summary>No overlay at all; the active design stays chosen.</summary>
    public const string SwitchedOff = "off";

    /// <summary>All of them.</summary>
    public static IReadOnlyList<string> Deliveries { get; } = [InGame, HookFree, Rtss, SwitchedOff];

    /// <summary>The longest name of a display.</summary>
    public const int MaximumDisplayLength = 200;

    /// <summary>The smallest size in percent.</summary>
    public const int MinimumZoomPercent = 50;

    /// <summary>The largest size in percent, as in 1.x.</summary>
    public const int MaximumZoomPercent = 200;

    /// <summary>The largest margin in pixels, as in 1.x.</summary>
    public const int MaximumMargin = 2000;
}

/// <summary>What of <see cref="OverlaySettingsDto.Delivery"/> and <see cref="OverlaySettingsDto.Display"/> there is on this PC.</summary>
/// <param name="Deliveries">The ways to choose from, <see cref="OverlaySettingValues.SwitchedOff"/> with them; empty without an overlay.</param>
/// <param name="Displays">The displays a window can be put on, as they are now; empty where there is no such window.</param>
public sealed record OverlayWaysResponse(IReadOnlyList<string> Deliveries, IReadOnlyList<OverlayDisplayDto> Displays);

/// <summary>A display of this PC.</summary>
/// <param name="Id">What it is chosen by.</param>
/// <param name="Name">What it is called.</param>
/// <param name="Width">Its width in pixels.</param>
/// <param name="Height">Its height.</param>
/// <param name="Primary">Whether it is the main one.</param>
public sealed record OverlayDisplayDto(string Id, string Name, int Width, int Height, bool Primary);
