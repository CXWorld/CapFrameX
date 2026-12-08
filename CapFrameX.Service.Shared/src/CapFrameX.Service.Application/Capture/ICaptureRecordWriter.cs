using CapFrameX.Data.Session.Contracts;

namespace CapFrameX.Service.Application.Capture;

/// <summary>What a finished capture asks to be written.</summary>
/// <param name="ProcessName">The executable it recorded, without extension.</param>
/// <param name="GameName">The game's name, when CapFrameX knows one.</param>
/// <param name="Runs">The runs: one for a capture, several for an aggregated history.</param>
/// <param name="CapturedAt">When the (last) run was recorded.</param>
/// <param name="Comment">A comment for the record, if any.</param>
/// <param name="System">
/// The machine the record describes - processor, graphics card, memory, driver and the like - when
/// the runs come from records that already say it, as an aggregate of saved captures does; else
/// those fields stay empty.
/// </param>
public sealed record CaptureRecordRequest(
    string ProcessName,
    string? GameName,
    IReadOnlyList<ISessionRun> Runs,
    DateTimeOffset CapturedAt,
    string? Comment = null,
    ISessionInfo? System = null);

/// <summary>Writes a finished capture as a record the library and CapFrameX 1.x read.</summary>
public interface ICaptureRecordWriter
{
    /// <summary>Writes the record.</summary>
    /// <param name="request">What to write.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The file it was written to, or <c>null</c> where nothing was written.</returns>
    Task<string?> WriteAsync(CaptureRecordRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Sensor values recorded beside the frames of a capture. Telemetry is not the capture's: a host
/// that has a sensor source registers an implementation, and without one a record carries no
/// sensor data, as a 1.x record without sensor logging does.
/// </summary>
public interface ICaptureSensorLog
{
    /// <summary>Starts recording, at the start of a capture.</summary>
    /// <param name="cancellationToken">Cancels the start.</param>
    ValueTask StartAsync(CancellationToken cancellationToken = default);

    /// <summary>Stops recording and returns what was recorded for the run, aligned to its frames.</summary>
    /// <param name="durationSeconds">How long the run is, from its first frame.</param>
    /// <param name="cancellationToken">Cancels the stop.</param>
    ValueTask<ISessionSensorData2?> StopAsync(double durationSeconds, CancellationToken cancellationToken = default);
}
