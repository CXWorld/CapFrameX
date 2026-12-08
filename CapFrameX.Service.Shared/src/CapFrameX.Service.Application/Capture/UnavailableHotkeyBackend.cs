using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// The hotkey backend of a host that has none: it reports itself unavailable with the host's reason
/// and registers nothing, so the capability says why and the capture runs from the view only.
/// </summary>
/// <param name="reason">Why there are no global hotkeys, phrased for a user.</param>
public sealed class UnavailableHotkeyBackend(string reason) : IHotkeyBackend
{
    /// <inheritdoc />
    public PlatformAvailability Availability { get; } = PlatformAvailability.Unavailable(reason);

    /// <inheritdoc />
    public ValueTask<IAsyncDisposable> RegisterAsync(string gesture, Action onPressed, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(reason);

    /// <inheritdoc />
    public string Describe(string gesture) => HotkeyGesture.TryNormalize(gesture, out var normalized) ? normalized : gesture;

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
