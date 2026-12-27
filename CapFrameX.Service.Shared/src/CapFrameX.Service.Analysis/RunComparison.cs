using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Analysis;

/// <summary>Which of a run's three numbers the outlier analysis compares.</summary>
public enum RelatedMetric
{
    /// <summary>The average frame rate.</summary>
    Average,

    /// <summary>The second metric.</summary>
    Second,

    /// <summary>The third metric.</summary>
    Third,
}

/// <summary>
/// The three numbers a run is compared by: its average and two metrics the user chose, all frame
/// rates. CapFrameX 1.x's <c>IMetricAnalysis</c>.
/// </summary>
/// <param name="Average">The average frame rate.</param>
/// <param name="Second">The second metric; NaN where the provider cannot compute it.</param>
/// <param name="Third">The third metric; NaN where the provider cannot compute it.</param>
public readonly record struct RunMetrics(double Average, double Second, double Third)
{
    /// <summary>Nothing measured: a run without frames.</summary>
    public static RunMetrics None { get; } = new(double.NaN, double.NaN, double.NaN);

    /// <summary>The number the outlier analysis compares.</summary>
    /// <param name="related">Which one.</param>
    public double Pick(RelatedMetric related) => related switch
    {
        RelatedMetric.Second => Second,
        RelatedMetric.Third => Third,
        _ => Average,
    };
}

/// <summary>
/// Measures runs and finds the outliers among them, as CapFrameX 1.x's run history and its
/// aggregation do.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A run is measured over all its frame times by
/// <see cref="FrametimeStatisticProvider.GetMetricAnalysis"/>, without a window and without removing
/// outliers, as both places in 1.x do.</item>
/// <item>A run is an outlier when its related metric lies further from the median of the runs than
/// the outlier percentage, decided by <see cref="FrametimeStatisticProvider.GetOutlierAnalysis"/>
/// itself.</item>
/// <item>The deviation is that same quantity with its sign, so a run is flagged exactly when the
/// absolute deviation exceeds the percentage.</item>
/// </list>
/// The one place the rule lives: the capture's run history and the aggregation view both ask here.
/// </remarks>
public sealed class RunComparison
{
    private readonly FrametimeStatisticProvider _provider;

    /// <summary>Creates the comparison over the user's analysis options.</summary>
    /// <param name="options">The options; they set the rounding of every frame rate.</param>
    public RunComparison(IFrametimeStatisticProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _provider = new FrametimeStatisticProvider(options);
    }

    /// <summary>The related metric a settings key names; the average for anything else.</summary>
    /// <param name="key">"average", "second" or "third", case ignored.</param>
    public static RelatedMetric ParseRelated(string? key) => key?.Trim().ToLowerInvariant() switch
    {
        "second" => RelatedMetric.Second,
        "third" => RelatedMetric.Third,
        _ => RelatedMetric.Average,
    };

    /// <summary>Measures one run.</summary>
    /// <param name="frametimes">Its frame times, in milliseconds.</param>
    /// <param name="second">The second metric.</param>
    /// <param name="third">The third metric.</param>
    public RunMetrics Measure(IList<double> frametimes, EMetric second, EMetric third)
    {
        ArgumentNullException.ThrowIfNull(frametimes);

        if (frametimes.Count == 0)
        {
            return RunMetrics.None;
        }

        // The display times are passed as well, as 1.x does, but read only when its option to
        // measure on display changes is on - which this service does not offer.
        var result = _provider.GetMetricAnalysis(
            new MetricSamples { Frametimes = frametimes, Displaytimes = frametimes },
            useDisplayChangeMetrics: false,
            second.ToString(),
            third.ToString());

        return new RunMetrics(result.Average, result.Second, result.Third);
    }

    /// <summary>
    /// The median of the related metric over the runs; NaN for fewer than two runs, where there is
    /// nothing to compare.
    /// </summary>
    /// <param name="runs">The runs.</param>
    /// <param name="related">Which number to compare.</param>
    public double Median(IReadOnlyList<RunMetrics> runs, RelatedMetric related)
    {
        ArgumentNullException.ThrowIfNull(runs);

        if (runs.Count < 2)
        {
            return double.NaN;
        }

        try
        {
            return _provider.GetPQuantileSequence([.. runs.Select(run => run.Pick(related))], 0.5);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return double.NaN;
        }
    }

    /// <summary>
    /// How far a value lies from the median, in per cent and with its sign; nothing where either is
    /// not a number or the median is not positive.
    /// </summary>
    /// <param name="value">The run's related metric.</param>
    /// <param name="median">The median of the runs.</param>
    public static double? Deviation(double value, double median) =>
        double.IsFinite(median) && median > 0 && double.IsFinite(value)
            ? (value - median) / median * 100d
            : null;

    /// <summary>Which runs are outliers, in the order given.</summary>
    /// <param name="runs">The runs.</param>
    /// <param name="related">Which number to compare.</param>
    /// <param name="percentage">How far from the median a run may lie, in per cent.</param>
    public bool[] Outliers(IReadOnlyList<RunMetrics> runs, RelatedMetric related, int percentage)
    {
        ArgumentNullException.ThrowIfNull(runs);

        if (runs.Count == 0)
        {
            return [];
        }

        return _provider.GetOutlierAnalysis(
            [.. runs.Select(run => (IMetricAnalysis)new MetricAnalysis { Average = run.Average, Second = run.Second, Third = run.Third })],
            related.ToString(),
            percentage);
    }
}
