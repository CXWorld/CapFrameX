using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Records;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Analysis;

/// <summary>
/// The frame statistics of one capture as a row of CapFrameX 1.x's report shows them.
/// </summary>
/// <param name="Frames">How many frame times the statistics are made of.</param>
/// <param name="DurationSeconds">When the last frame of the last run started, to two places.</param>
/// <param name="FrameRates">
/// The frame rate statistics of <see cref="ReportStatistics.FrameRateMetrics"/>; a value the
/// capture does not allow is <c>null</c>.
/// </param>
/// <param name="AnimationErrorP99">The 99th percentile of the animation error's magnitude, in milliseconds.</param>
/// <param name="AnimationErrorAverage">The average of the animation error's magnitude, in milliseconds.</param>
/// <param name="AppLatency">The input lag estimate, averaged, in milliseconds.</param>
/// <param name="GpuBusyAverage">The average time the GPU was busy per frame, in milliseconds.</param>
/// <param name="GpuBusyDeviation">How far that lies from the average frame time, in percent of it.</param>
/// <param name="CpuFpsPerTenWatts">Frames per second per 10 W of CPU power.</param>
/// <param name="GpuFpsPerTenWatts">Frames per second per 10 W of GPU power.</param>
public sealed record ReportFrameStatistics(
    int Frames,
    double? DurationSeconds,
    IReadOnlyDictionary<EMetric, double?> FrameRates,
    double? AnimationErrorP99,
    double? AnimationErrorAverage,
    double? AppLatency,
    double? GpuBusyAverage,
    double? GpuBusyDeviation,
    double? CpuFpsPerTenWatts,
    double? GpuFpsPerTenWatts);

/// <summary>
/// Computes a report row's frame statistics the way CapFrameX 1.x's report does
/// (<c>ReportViewModel.GetReportInfoFromRecordInfo</c>).
/// </summary>
/// <remarks>
/// <para>
/// Not through <see cref="AnalysisService"/>, because 1.x's report reads the capture differently
/// from its analysis: every run's frame times as one sequence, only the positive and finite ones,
/// no time window and no outlier removal whatever the analysis is set to. A report and the analysis
/// of the same capture can therefore differ where outliers are removed, and they do in 1.x.
/// </para>
/// <para>
/// Every number still comes out of <see cref="FrametimeStatisticProvider"/>; what is here is which
/// sequence goes in and how 1.x rounds what comes out. The one departure: where 1.x wrote a zero or
/// <c>NaN</c> for a value the capture cannot give - an input lag without display times, frames per
/// watt without a power reading - this gives nothing, so an empty cell is not read as a measurement.
/// 1.x's option to compute from display times instead of frame times is not a setting of 2.0; its
/// default, frame times, is what this computes.
/// </para>
/// </remarks>
public sealed class ReportStatistics
{
    private readonly AnalysisSettings _settings;
    private readonly FrametimeStatisticProvider _provider;

    /// <summary>Creates the statistics over the user's analysis options.</summary>
    /// <param name="settings">The rounding digits and windows the provider reads.</param>
    public ReportStatistics(AnalysisSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _provider = new FrametimeStatisticProvider(settings);
    }

    /// <summary>The frame rate statistics a report has a column for, in 1.x's column order.</summary>
    public static IReadOnlyList<EMetric> FrameRateMetrics { get; } =
    [
        EMetric.Max,
        EMetric.P99,
        EMetric.P95,
        EMetric.Average,
        EMetric.Median,
        EMetric.P5,
        EMetric.P1,
        EMetric.OnePercentLowAverage,
        EMetric.OnePercentLowIntegral,
        EMetric.P0dot2,
        EMetric.P0dot1,
        EMetric.ZerodotOnePercentLowAverage,
        EMetric.ZerodotOnePercentLowIntegral,
        EMetric.Min,
        EMetric.AdaptiveStd,
    ];

    /// <summary>The frame times a report is made of: every run's, positive and finite, in order.</summary>
    /// <param name="session">The capture.</param>
    public static IReadOnlyList<double> Frametimes(ISession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return [.. (session.Runs ?? [])
            .Where(run => run?.CaptureData?.MsBetweenPresents is not null)
            .SelectMany(run => run.CaptureData.MsBetweenPresents)
            .Where(time => time > 0 && double.IsFinite(time))];
    }

    /// <summary>
    /// The average power a power measurement device recorded during the capture, as 1.x's report
    /// takes it with "Use PMD values": every run that has readings, as one sequence, to one place.
    /// </summary>
    /// <param name="session">The capture.</param>
    /// <param name="gpu">The GPU's power instead of the CPU's.</param>
    /// <returns>The average, or <c>null</c> where the capture has no readings.</returns>
    public static double? PmdAverage(ISession session, bool gpu)
    {
        ArgumentNullException.ThrowIfNull(session);

        var runs = (session.Runs ?? [])
            .Select(run => gpu ? run?.PmdGpuPower : run?.PmdCpuPower)
            .Where(values => values is { Length: > 0 })
            .ToArray();

        // As 1.x writes it: the average of floats is a float, and that is what gets rounded.
        return runs.Length == 0 ? null : Clean(Math.Round(runs.SelectMany(values => values!).Average(), 1));
    }

