using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Contracts.Analysis;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Analysis.Tests;

/// <summary>
/// The input lag estimate of 1.x's synchronization view, as the Input lag tab draws it.
/// </summary>
/// <remarks>
/// The numbers are 1.x's (<c>SessionExtensions.CalculateInputLagTimes</c>); what is tested is that
/// each lands on the frame it belongs to, which the extension does not say - it returns one value
/// per displayed frame and skips the dropped ones.
/// </remarks>
public sealed class InputLagTests
{
    private static readonly AnalysisSettings Settings = new();

    /// <summary>Twelve frames, the fourth and the ninth dropped.</summary>
    private static ISessionRun Run(double startSeconds = 0)
    {
        var frametimes = new double[] { 10, 11, 9, 30, 10, 12, 10, 9, 25, 11, 10, 10 };
        var run = Captures.Run(frametimes, startSeconds);

        run.CaptureData.Dropped = [.. frametimes.Select((_, index) => index is 3 or 8)];
        run.CaptureData.MsUntilDisplayed = [.. frametimes.Select((frame, index) => 8 + index % 3 + frame / 10)];
        run.CaptureData.MsInPresentAPI = [.. frametimes.Select((_, index) => 0.4 + index % 2 * 0.1)];

        return run;
    }

    [Fact]
    public void Every_estimate_lands_on_the_displayed_frame_it_belongs_to()
    {
        var session = Captures.Of(Run(), Run(startSeconds: 1));
        var expected = session.CalculateInputLagTimes(EInputLagType.Expected);
        var lower = session.CalculateInputLagTimes(EInputLagType.LowerBound);
        var upper = session.CalculateInputLagTimes(EInputLagType.UpperBound);

        var series = Series(session);
        var displayed = session.Runs
            .SelectMany(run => run.CaptureData.Dropped)
            .Select((dropped, index) => (dropped, index))
            .Where(frame => !frame.dropped)
            .Select(frame => frame.index)
            .ToArray();

        Assert.Equal(displayed.Length, expected.Count);

        for (var k = 0; k < displayed.Length; k++)
        {
            Assert.Equal(Finite(expected[k]), series.InputLag![displayed[k]]);
            Assert.Equal(Finite(lower[k]), series.InputLagLowerBound![displayed[k]]);
            Assert.Equal(Finite(upper[k]), series.InputLagUpperBound![displayed[k]]);
        }

        // A dropped frame was never displayed, so it has no input lag of its own.
        Assert.Null(series.InputLag![3]);
        Assert.Null(series.InputLag[8]);

        // The first displayed frame of each run has nothing before it to measure from.
        Assert.Null(series.InputLag[0]);
        Assert.Null(series.InputLag[12]);
    }

    [Fact]
    public void The_averages_are_the_ones_the_desktop_app_shows()
    {
        var session = Captures.Of(Run());

        double Average(EInputLagType type) =>
            session.CalculateInputLagTimes(type).Where(double.IsFinite).Average();

        var lag = Analyze(session, new AnalysisRequest { IncludeDetails = true }).InputLag!;

        Assert.Equal(Average(EInputLagType.Expected), lag.ExpectedMs, 12);
        Assert.Equal(Average(EInputLagType.LowerBound), lag.LowerBoundMs, 12);
        Assert.Equal(Average(EInputLagType.UpperBound), lag.UpperBoundMs, 12);
    }

    [Fact]
    public void The_averages_follow_the_window()
    {
        var session = Captures.Of(Run(), Run(startSeconds: 1));

        var whole = Analyze(session, new AnalysisRequest { IncludeDetails = true }).InputLag!;
        var second = Analyze(session, new AnalysisRequest { IncludeDetails = true, StartSeconds = 1 }).InputLag!;
        var expected = session.CalculateInputLagTimes(EInputLagType.Expected).Skip(10).Where(double.IsFinite).Average();

        Assert.Equal(expected, second.ExpectedMs, 12);
        Assert.NotEqual(whole.ExpectedMs, second.ExpectedMs);
    }

    [Fact]
    public void A_capture_without_display_times_has_no_estimate_rather_than_one_of_zeros()
    {
        var session = Captures.Of(Captures.Run(Captures.Steady()));

        Assert.Null(Analyze(session, new AnalysisRequest { IncludeDetails = true }).InputLag);
        Assert.Null(Series(session).InputLag);
    }

    [Fact]
    public void A_capture_whose_columns_are_short_has_no_estimate_rather_than_an_error()
    {
        var run = Run();

        run.CaptureData.MsInPresentAPI = [0.4, 0.5];

        Assert.Null(Analyze(Captures.Of(run), new AnalysisRequest { IncludeDetails = true }).InputLag);
    }

    private static double? Finite(double value) => double.IsFinite(value) ? value : null;

    private static AnalysisDto Analyze(ISession session, AnalysisRequest request) =>
        new AnalysisService(Settings).Analyze(session, request);

    private static SeriesResponse Series(ISession session) =>
        new AnalysisService(Settings).Series(session, new SeriesRequest { Kinds = [SeriesKinds.InputLag] });
}
