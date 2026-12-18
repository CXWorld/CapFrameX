using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Linux.Capture.FrameSource;

/// <summary>
/// The transport between the service and the Vulkan layers inside the games: everything
/// <see cref="LayerFrameSource"/> does not want to know about sockets, protocols and daemons.
/// </summary>
/// <remarks>
/// <para>
/// <c>DaemonLayerLink</c> implements it as a client of <c>capframex-daemon</c>, which the layers
/// send their frames to. Another transport is another implementation, and nothing else changes.
/// </para>
/// <para>
/// Rules every implementation keeps, because the frame source calls it under its own lock:
/// </para>
/// <list type="bullet">
/// <item>No member blocks: <see cref="Start"/> returns before anything is connected, and a connect
/// that hangs is the link's to give up on.</item>
/// <item>No member calls the listener on the calling thread.</item>
/// <item>A link that loses its other side reports it once through
/// <see cref="ILayerLinkListener.OnLinkLost"/> and is stopped from then on, as if
/// <see cref="Stop"/> had been called: it forgot every request and may be started again.</item>
/// </list>
/// </remarks>
public interface ILayerLink
{
    /// <summary>
    /// Whether the layer side can be reached at all, with a reason a user understands when it
    /// cannot. Cheap: it is asked with every capability listing and must not connect to anything.
    /// </summary>
    PlatformAvailability Availability { get; }

    /// <summary>
    /// Version of the layer side as the transport learned it; empty where the protocol carries none.
    /// </summary>
    string Version { get; }

    /// <summary>
    /// The optional metrics every frame of this link carries, whichever process it comes from:
    /// what the frame source may promise before a game runs. What only some layers, devices or
    /// swap chains deliver is not part of it; the frame source counts that once a frame carried it.
    /// </summary>
    FrameMetrics Metrics { get; }

    /// <summary>Starts the link. Does nothing while it is started.</summary>
    /// <param name="listener">
    /// Receives what the layer side reports, on the link's threads. The frames of one process arrive
    /// in order; different processes may report from different threads at once. A listener may still
    /// be called shortly after <see cref="Stop"/>.
    /// </param>
    void Start(ILayerLinkListener listener);

    /// <summary>Stops the link and forgets every request. Does not report a lost link.</summary>
    void Stop();

    /// <summary>
    /// Asks for the frames of a process until <see cref="ReleaseFrames"/>, <see cref="Stop"/> or a
    /// lost link. Valid for any process, also one the link did not announce; ignored while the link
    /// is stopped.
    /// </summary>
    /// <param name="processId">The process.</param>
    void RequestFrames(int processId);

    /// <summary>Stops asking for the frames of a process, and forgets what the link knew of it.</summary>
    /// <param name="processId">The process.</param>
    void ReleaseFrames(int processId);
}

/// <summary>What a layer link reports to the frame source.</summary>
public interface ILayerLinkListener
{
    /// <summary>
    /// A process loaded the layer, or what the link knows of it changed. Reported again for a process
    /// already known; the latest report counts.
    /// </summary>
    /// <param name="process">The process as the link knows it now.</param>
    void OnProcessAppeared(LayerProcess process);

    /// <summary>
    /// A process exited, or its layer left it. Not every link learns of every exit, so the frame
    /// source also asks the operating system.
    /// </summary>
    /// <param name="processId">The process.</param>
    void OnProcessExited(int processId);

    /// <summary>Frames of requested processes, in the order their process presented them.</summary>
    /// <param name="frames">The frames; the span is only valid during the call.</param>
    void OnFrames(ReadOnlySpan<FrameSample> frames);

    /// <summary>The link lost its other side and stopped.</summary>
    /// <param name="reason">Why, phrased for a user.</param>
    void OnLinkLost(string reason);
}

/// <summary>A process with the CapFrameX Vulkan layer loaded, as a layer link announces it.</summary>
/// <remarks>
/// Everything beyond the process id is what the layer side knows at the moment of the announcement
/// and may be empty: a process is announced when its layer connects, before it created a device or
/// a swap chain, and again when it did.
/// </remarks>
/// <param name="ProcessId">Operating system process id, as the layer side reports it.</param>
/// <param name="Name">
/// File name of the program, as the layer side reports it. Under Wine that is the Windows program
/// (<c>Game.exe</c>), not Wine's loader.
/// </param>
public sealed record LayerProcess(int ProcessId, string Name)
{
    /// <summary>
    /// Full path of the program, when the layer side knows it. Under Wine the Windows program as a
    /// path of this system, or <c>null</c> where that could not be found: the executable is then
    /// Wine's loader, which says nothing about the game.
    /// </summary>
    public string? ExecutablePath { get; init; }

    /// <summary>
    /// The optional frame metrics the layer in this process says it delivers. A claim: the frame
    /// source counts a metric only once a frame carried it.
    /// </summary>
    public FrameMetrics Metrics { get; init; }

    /// <summary>Whether the process runs a Windows program under Wine or Proton.</summary>
    public bool IsWine { get; init; }

    /// <summary>
    /// The engine the application named when it created its Vulkan instance: <c>DXVK</c> and
    /// <c>vkd3d</c> for the Direct3D translations, an engine's own name, or empty.
    /// </summary>
    public string Engine { get; init; } = string.Empty;

    /// <summary>
    /// The name the application gave its Vulkan instance, or empty. DXVK and vkd3d put the game's
    /// executable there.
    /// </summary>
    public string ApplicationName { get; init; } = string.Empty;

    /// <summary>What started the process, outermost first (<c>Steam &gt; Proton</c>), or empty.</summary>
    public string Launcher { get; init; } = string.Empty;

    /// <summary>The GPU its newest swap chain belongs to; empty before it created one.</summary>
    public string GpuName { get; init; } = string.Empty;

    /// <summary>The version of that GPU's driver (<see cref="Protocol.VulkanDrivers"/>); <c>null</c> before it created one.</summary>
    public string? GpuDriver { get; init; }

    /// <summary>Width of its newest swap chain in pixels; zero without one.</summary>
    public int Width { get; init; }

    /// <summary>Height of its newest swap chain in pixels; zero without one.</summary>
    public int Height { get; init; }

    /// <summary>
    /// The present mode the application asked for with its newest swap chain, as its frames name
    /// it (<c>FIFO</c>, <c>MAILBOX</c>, ...); <c>null</c> without a swap chain.
    /// </summary>
    public string? PresentMode { get; init; }
}
