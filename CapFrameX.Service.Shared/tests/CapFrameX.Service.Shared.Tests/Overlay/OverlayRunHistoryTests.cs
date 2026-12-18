using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Capture;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>The run history in the texts of the overlay; the table in the format the renderer reads (RunHistory.h, version 1).</summary>
public sealed class OverlayRunHistoryTests
{
    private static CaptureHistoryDto History(
        string second = "p1",
        string third = "p0dot2",
        string related = "average",
        bool enabled = true,
        CaptureResultDto? result = null,
        params CaptureRunDto[] runs) =>
        new(enabled, 3, second, third, related, 3, true, runs, null, result, null);

    private static CaptureRunDto Run(double average, double second, double third, double? deviation = null, bool outlier = false) =>
        new(1, DateTimeOffset.UnixEpoch, "Game", 20, 2000, average, second, third, deviation, outlier, null);

    private static string[] Lines(CaptureHistoryDto history, int digits = 1) => OverlayRunHistory.Table(history, digits).Split('\n');

    [Fact]
    public void A_session_begins_with_its_captions_and_no_runs() =>
        Assert.Equal(["RH1\t1\t3\t1\t0", "C\tAvg\tP1\tP0.2", "T\tResult\tOff"], Lines(History()));

    [Fact]
    public void Runs_carry_their_numbers_their_deviation_and_whether_they_are_outliers()
    {
        var first = Run(142.06, 117.31, 98.44);
        Assert.Equal("R\t142.1\t117.3\t98.4\t-\t0", Lines(History(runs: first))[2]);

        var history = History(runs: [first with { DeviationPercent = 0 }, Run(100.5, 80, 60, -29.256, outlier: true)]);

        Assert.Equal(["R\t142.1\t117.3\t98.4\t0.00\t0", "R\t100.5\t80.0\t60.0\t-29.26\t1"], Lines(history)[2..4]);
        Assert.Equal("R\t142\t117\t98\t0.00\t0", Lines(history, digits: 0)[2]);
    }

    [Fact]
    public void The_result_stands_below_the_runs_once_there_is_one()
    {
        var lines = Lines(History(result: new CaptureResultDto(142.6, 117.7, 98.7, 3), runs: Run(142, 117, 98, 0)));

        Assert.Equal(["A\t142.6\t117.7\t98.7", "T\tResult\tOff"], lines[^2..]);
    }

    /// <summary>A metric that is switched off has no column, and the deviations point at the right one.</summary>
    [Theory]
    [InlineData("p1", "p0dot2", "second", "1", "C\tAvg\tP1\tP0.2", "R\t142.0\t117.0\t98.0\t1.50\t0")]
    [InlineData("p1", "p0dot2", "third", "2", "C\tAvg\tP1\tP0.2", "R\t142.0\t117.0\t98.0\t1.50\t0")]
    [InlineData("none", "p0dot2", "third", "1", "C\tAvg\tP0.2", "R\t142.0\t98.0\t1.50\t0")]
    [InlineData("none", "p0dot2", "second", "-1", "C\tAvg\tP0.2", "R\t142.0\t98.0\t-\t0")]
    [InlineData("none", "none", "average", "0", "C\tAvg", "R\t142.0\t1.50\t0")]
    public void Columns_follow_the_metrics_of_the_session(string second, string third, string related, string reference, string captions, string run)
    {
        var lines = Lines(History(second, third, related, runs: Run(142, 117, 98, 1.5)));

        Assert.Equal($"RH1\t1\t3\t1\t{reference}", lines[0]);
        Assert.Equal([captions, run], lines[1..3]);
    }

    [Fact]
    public void A_history_that_is_off_says_so() => Assert.StartsWith("RH1\t0\t", OverlayRunHistory.Table(History(enabled: false), 1), StringComparison.Ordinal);

    /// <summary>The renderer reads texts of 2,048 bytes; one that is longer empties the whole overlay.</summary>
    [Fact]
    public void The_longest_session_fits_the_renderers_text()
    {
        var run = Run(99999.123456, 99999.123456, 99999.123456, -1000.123, outlier: true);
        var history = History("onePercentLowAverage", "zerodotTwoPercentLowAverage", runs: [.. Enumerable.Repeat(run, 30)]);

        var table = OverlayRunHistory.Table(history, 6);

        Assert.Equal(20, table.Split('\n').Count(line => line.StartsWith('R') && line[1] == '\t'));
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(table), 1, 2048);
    }

    [Fact]
    public void The_single_texts_are_1xs()
    {
        var runs = new[] { Run(142.1, 117.3, 98.4, 0), Run(100.5, 80, 60, -29, outlier: true) };

        Assert.Null(OverlayRunHistory.Runs(History(), 1));
        Assert.Null(OverlayRunHistory.Result(History(runs: runs), 1));
        Assert.Equal(
            "Avg=142.1 FPS | P1=117.3 FPS | P0.2=98.4 FPS\nAvg=100.5 FPS | P1=80.0 FPS | P0.2=60.0 FPS [outlier]",
            OverlayRunHistory.Runs(History(runs: runs), 1));

        var aggregated = History(third: "none", result: new CaptureResultDto(121, 99, 0, 2), runs: runs[..1]);
        Assert.Equal("Avg=121.0 FPS | P1=99.0 FPS", OverlayRunHistory.Result(aggregated, 1));
        Assert.EndsWith("\nAvg=121.0 FPS | P1=99.0 FPS", OverlayRunHistory.Runs(aggregated, 1), StringComparison.Ordinal);
    }
}
