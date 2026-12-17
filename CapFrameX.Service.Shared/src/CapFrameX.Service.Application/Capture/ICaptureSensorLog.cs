using CapFrameX.Data.Session.Contracts;

namespace CapFrameX.Service.Application.Capture;

/// <summary>The run of a capture its sensor values are wanted for.</summary>
/// <param name="StartSeconds">When the run's first frame started, on the frames' clock.</param>
/// <param name="DurationSeconds">How long the run is, from its first frame to its last.</param>
public readonly record struct CaptureSensorWindow(double StartSeconds, double DurationSeconds);

/// <summary>What a sensor log recorded for a run.</summary>
/// <param name="Data">The sensor values on the run's time line; <c>null</c> when there are none.</param>
/// <param name="Problem">
/// Why there are none, or what is missing, in words for the capture log; <c>null</c> when the run has
/// its sensor values.
/// </param>
public sealed record CaptureSensorLogResult(ISessionSensorData2? Data, string? Problem = null)
{
    /// <summary>Nothing recorded and nothing to say: the log was not running.</summary>
    public static CaptureSensorLogResult None { get; } = new(Data: null);
}

/// <summary>
/// Sensor values recorded beside the frames of a capture. Telemetry is not the capture's: a host
/// that has sensors registers an implementation, and without one a record carries no sensor data,
/// as a 1.x record without sensor logging does.
/// </summary>
/// <remarks>
/// One capture at a time, as the capture itself. Every <see cref="StartAsync"/> is followed by one
/// <see cref="StopAsync"/>, also for a capture that came to nothing: the log reads hardware from the
/// start to the stop.
/// </remarks>
public interface ICaptureSensorLog
{
    /// <summary>
    /// Gets ready for a start, once a capture has become possible: whatever takes time before the
    /// first value can be read - finding the hardware - happens here rather than in the first
    /// seconds of a capture. Reads no value; calling it again costs nothing.
    /// </summary>
    /// <param name="cancellationToken">Cancels it.</param>
    ValueTask PrepareAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts recording, at the start of a capture.</summary>
    /// <param name="cancellationToken">Cancels the start.</param>
    ValueTask StartAsync(CancellationToken cancellationToken = default);

    /// <summary>Stops recording and returns what was recorded for the run, on the run's time line.</summary>
    /// <param name="window">The run; <c>null</c> when the capture produced none, which only stops the recording.</param>
    /// <param name="cancellationToken">Cancels the stop.</param>
    ValueTask<CaptureSensorLogResult> StopAsync(CaptureSensorWindow? window, CancellationToken cancellationToken = default);
}
