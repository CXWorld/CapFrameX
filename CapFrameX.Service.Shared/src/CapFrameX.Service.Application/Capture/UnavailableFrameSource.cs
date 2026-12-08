using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// The frame source of a host that has none: it reports itself unavailable with the host's reason,
/// lists nothing and delivers nothing. The capture endpoints then answer with that reason instead of
/// failing, and the frontend shows it (architecture plan 4, UI plan 6.3).
/// </summary>
/// <param name="reason">Why there is no frame source, phrased for a user.</param>
public sealed class UnavailableFrameSource(string reason) : IFrameSource
{
    /// <inheritdoc />
    public FrameSourceInfo Info { get; } = new("none", string.Empty, FrameMetrics.None);

    /// <inheritdoc />
    public PlatformAvailability Availability { get; } = PlatformAvailability.Unavailable(reason);

    /// <inheritdoc />
    public ValueTask<IAsyncDisposable> WatchAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IAsyncDisposable>(new Nothing());

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<PresentingProcess>> GetPresentingProcessesAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<PresentingProcess>>([]);

    /// <inheritdoc />
    public ValueTask<IFrameSubscription> SubscribeAsync(int processId, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(reason);

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private sealed class Nothing : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
