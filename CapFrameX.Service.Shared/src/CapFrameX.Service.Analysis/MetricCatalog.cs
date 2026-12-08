using CapFrameX.Extensions.NetStandard;
using CapFrameX.Service.Contracts.Analysis;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Analysis;

/// <summary>Which sequence a metric has to be computed from.</summary>
public enum MetricSource
{
    /// <summary>The time between presents.</summary>
    Frametimes,

    /// <summary>The time the GPU was busy, which not every capture records.</summary>
    GpuActive,
}

/// <summary>
/// The metrics this service can produce, and what a caller calls them.
/// </summary>
/// <remarks>
/// Only the ones <see cref="IStatisticProvider.GetFpsMetricValue"/> actually computes are listed.
/// The ones it answers with <c>NaN</c> - frames per watt, which needs power data and a coefficient -
/// would otherwise appear in the catalogue and then never produce a number.
/// </remarks>
public static class MetricCatalog
{
    /// <summary>Unit every metric in this catalogue is measured in.</summary>
    public const string Unit = "fps";

    private static readonly IReadOnlyDictionary<EMetric, MetricSource> Sources =
        new Dictionary<EMetric, MetricSource>
        {
            [EMetric.Max] = MetricSource.Frametimes,
            [EMetric.P99] = MetricSource.Frametimes,
            [EMetric.P95] = MetricSource.Frametimes,
            [EMetric.Average] = MetricSource.Frametimes,
            [EMetric.Median] = MetricSource.Frametimes,
            [EMetric.P5] = MetricSource.Frametimes,
            [EMetric.P1] = MetricSource.Frametimes,
            [EMetric.P0dot2] = MetricSource.Frametimes,
            [EMetric.P0dot1] = MetricSource.Frametimes,
            [EMetric.OnePercentLowAverage] = MetricSource.Frametimes,
            [EMetric.ZerodotTwoPercentLowAverage] = MetricSource.Frametimes,
            [EMetric.ZerodotOnePercentLowAverage] = MetricSource.Frametimes,
            [EMetric.OnePercentLowIntegral] = MetricSource.Frametimes,
            [EMetric.ZerodotTwoPercentLowIntegral] = MetricSource.Frametimes,
            [EMetric.ZerodotOnePercentLowIntegral] = MetricSource.Frametimes,
            [EMetric.Min] = MetricSource.Frametimes,
            [EMetric.AdaptiveStd] = MetricSource.Frametimes,

            // These three share their branch with Average, P1 and the 1% low average, so feeding
            // them frametimes would quietly return the plain metric under a GPU label.
            [EMetric.GpuActiveAverage] = MetricSource.GpuActive,
            [EMetric.GpuActiveP1] = MetricSource.GpuActive,
            [EMetric.GpuActiveOnePercentLowAverage] = MetricSource.GpuActive,
        };

    private static readonly IReadOnlyDictionary<string, EMetric> ByKey =
        Sources.Keys.ToDictionary(Key, metric => metric, StringComparer.OrdinalIgnoreCase);

    /// <summary>Every metric this service can compute.</summary>
    public static IReadOnlyList<EMetric> Supported { get; } = [.. Sources.Keys];

    /// <summary>What the analysis returns when the caller names no metrics.</summary>
    /// <remarks>
    /// The five tiles the analysis view opens with: the four the plan names, and the adaptive
    /// standard deviation the mockup puts beside them - the one tile that says how evenly the
    /// frames arrived rather than how fast.
    /// </remarks>
    public static IReadOnlyList<EMetric> Default { get; } =
    [
        EMetric.Average,
        EMetric.P95,
        EMetric.OnePercentLowAverage,
        EMetric.ZerodotOnePercentLowAverage,
        EMetric.AdaptiveStd,
    ];

    /// <summary>
    /// The percentile bars of the analysis view, top to bottom.
    /// </summary>
    /// <remarks>
    /// The rows of 1.x's statistics chart from P99 down to the 0.1% low, in its order. The
    /// extremes and the integrals stay tiles a user can choose, because a bar for the single
    /// fastest frame says little and would set the scale for all the others; the median as well,
    /// because nine rows are what fits beside the frame pacing at the smallest window the view is
    /// drawn for, and it lies next to the average.
    /// </remarks>
    public static IReadOnlyList<EMetric> Percentiles { get; } =
    [
        EMetric.P99,
        EMetric.P95,
        EMetric.Average,
        EMetric.P5,
        EMetric.P1,
        EMetric.OnePercentLowAverage,
        EMetric.P0dot2,
        EMetric.P0dot1,
        EMetric.ZerodotOnePercentLowAverage,
    ];

    /// <summary>
    /// What CapFrameX 1.x calls each statistic when it shows them over frame times.
    /// </summary>
    /// <remarks>
    /// Written out as 1.x writes them in its statistics list, because the frame rate's P95 is the
    /// frame time's P5 and the 1% low is the average of the slowest percent: a frame time labelled
    /// "P95" would be a different number.
    /// </remarks>
    private static readonly IReadOnlyDictionary<EMetric, string> FrametimeLabels =
        new Dictionary<EMetric, string>
        {
            [EMetric.Max] = "Min",
            [EMetric.P99] = "P1",
            [EMetric.P95] = "P5",
            [EMetric.Average] = "Average",
            [EMetric.Median] = "Median",
            [EMetric.P5] = "P95",
            [EMetric.P1] = "P99",
            [EMetric.P0dot2] = "P99.8",
            [EMetric.P0dot1] = "P99.9",
            [EMetric.OnePercentLowAverage] = "1% High Average",
            [EMetric.ZerodotTwoPercentLowAverage] = "0.2% High Average",
            [EMetric.ZerodotOnePercentLowAverage] = "0.1% High Average",
            [EMetric.OnePercentLowIntegral] = "1% High Integral",
            [EMetric.ZerodotTwoPercentLowIntegral] = "0.2% High Integral",
            [EMetric.ZerodotOnePercentLowIntegral] = "0.1% High Integral",
            [EMetric.Min] = "Max",
            [EMetric.AdaptiveStd] = "Adaptive STDEV",
            [EMetric.GpuActiveAverage] = "GPU-Busy Average",
            [EMetric.GpuActiveP1] = "GPU-Busy P99",
            [EMetric.GpuActiveOnePercentLowAverage] = "GPU-Busy 1% High Average",
        };

