using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Analysis.Tests;

/// <summary>
/// The outlier rule the run history and the aggregation share. It has to be 1.x's to the bit, so
/// every expectation is the provider's own answer.
/// </summary>
public sealed class RunComparisonTests
{
    private static readonly AnalysisSettings Settings = new();
    private static readonly FrametimeStatisticProvider Provider = new(Settings);
    private static readonly RunComparison Comparison = new(Settings);

    [Fact]
    public void A_run_is_measured_as_GetMetricAnalysis_measures_it()
    {
        var frametimes = AnalysisServiceTests.Uneven();

        var measured = Comparison.Measure(frametimes, EMetric.P1, EMetric.P0dot2);
        var expected = Provider.GetMetricAnalysis(new MetricSamples { Frametimes = frametimes, Displaytimes = frametimes }, false, "P1", "P0dot2");

        Assert.Equal(new RunMetrics(expected.Average, expected.Second, expected.Third), measured);
    }

    [Fact]
    public void A_run_without_frames_measures_nothing()
    {
        var measured = Comparison.Measure([], EMetric.P1, EMetric.P0dot2);

        Assert.True(double.IsNaN(measured.Average));
        Assert.Equal(RunMetrics.None, measured);
    }

    [Theory]
    [InlineData(RelatedMetric.Average, 3)]
    [InlineData(RelatedMetric.Second, 3)]
    [InlineData(RelatedMetric.Third, 1)]
    [InlineData(RelatedMetric.Second, 9)]
    public void The_outliers_are_the_ones_GetOutlierAnalysis_flags(RelatedMetric related, int percentage)
    {
        var runs = Runs();

        var flags = Comparison.Outliers(runs, related, percentage);
        var expected = Provider.GetOutlierAnalysis(
            [.. runs.Select(run => (IMetricAnalysis)new MetricAnalysis { Average = run.Average, Second = run.Second, Third = run.Third })],
            related.ToString(),
            percentage);

        Assert.Equal(expected, flags);
    }

    [Fact]
    public void A_run_is_flagged_exactly_when_its_deviation_exceeds_the_percentage()
    {
        var runs = Runs();

        foreach (var related in Enum.GetValues<RelatedMetric>())
        {
            var median = Comparison.Median(runs, related);
            var flags = Comparison.Outliers(runs, related, 3);

            for (var i = 0; i < runs.Count; i++)
            {
                var deviation = RunComparison.Deviation(runs[i].Pick(related), median)!.Value;

                Assert.Equal(Math.Abs(deviation) > 3, flags[i]);
            }
        }
    }

    [Fact]
    public void The_deviation_keeps_its_sign_and_the_median_is_the_providers()
    {
        var runs = Runs();
        var median = Comparison.Median(runs, RelatedMetric.Second);

        Assert.Equal(Provider.GetPQuantileSequence(runs.Select(run => run.Second).ToList(), 0.5), median);
        Assert.True(RunComparison.Deviation(runs[2].Second, median) < 0);
        Assert.True(RunComparison.Deviation(runs[3].Second, median) > 0);
    }

    [Fact]
    public void Fewer_than_two_runs_have_no_median_and_no_deviation()
    {
        Assert.True(double.IsNaN(Comparison.Median([Runs()[0]], RelatedMetric.Average)));
        Assert.Null(RunComparison.Deviation(100, double.NaN));
        Assert.Null(RunComparison.Deviation(double.NaN, 100));
        Assert.Empty(Comparison.Outliers([], RelatedMetric.Average, 3));
    }

    [Theory]
    [InlineData("average", RelatedMetric.Average)]
    [InlineData("Second", RelatedMetric.Second)]
    [InlineData(" third ", RelatedMetric.Third)]
    [InlineData(null, RelatedMetric.Average)]
    [InlineData("fourth", RelatedMetric.Average)]
    public void The_related_metric_is_read_as_the_settings_spell_it(string? key, RelatedMetric expected) =>
        Assert.Equal(expected, RunComparison.ParseRelated(key));

    private static IReadOnlyList<RunMetrics> Runs() =>
    [
        new(141.6, 99.1, 86.4),
        new(141.2, 98.7, 86.1),
        new(136.9, 92.4, 71.8),
        new(142.0, 99.6, 87.0),
        new(140.9, 98.9, 85.2),
    ];
}
