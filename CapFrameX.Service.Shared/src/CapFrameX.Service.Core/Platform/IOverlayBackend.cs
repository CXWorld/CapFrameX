using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// Platform port for the in-game overlay. Both platforms render the same scene description through
/// CapFrameX.OSD; what differs is the delivery path - hook-free window, DXGI hook and Vulkan layer
/// on Windows, the Vulkan layer on Linux.
/// </summary>
/// <remarks>
/// Every call says what is wanted from now on, not what to do once: a backend whose way into the
/// game breaks - a daemon that restarts, a game that starts later - brings the latest of each there
/// when it can, without being asked again. So the calls return as soon as the wish is noted, and
/// what became of it is in <see cref="State"/>.
/// </remarks>
public interface IOverlayBackend : IAsyncDisposable
{
    /// <summary>Whether an overlay can be shown at all, with a reason when it cannot.</summary>
    PlatformAvailability Availability { get; }

    /// <summary>What became of the overlay in the target process.</summary>
    OverlayBackendState State { get; }

    /// <summary>Raised when <see cref="State"/> changed, on any thread; keep it short.</summary>
    event Action? StateChanged;

    /// <summary>The ways of an overlay to the screen this backend has, the usual one first. Not how this game gets it.</summary>
    IReadOnlyList<OverlayWay> Ways => [OverlayWay.InGame];

    /// <summary>The displays a window above the game can be put on, as they are now; none where there is no such window.</summary>
    IReadOnlyList<OverlayDisplay> Displays => [];

    /// <summary>
    /// The keys of a design only something in the game can read (<see cref="OverlayGameKeys"/>), of those this backend knows how to.
    /// </summary>
    IReadOnlyCollection<string> GameReadings => [];

    /// <summary>
    /// Applies an overlay scene description; replaces whatever was applied before. <c>null</c> ends
    /// the overlay and lets go of what it needs.
    /// </summary>
    /// <param name="templateJson">Scene description in the CapFrameX.OSD template format.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <exception cref="OverlaySceneException">The scene is not one the backend can deliver.</exception>
    ValueTask ApplyAsync(string? templateJson, CancellationToken cancellationToken = default);

    /// <summary>Says which process shows the overlay.</summary>
    /// <param name="processId">The process, or <c>null</c> for none.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    ValueTask SetTargetAsync(int? processId, CancellationToken cancellationToken = default);

    /// <summary>Shows or hides the overlay without discarding the applied scene.</summary>
    /// <param name="visible">Whether the overlay should be visible.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    ValueTask SetVisibleAsync(bool visible, CancellationToken cancellationToken = default);

    /// <summary>Sets size and place of the overlay, and its way to the screen. All of it holds for a running game at once.</summary>
    /// <param name="options">The options. A way the backend does not have is its usual one.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    ValueTask SetOptionsAsync(OverlayOptions options, CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes the values of the scene's keys. Called once per overlay refresh, also when nothing
    /// changed: an overlay whose values stop coming is taken away after a while.
    /// </summary>
    /// <param name="valuesJson">
    /// A JSON object: key to number or string. A key that is missing has no reading now.
    /// </param>
    /// <param name="cancellationToken">Cancels the call.</param>
    ValueTask PublishValuesAsync(string valuesJson, CancellationToken cancellationToken = default);

    /// <summary>
    /// Hears of a frame, for as long as a scene is applied and somebody has the frames of the target read; nobody does for this.
    /// Of the target, but one more of a process that was the target before may come. On the thread that reads the frames, so it
    /// returns at once. For a renderer that sees the game's pictures but not when they reach the display; one that needs none of it
    /// leaves this out.
    /// </summary>
    /// <param name="frame">The frame.</param>
    void OnFrame(FrameSample frame)
    {
    }

    /// <summary>
    /// Reads one of <see cref="GameReadings"/> in the target. Asked once per overlay refresh by whoever shows it: what is measured
    /// over a time needs that.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns>The reading, as it is shown; <c>null</c> where it is not known for certain now.</returns>
    string? ReadGame(string key) => null;
}

/// <summary>The ways of an overlay to the screen.</summary>
public enum OverlayWay
{
    /// <summary>
    /// Drawn in the game. Where nothing of CapFrameX can ever be in one, a backend with a window puts that above it instead.
    /// </summary>
    InGame = 0,

    /// <summary>A window above the game, whatever the game is.</summary>
    HookFree,

    /// <summary>
    /// Another program that is in the game shows the readings of the design as rows of text: RTSS. Where it is missing nothing takes its place, since
    /// whoever chose it may not want CapFrameX in his games.
    /// </summary>
    Rtss,
}

