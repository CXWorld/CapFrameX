using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Telemetry;

/// <summary>
/// The telemetry source of a host that has none yet: it offers no sensor and says why.
/// </summary>
/// <remarks>
/// So a host without a source still answers the sensor endpoints and reports the telemetry
/// capabilities as unavailable with a reason, instead of failing to resolve the hub.
/// </remarks>
/// <param name="reason">Why there are no sensors, phrased for a user.</param>
public sealed class UnavailableTelemetrySource(string reason) : ITelemetrySource
{
    /// <inheritdoc />
    public PlatformAvailability Availability { get; } = PlatformAvailability.Unavailable(reason);

    /// <inheritdoc />
    public PlatformAvailability LowLevelAvailability { get; } = PlatformAvailability.Unavailable(reason);

    /// <inheritdoc />
    public string? Description => null;

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SensorDescriptor>> GetSensorsAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<SensorDescriptor>>([]);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SensorSample>> ReadAsync(
        IReadOnlyCollection<string> sensorIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sensorIds);

        var now = DateTimeOffset.UtcNow;

        return ValueTask.FromResult<IReadOnlyList<SensorSample>>(
            [.. sensorIds.Select(id => new SensorSample(id, null, now))]);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