    /// <summary>What a tile calls each metric: the vocabulary of the 2.0 mockups.</summary>
    private static readonly IReadOnlyDictionary<EMetric, string> Names =
        new Dictionary<EMetric, string>
        {
            [EMetric.Max] = "Max",
            [EMetric.P99] = "P99",
            [EMetric.P95] = "P95",
            [EMetric.Average] = "Average",
            [EMetric.Median] = "Median",
            [EMetric.P5] = "P5",
            [EMetric.P1] = "P1",
            [EMetric.P0dot2] = "P0.2",
            [EMetric.P0dot1] = "P0.1",
            [EMetric.OnePercentLowAverage] = "1% low",
            [EMetric.ZerodotTwoPercentLowAverage] = "0.2% low",
            [EMetric.ZerodotOnePercentLowAverage] = "0.1% low",
            [EMetric.OnePercentLowIntegral] = "1% low integral",
            [EMetric.ZerodotTwoPercentLowIntegral] = "0.2% low integral",
            [EMetric.ZerodotOnePercentLowIntegral] = "0.1% low integral",
            [EMetric.Min] = "Min",
            [EMetric.AdaptiveStd] = "Adaptive std. dev.",
            [EMetric.GpuActiveAverage] = "GPU busy average",
            [EMetric.GpuActiveP1] = "GPU busy P1",
            [EMetric.GpuActiveOnePercentLowAverage] = "GPU busy 1% low",
        };

    /// <summary>What a tile calls a metric.</summary>
    /// <param name="metric">The metric.</param>
    public static string Name(EMetric metric) =>
        Names.TryGetValue(metric, out var name) ? name : metric.GetShortDescription();

    /// <summary>
    /// The frame time statistic that stands under a frame rate statistic.
    /// </summary>
    /// <remarks>
    /// <see cref="IStatisticProvider.GetFrametimeMetricValue"/> already turns the percentiles
    /// around - its <see cref="EMetric.P99"/> is the frame time's first percentile - but not the
    /// extremes: its <see cref="EMetric.Max"/> is the longest frame, which belongs under the lowest
    /// frame rate. 1.x pairs them the same way in its statistics list.
    /// </remarks>
    /// <param name="metric">The frame rate statistic.</param>
    public static EMetric FrametimeCounterpart(EMetric metric) => metric switch
    {
        EMetric.Max => EMetric.Min,
        EMetric.Min => EMetric.Max,
        _ => metric,
    };

    /// <summary>What 1.x calls the frame time statistic under a frame rate statistic.</summary>
    /// <param name="metric">The frame rate statistic.</param>
    public static string FrametimeLabel(EMetric metric) =>
        FrametimeLabels.TryGetValue(metric, out var label) ? label : metric.GetShortDescription();

    /// <summary>Every metric this service can compute, as a picker lists them.</summary>
    public static IReadOnlyList<MetricInfoDto> Describe() =>
        [.. Supported.Select(metric => new MetricInfoDto(
            Key(metric),
            metric.GetShortDescription(),
            Source(metric) == MetricSource.GpuActive ? "gpuActive" : "frametimes",
            Name(metric),
            metric.GetDescription()))];

    /// <summary>The stable identifier of a metric, which a saved tile layout refers to.</summary>
    /// <param name="metric">The metric.</param>
    public static string Key(EMetric metric)
    {
        var name = metric.ToString();

        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    /// <summary>Which sequence a metric has to be computed from.</summary>
    /// <param name="metric">The metric.</param>
    public static MetricSource Source(EMetric metric) =>
        Sources.TryGetValue(metric, out var source)
            ? source
            : throw new ArgumentOutOfRangeException(nameof(metric), metric, "Not a metric this service computes.");

    /// <summary>Resolves what a caller asked for.</summary>
    /// <param name="key">The identifier, in any casing.</param>
    /// <param name="metric">The metric it names.</param>
    public static bool TryParse(string? key, out EMetric metric)
    {
        if (!string.IsNullOrWhiteSpace(key) && ByKey.TryGetValue(key.Trim(), out metric))
        {
            return true;
        }

        metric = EMetric.None;

        return false;
    }

    /// <summary>Puts a computed value into the shape the frontend binds to.</summary>
    /// <param name="metric">The metric.</param>
    /// <param name="value">Its value, or <c>null</c> where the capture does not allow one.</param>
    /// <param name="milliseconds">The frame time statistic under it, where one was computed.</param>
    public static MetricDto Describe(EMetric metric, double? value, double? milliseconds = null) =>
        new(
            Key(metric),
            metric.GetShortDescription(),
            Clean(value),
            Unit,
            Clean(milliseconds),
            FrametimeLabel(metric),
            Name(metric));

    /// <summary>
    /// A metric the provider could not compute comes back as <c>NaN</c>, which JSON cannot carry
    /// and a tile cannot show. It becomes an absent value instead.
    /// </summary>
    private static double? Clean(double? value) =>
        value is null || double.IsNaN(value.Value) || double.IsInfinity(value.Value) ? null : value;
}
