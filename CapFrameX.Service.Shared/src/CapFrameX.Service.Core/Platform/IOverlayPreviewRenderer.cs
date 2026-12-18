namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// Platform port for a picture of an overlay design: the overlay's own renderer, without a game, a
/// window or a GPU. Needs no <see cref="IOverlayBackend"/>: a machine that cannot show an overlay can
/// still draw one.
/// </summary>
public interface IOverlayPreviewRenderer
{
    /// <summary>Whether pictures can be drawn, with a reason when they cannot.</summary>
    PlatformAvailability Availability { get; }

    /// <summary>Draws a picture.</summary>
    /// <param name="scene">What to draw, and how.</param>
    /// <param name="cancellationToken">Cancels it before it begins.</param>
    /// <exception cref="OverlaySceneException">The renderer does not accept the design.</exception>
    /// <exception cref="InvalidOperationException">There is no renderer (<see cref="Availability"/>).</exception>
    Task<OverlayPreviewPicture> RenderAsync(OverlayPreviewScene scene, CancellationToken cancellationToken = default);

    /// <summary>Says where everything of a picture lies, without drawing it.</summary>
    /// <param name="scene">What would be drawn; its values and frames do not matter.</param>
    /// <param name="cancellationToken">Cancels it before it begins.</param>
    /// <exception cref="OverlaySceneException">The renderer does not accept the design.</exception>
    /// <exception cref="InvalidOperationException">There is no renderer (<see cref="Availability"/>).</exception>
    Task<OverlayPreviewLayout> MeasureAsync(OverlayPreviewScene scene, CancellationToken cancellationToken = default);
}

/// <summary>A design to draw, with what it shows.</summary>
/// <param name="TemplateJson">The design in the CapFrameX.OSD template format.</param>
/// <param name="ValuesJson">The values of its keys, as <see cref="IOverlayBackend.PublishValuesAsync"/> takes them.</param>
/// <param name="Frames">The frames its charts show, oldest first; the charts end at the last one.</param>
public sealed record OverlayPreviewScene(string TemplateJson, string ValuesJson, IReadOnlyList<OverlayPreviewFrame> Frames)
{
    /// <summary>The smallest zoom.</summary>
    public const double MinimumZoom = 0.5;

    /// <summary>The largest zoom.</summary>
    public const double MaximumZoom = 3;

    /// <summary>The smallest side of a picture.</summary>
    public const int MinimumSide = 16;

    /// <summary>The largest side of a picture.</summary>
    public const int MaximumSide = 4096;

    /// <summary>The most pixels of a picture.</summary>
    public const int MaximumPixels = 4 * 1024 * 1024;

    /// <summary>The most pixels that stay free on every side.</summary>
    public const int MaximumMargin = 1024;

    /// <summary>The size the overlay is built at, 1 being the design's own.</summary>
    public double Zoom { get; init; } = 1;

    /// <summary>The picture's width; <c>null</c> for what the design needs.</summary>
    public int? Width { get; init; }

    /// <summary>The picture's height; <c>null</c> for what the design needs.</summary>
    public int? Height { get; init; }

    /// <summary>Pixels that stay free on every side.</summary>
    public int Margin { get; init; }

    /// <summary>Whether the design lies on a checkerboard rather than on nothing.</summary>
    public bool Checkerboard { get; init; }
}

/// <summary>A frame of a preview's charts.</summary>
/// <param name="TimeMs">When it started, in milliseconds on any clock.</param>
/// <param name="FrameTimeMs">Its frame time.</param>
/// <param name="DisplayTimeMs">How long it was on the screen; 0 when that is not known.</param>
public readonly record struct OverlayPreviewFrame(double TimeMs, double FrameTimeMs, double DisplayTimeMs);

/// <summary>A picture of a design.</summary>
/// <param name="Png">The picture; what the design does not cover is transparent.</param>
/// <param name="Layout">Where everything lies on it.</param>
public sealed record OverlayPreviewPicture(byte[] Png, OverlayPreviewLayout Layout);

/// <summary>Where a design lies on its picture.</summary>
/// <param name="Width">The picture's width in pixels.</param>
/// <param name="Height">Its height.</param>
/// <param name="Scale">How much smaller than at its zoom the design is drawn to fit; 1 where it fits, never more.</param>
/// <param name="Panel">The design's panel.</param>
/// <param name="Tiles">The widgets directly in the panel, in the order of the design.</param>
/// <param name="Problem">Something of the design that is not shown, in words; <c>null</c> when all is.</param>
public sealed record OverlayPreviewLayout(
    int Width,
    int Height,
    double Scale,
    OverlayPreviewBounds Panel,
    IReadOnlyList<OverlayPreviewBounds> Tiles,
    string? Problem);

/// <summary>A rectangle in pixels of the picture.</summary>
/// <param name="X">Its left edge.</param>
/// <param name="Y">Its top edge.</param>
/// <param name="Width">Its width.</param>
/// <param name="Height">Its height.</param>
public readonly record struct OverlayPreviewBounds(double X, double Y, double Width, double Height);
