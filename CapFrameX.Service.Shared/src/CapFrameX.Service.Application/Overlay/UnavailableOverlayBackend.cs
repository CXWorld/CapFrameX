using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Core.Capabilities;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>Reports <c>overlay</c> from what the host's backend says about itself.</summary>
/// <param name="backend">The host's overlay.</param>
public sealed class OverlayCapabilities(IOverlayBackend backend) : ICapabilitySource
{
    /// <inheritdoc />
    public IEnumerable<CapabilityDto> GetCapabilities()
    {
        var availability = backend.Availability;

        yield return new CapabilityDto(
            CapabilityIds.Overlay,
            "In-game overlay",
            availability.IsAvailable ? CapabilityStates.Available : CapabilityStates.Unavailable,
            "overlay",
            availability.IsAvailable ? null : availability.Reason);
    }
}

/// <summary>The overlay of a host that has none: it takes every call and shows nothing.</summary>
/// <param name="reason">Why, phrased for a user.</param>
public sealed class UnavailableOverlayBackend(string reason) : IOverlayBackend
{
    /// <inheritdoc />
    public event Action? StateChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public PlatformAvailability Availability { get; } = PlatformAvailability.Unavailable(reason);

    /// <inheritdoc />
    public OverlayBackendState State => OverlayBackendState.Off;

    /// <inheritdoc />
    public ValueTask ApplyAsync(string? templateJson, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask SetTargetAsync(int? processId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask SetVisibleAsync(bool visible, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask SetOptionsAsync(OverlayOptions options, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask PublishValuesAsync(string valuesJson, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask<byte[]?> RenderPreviewAsync(
        string templateJson,
        int width,
        int height,
        CancellationToken cancellationToken = default) => ValueTask.FromResult<byte[]?>(null);

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
