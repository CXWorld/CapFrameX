using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Contracts.Analysis;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Analysis.Tests;

/// <summary>
/// The variances: how far each frame time lies from the one before it, in 1.x's five groups.
/// </summary>
/// <remarks>
/// The provider counts and rounds; what is tested is which frames it is handed and that each share
/// comes back under the group it is of.
/// </remarks>
public sealed class VarianceTests
{
    [Fact]
    public void Each_difference_is_counted_in_the_group_it_falls_into()
    {
        // Differences of 1, 3, 6, 10, 20 and 0 ms, up and down: one per group, two in the first.
        var variances = Variances(Captures.Of(Captures.Run([10, 11, 14, 8, 18, 38, 38])));

        Assert.Equal([0d, 2, 4, 8, 12], variances.Select(group => group.FromMs));
        Assert.Equal([2d, 4, 8, 12, null], variances.Select(group => group.ToMs));
        Assert.Equal([33.33, 16.67, 16.67, 16.67, 16.67], variances.Select(group => group.Percent));
    }

    [Fact]
    public void A_difference_on_a_limit_belongs_to_the_group_that_begins_there()
    {
        var variances = Variances(Captures.Of(Captures.Run([10, 12, 16, 24, 36])));

        Assert.Equal([0d, 25, 25, 25, 25], variances.Select(group => group.Percent));
    }

    [Fact]
    public void The_step_from_one_run_to_the_next_is_no_difference()
    {
        var variances = Variances(Captures.Of(
            Captures.Run(Captures.Steady(30, 10)),
            Captures.Run(Captures.Steady(30, 40))));

        Assert.Equal(100, variances[0].Percent);
        Assert.Equal(0, variances[^1].Percent);
    }

    [Fact]
    public void Only_the_frames_of_the_window_count()
    {
        // A second of even frames, then a second that jumps by 20 ms with every frame.
        double[] frametimes = [.. Captures.Steady(100, 10), .. Enumerable.Range(0, 50).Select(at => at % 2 == 0 ? 10d : 30d)];
        var session = Captures.Of(Captures.Run(frametimes));

        Assert.Equal(100, Variances(session, new AnalysisRequest { IncludeDetails = true, EndSeconds = 0.9 })[0].Percent);
        Assert.Equal(100, Variances(session, new AnalysisRequest { IncludeDetails = true, StartSeconds = 1.05 })[^1].Percent);
    }

    [Fact]
    public void One_run_can_be_asked_for_on_its_own()
    {
        var session = Captures.Of(Captures.Run([10, 30, 10, 30]), Captures.Run(Captures.Steady()));

        Assert.Equal(100, Variances(session, new AnalysisRequest { IncludeDetails = true, Run = 0 })[^1].Percent);
        Assert.Equal(100, Variances(session, new AnalysisRequest { IncludeDetails = true, Run = 1 })[0].Percent);
    }

    [Fact]
    public void Removing_outliers_takes_no_difference_out()
    {
        // Without the long frame its neighbours would stand side by side, 0 ms apart.
        double[] frametimes = [.. Captures.Steady(600, 10), 200, .. Captures.Steady(600, 10)];
        var session = Captures.Of(Captures.Run(frametimes));

        Assert.Equal(
            Variances(session),
            Variances(session, new AnalysisRequest { IncludeDetails = true, OutlierMethod = ERemoveOutlierMethod.DeciPercentile }));
        Assert.True(Variances(session)[^1].Percent > 0);
    }

    [Fact]
    public void A_frame_without_a_frame_time_is_skipped()
    {
        // The first frame of a run has none before it to measure from, which files hold as zero.
        var variances = Variances(Captures.Of(Captures.Run([0, 20, 20, 0, 20, 20])));

        Assert.Equal(100, variances[0].Percent);
    }

    [Fact]
    public void A_capture_with_nothing_to_compare_has_no_variances()
    {
        var details = new AnalysisRequest { IncludeDetails = true };

        Assert.Null(Analyze(Captures.Of(), details).Variances);
        Assert.Null(Analyze(Captures.Of(Captures.Run([16.6]), Captures.Run([16.6])), details).Variances);
        Assert.Null(Analyze(Captures.Of(Captures.Run(Captures.Steady())), details with { StartSeconds = 100, EndSeconds = 200 }).Variances);
    }

    [Fact]
    public void The_shares_are_the_desktop_app_numbers()
    {
        var session = Captures.Of(Captures.Run(AnalysisServiceTests.Uneven()), Captures.Run(AnalysisServiceTests.Uneven()));
        var expected = new FrametimeStatisticProvider(new AnalysisSettings()).GetFrametimeVariancePercentages(session);

        Assert.Equal(expected.Select(share => Math.Round(share * 100, 2)), Variances(session).Select(group => group.Percent));
    }

    private static IReadOnlyList<VarianceShareDto> Variances(ISession session, AnalysisRequest? request = null) =>
        Analyze(session, request ?? new AnalysisRequest { IncludeDetails = true }).Variances!;

    private static AnalysisDto Analyze(ISession session, AnalysisRequest request) =>
        new AnalysisService(new AnalysisSettings()).Analyze(session, request);
}
