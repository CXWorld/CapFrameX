using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Contracts.Analysis;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Analysis.Tests;

/// <summary>
/// The numbers over what the display showed instead of what the game presented: 1.x's "Use display change metrics".
/// </summary>
public sealed class DisplayChangeTests
{
    private static readonly EMetric[] Metrics = [EMetric.Average, EMetric.P1, EMetric.Median];

    /// <summary>A game that presents evenly, on a display that shows every other frame late: 10 ms each, shown after 5 and 15.</summary>
    private static ISession Uneven() => Captures.Of(Captures.Run(
        Captures.Steady(200, 10),
        displayChange: [.. Enumerable.Range(0, 200).Select(at => at % 2 == 0 ? 5d : 15d)]));

    [Fact]
    public void The_metrics_follow_the_display_and_the_average_stays_with_the_presents()
    {
        // Shown at an average of 100 fps as well would prove nothing, so a quarter of the frames is never shown.
        var session = Captures.Of(Captures.Run(
            Captures.Steady(200, 10),
            displayChange: [.. Enumerable.Range(0, 200).Select(at => at % 4 == 0 ? 0d : 20d)]));

        var presented = Analyze(session, displayChanges: false);
        var shown = Analyze(session, displayChanges: true);

        Assert.Equal([100d, 100, 100], presented.Metrics.Select(metric => metric.Value!.Value));
        Assert.Equal([100d, 50, 50], shown.Metrics.Select(metric => metric.Value!.Value));
        Assert.Equal(200, shown.Window.FrameCount);
    }

    [Fact]
    public void Curves_percentiles_and_variances_follow_the_display()
    {
        var presented = Analyze(Uneven(), displayChanges: false);
        var shown = Analyze(Uneven(), displayChanges: true);

        Assert.All(presented.LShape, point => Assert.Equal(10, point.Y));
        Assert.Contains(shown.LShape, point => point.Y == 15);
        Assert.Contains(shown.Distribution, point => point.Y > 0 && point.X > 14);
        Assert.DoesNotContain(presented.Distribution, point => point.Y > 0 && point.X > 14);
        Assert.Equal(100, presented.Variances![0].Percent);
        Assert.Equal(100, shown.Variances!.Single(group => group.FromMs == 8).Percent);
        Assert.NotEqual(presented.Percentiles!.Select(bar => bar.Value), shown.Percentiles!.Select(bar => bar.Value));
    }

    [Fact]
    public void A_capture_that_knows_no_display_times_has_no_numbers_of_them()
    {
        // Without the column, with a column of nothing but zeros, and with one run of two.
        ISession[] without =
        [
            Captures.Of(Captures.Run(Captures.Steady())),
            Captures.Of(Captures.Run(Captures.Steady(), displayChange: new double[60])),
            Captures.Of(Captures.Run(Captures.Steady(), displayChange: Captures.Steady()), Captures.Run(Captures.Steady())),
        ];

        foreach (var session in without)
        {
            var shown = Analyze(session, displayChanges: true);

            Assert.Equal([true, false, false], shown.Metrics.Select(metric => metric.Value is not null));
            Assert.Empty(shown.LShape);
            Assert.Empty(shown.Distribution);
        }
    }

    private static AnalysisDto Analyze(ISession session, bool displayChanges) =>
        new AnalysisService(new AnalysisSettings()).Analyze(
            session, new AnalysisRequest { Metrics = Metrics, IncludeDetails = true, DisplayChanges = displayChanges });
}
