using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Contracts.Telemetry;

namespace CapFrameX.Service.Application.Telemetry;

/// <summary>The sensor statistics of one indexed record.</summary>
/// <remarks>
/// Through <see cref="RecordAnalyzer"/>, so the capture is read by the same reader and served from
/// the same cache as its analysis: opening a record's frames and then its sensors reads the file once.
/// </remarks>
/// <param name="records">Loads a record's capture.</param>
public sealed class RecordSensorStatistics(RecordAnalyzer records)
{
    /// <summary>Reads the capture and describes its sensors.</summary>
    /// <param name="id">The record.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The statistics, or why the capture could not be read.</returns>
    public async Task<(RecordLoad Load, RecordSensorsResponse? Statistics)> DescribeAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var load = await records.LoadAsync(id, cancellationToken);

        return load.Session is { } session
            ? (load, CaptureSensorStatistics.Describe(id, session))
            : (load, null);
    }
}
