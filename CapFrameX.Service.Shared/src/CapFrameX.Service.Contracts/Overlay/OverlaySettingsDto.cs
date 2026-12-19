namespace CapFrameX.Service.Contracts.Overlay;

/// <summary>
/// Size and place of the overlay, whichever design it shows: the placement options of CapFrameX 1.x.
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
public sealed record OverlaySettingsDto(
    int ZoomPercent,
    bool ScaleWithResolution,
    string Anchor,
    int MarginX,
    int MarginY);

/// <summary>Changes to size and place of the overlay; a field left out is left alone.</summary>
/// <param name="ZoomPercent">The overlay's size in percent.</param>
/// <param name="ScaleWithResolution">Whether size and margins follow the height of the game's picture.</param>
/// <param name="Anchor">Where it sits.</param>
/// <param name="MarginX">Pixels from that corner, horizontally.</param>
/// <param name="MarginY">Pixels from that corner, vertically.</param>
public sealed record OverlaySettingsPatch(
    int? ZoomPercent = null,
    bool? ScaleWithResolution = null,
    string? Anchor = null,
    int? MarginX = null,
    int? MarginY = null);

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

    /// <summary>The smallest size in percent.</summary>
    public const int MinimumZoomPercent = 50;

    /// <summary>The largest size in percent, as in 1.x.</summary>
    public const int MaximumZoomPercent = 200;

    /// <summary>The largest margin in pixels, as in 1.x.</summary>
    public const int MaximumMargin = 2000;
}