    /// <summary>The statistics of one capture.</summary>
    /// <param name="session">The capture; it needs at least one frame.</param>
    /// <param name="cpuWatts">The CPU power the frames per watt are computed with, if there is one.</param>
    /// <param name="gpuWatts">The GPU power the frames per watt are computed with, if there is one.</param>
    public ReportFrameStatistics Describe(ISession session, double? cpuWatts = null, double? gpuWatts = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        var runs = session.Runs ?? [];
        var frametimes = Frametimes(session).ToList();

        var rates = new Dictionary<EMetric, double?>(FrameRateMetrics.Count);

        foreach (var metric in FrameRateMetrics)
        {
            rates[metric] = Clean(_provider.GetFpsMetricValue(frametimes, metric));
        }

        // 1.x reads the GPU-busy column of every run as it stands, without the filter the frame
        // times get. Where nobody measured it the column is all zeros, which is no GPU that did nothing.
        var gpuActive = runs.Any(run => FrameColumns.HasValues(run?.CaptureData?.GpuActive))
            ? runs
                .Where(run => run?.CaptureData?.GpuActive is not null)
                .SelectMany(run => run.CaptureData.GpuActive)
                .ToList()
            : [];

        var animationErrors = runs
            .Where(run => run?.CaptureData?.AnimationError is { Length: > 0 })
            .SelectMany(run => run.CaptureData.AnimationError)
            .Where(error => !double.IsNaN(error))
            .Select(Math.Abs)
            .ToList();

        var times = runs
            .Where(run => run?.CaptureData?.TimeInSeconds is not null)
            .SelectMany(run => run.CaptureData.TimeInSeconds)
            .ToArray();

        return new ReportFrameStatistics(
            Frames: frametimes.Count,
            DurationSeconds: times.Length == 0 ? null : Clean(Math.Round(times[^1], 2)),
            FrameRates: rates,
            AnimationErrorP99: animationErrors.Count == 0
                ? null
                : Clean(Math.Round(
                    _provider.GetPQuantileSequence(animationErrors, 0.99),
                    _settings.FpsValuesRoundingDigits,
                    MidpointRounding.AwayFromZero)),
            AnimationErrorAverage: animationErrors.Count == 0
                ? null
                : Clean(Math.Round(animationErrors.Average(), _settings.FpsValuesRoundingDigits, MidpointRounding.AwayFromZero)),
            AppLatency: AppLatency(session),
            GpuBusyAverage: gpuActive.Count == 0
                ? null
                : Clean(Math.Round(1000 / _provider.GetFpsMetricValue(gpuActive, EMetric.GpuActiveAverage), 1)),
            GpuBusyDeviation: gpuActive.Count == 0 || frametimes.Count == 0
                ? null
                : Clean(Math.Round(Math.Abs(gpuActive.Average() - frametimes.Average()) / frametimes.Average() * 100, 1)),
            CpuFpsPerTenWatts: PerTenWatts(frametimes, EMetric.CpuFpsPerWatt, cpuWatts),
            GpuFpsPerTenWatts: PerTenWatts(frametimes, EMetric.GpuFpsPerWatt, gpuWatts));
    }

    /// <summary>
    /// Frames per second per 10 W; nothing where there is no power to divide by, which 1.x wrote as 0.
    /// </summary>
    private double? PerTenWatts(IList<double> frametimes, EMetric metric, double? watts) =>
        watts is > 0 && frametimes.Count > 0
            ? Clean(_provider.GetPhysicalMetricValue(frametimes, metric, watts.Value))
            : null;

    /// <summary>1.x's app latency: the expected input lag of every displayed frame, averaged, to one place.</summary>
    private static double? AppLatency(ISession session)
    {
        if (!HasInputLagColumns(session))
        {
            return null;
        }

        var lag = session.CalculateInputLagTimes(EInputLagType.Expected).Where(time => !double.IsNaN(time)).ToList();

        return lag.Count == 0 ? null : Clean(Math.Round(lag.Average(), 1));
    }

    /// <summary>
    /// Whether every run carries the columns the estimate is made of, and one of them a display
    /// time: the guard <see cref="AnalysisService"/> puts before the same calculation, which
    /// indexes the columns by frame and makes zeros of a capture that never recorded a display.
    /// </summary>
    private static bool HasInputLagColumns(ISession session) =>
        session.Runs is { Count: > 0 } runs &&
        runs.All(run => run?.CaptureData is { MsBetweenPresents: { Length: > 0 } presents } data &&
            data.TimeInSeconds?.Length >= presents.Length &&
            data.Dropped?.Length >= presents.Length &&
            data.MsUntilDisplayed?.Length >= presents.Length &&
            data.MsInPresentAPI?.Length >= presents.Length) &&
        runs.Any(run => run.CaptureData.MsUntilDisplayed.Any(value => value > 0));

    private static double? Clean(double value) => double.IsFinite(value) ? value : null;
}
