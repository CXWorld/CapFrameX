using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// Platform port for present data: PresentMon on Windows, the CapFrameX.OSD Vulkan layer on Linux.
/// Implementations do the platform work and nothing else; the capture lifecycle, the ignore list,
/// the target selection, buffering and record writing live in the shared application layer.
/// </summary>
/// <remarks>
/// Frame times are on the machine's monotonic clock (<see cref="FrameSample.TimeInSeconds"/>), so the
/// shared capture can relate a frame to the moment a capture was asked for.
/// </remarks>
public interface IFrameSource : IAsyncDisposable
{
    /// <summary>Identity and the optional metrics this source can deliver.</summary>
    FrameSourceInfo Info { get; }

    /// <summary>
    /// Whether the source can be used on this machine, with a reason when it cannot. Cheap, and not
    /// necessarily the same for the whole run: what the Linux layers are reached through can start
    /// and stop while the service runs. Whoever needs the source asks again rather than once.
    /// </summary>
    PlatformAvailability Availability { get; }

    /// <summary>
    /// Keeps the source running so that it sees which processes present. The source does its
    /// expensive work - PresentMon and its ETW session, asking the layer for frames - only while at
    /// least one watch or subscription is alive; disposing the last one lets it stand down.
    /// </summary>
    /// <param name="cancellationToken">Cancels the start.</param>
    ValueTask<IAsyncDisposable> WatchAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Processes currently presenting, each with what it presented lately. Every process the source
    /// sees: the ignore list is applied by the shared capture, which owns it. Empty while nothing
    /// watches the source.
    /// </summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    ValueTask<IReadOnlyList<PresentingProcess>> GetPresentingProcessesAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts delivering frames of one process. Like a watch, a subscription keeps the source running.
    /// </summary>
    /// <param name="processId">Process to observe.</param>
    /// <param name="cancellationToken">Cancels the subscription attempt.</param>
    ValueTask<IFrameSubscription> SubscribeAsync(int processId, CancellationToken cancellationToken = default);
}