/// <summary>A display of this PC.</summary>
/// <param name="Id">What it is chosen by.</param>
/// <param name="Name">What it is called.</param>
/// <param name="Width">Its width in pixels.</param>
/// <param name="Height">Its height.</param>
/// <param name="Primary">Whether it is the main one.</param>
public sealed record OverlayDisplay(string Id, string Name, int Width, int Height, bool Primary);

/// <summary>The keys of a design that only something in the game can read.</summary>
public static class OverlayGameKeys
{
    /// <summary>The upscaler the game runs, with its version.</summary>
    public const string UpscalerVersion = "upscalerVersion";

    /// <summary>The technique that generates frames.</summary>
    public const string FrameGenerationTechnology = "frameGenerationTechnology";

    /// <summary>Whether it is on.</summary>
    public const string FrameGenerationStatus = "frameGenerationStatus";

    /// <summary>Its version.</summary>
    public const string FrameGenerationVersion = "frameGenerationVersion";

    /// <summary>How many frames reach the display for a rendered one.</summary>
    public const string FrameGenerationFactor = "frameGenerationFactor";

    /// <summary>All of them.</summary>
    public static IReadOnlyList<string> All { get; } =
        [UpscalerVersion, FrameGenerationTechnology, FrameGenerationStatus, FrameGenerationVersion, FrameGenerationFactor];
}

/// <summary>Size and place of the overlay, and its way to the screen.</summary>
/// <param name="ZoomPercent">Size in percent, 50 to 250.</param>
/// <param name="Anchor">The corner the overlay sits at.</param>
/// <param name="MarginX">Pixels from that corner, horizontally.</param>
/// <param name="MarginY">Pixels from that corner, vertically.</param>
/// <param name="ScaleWithResolution">Whether size and margins follow the height of the picture, 1080 lines being 100 %.</param>
/// <param name="Way">Its way to the screen.</param>
/// <param name="Display">The display for a window above the game (<see cref="OverlayDisplay.Id"/>); <c>null</c> for the one the game is on.</param>
public sealed record OverlayOptions(
    int ZoomPercent = 100,
    OverlayAnchor Anchor = OverlayAnchor.TopLeft,
    int MarginX = 30,
    int MarginY = 30,
    bool ScaleWithResolution = false,
    OverlayWay Way = OverlayWay.InGame,
    string? Display = null);

/// <summary>Where an overlay sits.</summary>
public enum OverlayAnchor
{
    /// <summary>Top left corner.</summary>
    TopLeft = 0,

    /// <summary>Top right corner.</summary>
    TopRight,

    /// <summary>Bottom left corner.</summary>
    BottomLeft,

    /// <summary>Bottom right corner.</summary>
    BottomRight,

    /// <summary>In the middle of the top edge.</summary>
    TopCenter,
}

/// <summary>What became of the overlay in the target process.</summary>
public enum OverlayDelivery
{
    /// <summary>No scene is applied.</summary>
    Off,

    /// <summary>There is no target, or the way into it does not exist yet.</summary>
    Waiting,

    /// <summary>The target runs, but nothing of CapFrameX that could draw is in it.</summary>
    Unreachable,

    /// <summary>The overlay is drawn.</summary>
    Drawing,

    /// <summary>The overlay is hidden.</summary>
    Hidden,

    /// <summary>The renderer does not accept the scene; a scene applied before may still be shown.</summary>
    Rejected,

    /// <summary>The renderer cannot draw into the target.</summary>
    Failed,
}

/// <summary>What became of the overlay in the target process.</summary>
/// <param name="Delivery">How far it got.</param>
/// <param name="Path">The delivery path, for example <c>vulkanLayer</c>; <c>null</c> while there is none.</param>
/// <param name="Detail">Why, in words, when there is something to say.</param>
/// <param name="Width">Width of the picture the overlay is drawn into; 0 while unknown.</param>
/// <param name="Height">Its height.</param>
/// <param name="Warning">What the overlay costs the game by the way it takes, where that is out of the ordinary.</param>
public sealed record OverlayBackendState(
    OverlayDelivery Delivery,
    string? Path = null,
    string? Detail = null,
    int Width = 0,
    int Height = 0,
    string? Warning = null)
{
    /// <summary>Nothing is applied.</summary>
    public static OverlayBackendState Off { get; } = new(OverlayDelivery.Off);
}

/// <summary>A scene cannot be delivered: it is not one, or it is larger than the backend allows.</summary>
public sealed class OverlaySceneException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">What is wrong with the scene, phrased for a user.</param>
    public OverlaySceneException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">What is wrong with the scene, phrased for a user.</param>
    /// <param name="inner">What found it.</param>
    public OverlaySceneException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
