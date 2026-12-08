using CapFrameX.Data.Session.Classes;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.Capture;

namespace CapFrameX.Service.Shared.Tests.Capture;

/// <summary>
/// The run history: slots, the outlier analysis and the aggregation of CapFrameX 1.x.
/// </summary>
public sealed class RunHistoryTests
{
    private static CapturedRun Run(double frameMs, int frames = 600, double spikeMs = 0)
    {
        var data = new SessionCaptureData(frames);

        for (var i = 0; i < frames; i++)
        {
            data.MsBetweenPresents[i] = spikeMs > 0 && i % 50 == 0 ? spikeMs : frameMs;
            data.TimeInSeconds[i] = i * frameMs / 1000;
        }

        return new CapturedRun(DateTimeOffset.UnixEpoch, "Game", new SessionRun { CaptureData = data }, frames * frameMs / 1000);
    }

    private static (RunHistory History, FakeCaptureSettings Settings) Create(CaptureSettingsPatch? patch = null)
    {
        var settings = new FakeCaptureSettings();

        if (patch is not null)
        {
            settings.Set(patch);
        }

        return (new RunHistory(new AnalysisSettings(), settings), settings);
    }

    [Fact]
    public void Runs_take_the_slots_in_order()
    {
        var (history, _) = Create();

        Assert.Equal(1, history.NextIndex());
        Assert.Equal(1, history.Add(Run(10)).Index);
        Assert.Equal(2, history.Add(Run(10)).Index);

        var snapshot = history.Snapshot();
        Assert.Equal(2, snapshot.Runs.Count);
        Assert.Equal(100, snapshot.Runs[0].Average, 1);
        Assert.Equal(3, snapshot.Slots);
        Assert.Equal(2, snapshot.ResultSoFar?.Runs);
    }

    [Fact]
    public void A_complete_history_without_outliers_is_aggregated()
    {
        var (history, _) = Create(new CaptureSettingsPatch(Aggregate: true));

        history.Add(Run(10));
        history.Add(Run(10.1));
        var outcome = history.Add(Run(9.9));

        Assert.NotNull(outcome.AggregatedRuns);
        Assert.Equal(3, outcome.AggregatedRuns!.Count);
        Assert.NotNull(history.Snapshot().Aggregated);
        Assert.All(history.Snapshot().Runs, run => Assert.False(run.Outlier));
    }

    [Fact]
    public void An_outlier_is_flagged_and_replaced_by_the_next_run()
    {
        var (history, _) = Create(new CaptureSettingsPatch(Aggregate: true, RelatedMetric: "average", OutlierPercentage: 3));

        history.Add(Run(10));
        history.Add(Run(12.5));
        var outcome = history.Add(Run(10.05));

        Assert.Null(outcome.AggregatedRuns);
        var flagged = history.Snapshot().Runs;
        Assert.True(flagged[1].Outlier);
        Assert.False(flagged[0].Outlier);

        // The deviation is the analysis' own quantity: beyond the percentage exactly where flagged.
        Assert.All(flagged, run => Assert.Equal(run.Outlier, Math.Abs(run.DeviationPercent!.Value) > 3));

        // The next run drops the outlier and takes its place; the history is complete again.
        Assert.Equal(3, history.NextIndex());
        var replaced = history.Add(Run(9.95));

        Assert.Equal(3, replaced.Index);
        Assert.NotNull(replaced.AggregatedRuns);
        Assert.All(history.Snapshot().Runs, run => Assert.False(run.Outlier));
    }

    [Fact]
    public void Ignored_outliers_are_aggregated_anyway()
    {
        var (history, _) = Create(new CaptureSettingsPatch(Aggregate: true, OutlierHandling: "ignore", RelatedMetric: "average"));

        history.Add(Run(10));
        history.Add(Run(14));
        var outcome = history.Add(Run(10));

        Assert.NotNull(outcome.AggregatedRuns);
        Assert.True(history.Snapshot().Runs[1].Outlier);
    }

    [Fact]
    public void A_full_history_without_aggregation_starts_over()
    {
        var (history, _) = Create(new CaptureSettingsPatch(HistoryRuns: 2));

        history.Add(Run(10));
        history.Add(Run(10));

        Assert.Equal(1, history.Add(Run(10)).Index);
        Assert.Single(history.Snapshot().Runs);
    }

    [Fact]
    public void Changing_the_number_of_runs_empties_the_history()
    {
        var (history, settings) = Create();

        history.Add(Run(10));
        settings.Set(new CaptureSettingsPatch(HistoryRuns: 5));

        Assert.Equal(0, history.Count);
        Assert.Equal(5, history.Snapshot().Slots);
    }

    [Fact]
    public void With_the_history_off_nothing_is_kept()
    {
        var (history, _) = Create(new CaptureSettingsPatch(UseRunHistory: false));

        Assert.Equal(0, history.Add(Run(10)).Index);
        Assert.Empty(history.Snapshot().Runs);
    }

    [Fact]
    public void The_second_metric_is_the_P1_of_the_run()
    {
        var (history, _) = Create();

        history.Add(Run(10, frames: 1000, spikeMs: 40));

        var run = Assert.Single(history.Snapshot().Runs);
        Assert.Equal("p1", history.Snapshot().SecondMetric);
        Assert.Equal(25, run.Second, 1);
    }
}
