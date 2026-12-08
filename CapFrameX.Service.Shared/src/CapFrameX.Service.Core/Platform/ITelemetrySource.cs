namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// Platform port for sensor data: the LibreHardwareMonitor stack with PawnIO on Windows, kernel
/// interfaces with NVML on Linux. Implementations read only the sensors they are asked for, so the
/// demand registry can keep unused hardware groups untouched.
/// </summary>
/// <remarks>
/// Constructing a source must be cheap and touch no hardware: a host creates it with the first
/// question about sensors, and <see cref="Availability"/> is asked for every list of capabilities.
/// The hardware is opened by the first <see cref="GetSensorsAsync"/>.
/// </remarks>
public interface ITelemetrySource : IAsyncDisposable
{
    /// <summary>Whether sensors can be read on this machine, with a reason when they cannot.</summary>
    PlatformAvailability Availability { get; }

    /// <summary>
    /// Whether the privileged hardware access works that some sensors need - PawnIO on Windows,
    /// the privileged helper on Linux - with a reason when it does not. Without it a source still
    /// reads what needs no privilege.
    /// </summary>
    PlatformAvailability LowLevelAvailability { get; }

    /// <summary>What reads the sensors, for a footer line; <c>null</c> when there is nothing to say.</summary>
    string? Description { get; }

    /// <summary>Everything this source offers, including sensors without a well-known metric key.</summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    ValueTask<IReadOnlyList<SensorDescriptor>> GetSensorsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the named sensors. Ids the source does not know are returned with a <c>null</c> value
    /// rather than omitted, so callers can tell "unknown" from "not read this time".
    /// </summary>
    /// <param name="sensorIds">Sensors to read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    ValueTask<IReadOnlyList<SensorSample>> ReadAsync(
        IReadOnlyCollection<string> sensorIds,
        CancellationToken cancellationToken = default);
}
