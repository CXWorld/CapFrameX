using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Contracts.Report;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Application.Report;

/// <summary>Puts a record's description, frame statistics and sensors into a report row.</summary>
public static class ReportRows
{
    /// <summary>The row of a record whose capture was read.</summary>
    /// <param name="record">How the record list describes it.</param>
    /// <param name="session">Its capture.</param>
    /// <param name="sensors">The capture's sensor statistics, or <c>null</c> without any.</param>
    /// <param name="statistics">Computes the frame statistics.</param>
    /// <param name="usePmdValues">Whether power comes from a power measurement device instead of the sensors.</param>
    public static ReportRowDto Row(
        RecordSummaryDto record,
        ISession session,
        RecordSensorsResponse? sensors,
        ReportStatistics statistics,
        bool usePmdValues)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(statistics);

        var values = Description(record);
        var sensorValues = ReportSensors.Read(sensors);

        // As 1.x: with "Use PMD values" the power columns, and the frames per watt made of them,
        // are the device's; without, the sensors'. Either way a missing reading stays missing.
        double? cpuWatts = usePmdValues ? ReportStatistics.PmdAverage(session, gpu: false) : Sensor(sensorValues, ReportColumns.CpuPower);
        double? gpuWatts = usePmdValues ? ReportStatistics.PmdAverage(session, gpu: true) : Sensor(sensorValues, ReportColumns.GpuPower);

        var frames = statistics.Describe(session, cpuWatts, gpuWatts);

        values[ReportColumns.Frames] = frames.Frames;
        values[ReportColumns.Duration] = frames.DurationSeconds;
        values[ReportColumns.Ram] = Trimmed(session.Info?.SystemRam);

        foreach (var (metric, value) in frames.FrameRates)
        {
            values[MetricCatalog.Key(metric)] = value;
        }

        values[ReportColumns.AnimationErrorP99] = frames.AnimationErrorP99;
        values[ReportColumns.AnimationErrorAverage] = frames.AnimationErrorAverage;
        values[ReportColumns.AppLatency] = frames.AppLatency;
        values[ReportColumns.GpuBusyAverage] = frames.GpuBusyAverage;
        values[ReportColumns.GpuBusyDeviation] = frames.GpuBusyDeviation;
        values[ReportColumns.CpuFpsPerTenWatts] = frames.CpuFpsPerTenWatts;
        values[ReportColumns.GpuFpsPerTenWatts] = frames.GpuFpsPerTenWatts;

        foreach (var column in ReportSensors.Columns)
        {
            values[column] = Sensor(sensorValues, column);
        }

        values[ReportColumns.CpuPower] = cpuWatts;
        values[ReportColumns.GpuPower] = gpuWatts;

        return new ReportRowDto(record.Id, values);
    }

    /// <summary>The row of a record whose capture could not be read: its description and why.</summary>
    /// <param name="id">The record.</param>
    /// <param name="record">How the record list describes it, if it is indexed.</param>
    /// <param name="error">Why there are no numbers.</param>
    public static ReportRowDto Failed(Guid id, RecordSummaryDto? record, string error) =>
        new(id, record is null ? new Dictionary<string, object?>() : Description(record), error);

    /// <summary>
    /// What the record list says about the record: the words the user sees there and may have
    /// edited, rather than what the file said when it was written.
    /// </summary>
    private static Dictionary<string, object?> Description(RecordSummaryDto record) =>
        new(StringComparer.Ordinal)
        {
            [ReportColumns.Game] = record.GameName ?? record.Name,
            // One time stamp for both columns: the view writes the day of it in one and the time
            // of day in the other, in the reader's own format and time zone.
            [ReportColumns.Date] = record.CreatedAt.ToString("O"),
            [ReportColumns.Time] = record.CreatedAt.ToString("O"),
            [ReportColumns.Cpu] = Trimmed(record.Processor),
            [ReportColumns.Gpu] = Trimmed(record.Gpu),
            [ReportColumns.Comment] = record.Comment,
        };

    private static double? Sensor(IReadOnlyDictionary<string, double> values, string column) =>
        values.TryGetValue(column, out var value) ? value : null;

    /// <summary>1.x trims spaces and quotes from the hardware names, which some captures carry.</summary>
    private static string? Trimmed(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim(' ', '"');
}
