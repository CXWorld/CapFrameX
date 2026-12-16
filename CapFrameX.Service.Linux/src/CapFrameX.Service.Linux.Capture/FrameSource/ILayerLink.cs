using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Linux.Capture.FrameSource;

/// <summary>
/// The transport between the service and the Vulkan layers inside the games: everything
/// <see cref="LayerFrameSource"/> does not want to know about sockets, protocols and daemons.
/// </summary>
/// <remarks>
/// <para>
/// Phase L1 implements it as a client of the old daemon (<c>DaemonLayerLink</c>); phase L3 replaces
/// that class with the service's own socket server and frame ring, and nothing else changes.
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
    /// A process exited. A link may not learn of every exit, so the frame source also asks the
    /// operating system.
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
/// <param name="ProcessId">Operating system process id, as the layer side reports it.</param>
/// <param name="Name">Process name, as the layer side reports it.</param>
public sealed record LayerProcess(int ProcessId, string Name)
{
    /// <summary>Full path of the executable, when the layer side knows it.</summary>
    public string? ExecutablePath { get; init; }

    /// <summary>
    /// The optional frame metrics the layer in this process says it delivers. A claim: the frame
    /// source counts a metric only once a frame carried it.
    /// </summary>
    public FrameMetrics Metrics { get; init; }
}
