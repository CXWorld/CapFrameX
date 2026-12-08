using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Capture;

/// <summary>The live numbers and the live topic of the stream.</summary>
public sealed class OnlineMetricsTests
{
    private static List<double> Frametimes(int count, int seed)
    {
        var random = new Random(seed);

        return [.. Enumerable.Range(0, count).Select(_ => 5 + random.NextDouble() * 10 + (random.NextDouble() < 0.01 ? 40 : 0))];
    }

    [Theory]
    [InlineData(EMetric.Average)]
    [InlineData(EMetric.P1)]
    [InlineData(EMetric.P0dot2)]
    [InlineData(EMetric.P0dot1)]
    [InlineData(EMetric.OnePercentLowAverage)]
    [InlineData(EMetric.ZerodotOnePercentLowAverage)]
    public void The_window_answers_what_the_statistics_provider_answers_to_the_bit(EMetric metric)
    {
        var settings = new AnalysisSettings();
        var provider = new FrametimeStatisticProvider(settings);

        foreach (var seed in new[] { 1, 2, 3 })
        {
            var frametimes = Frametimes(3000 + seed * 17, seed);
            var window = new OnlineFpsWindow();
            window.Load(frametimes);

            Assert.Equal(provider.GetFpsMetricValue(frametimes, metric), window.Get(metric, settings.FpsValuesRoundingDigits));
        }
    }

    [Fact]
    public void The_current_rate_is_the_mean_over_the_last_second()
    {
        var metrics = new OnlineMetrics(new AnalysisSettings());
        var time = 100.0;

        // 5 s at 100 fps, then 1 s at 50 fps.
        for (var i = 0; i < 500; i++)
        {
            metrics.Add(new FrameSample { ProcessId = 1, TimeInSeconds = time += 0.010, MsBetweenPresents = 10 });
        }

        for (var i = 0; i < 50; i++)
        {
            metrics.Add(new FrameSample { ProcessId = 1, TimeInSeconds = time += 0.020, MsBetweenPresents = 20 });
        }

        var snapshot = metrics.Snapshot();

        Assert.Equal(50, snapshot.Current);
        Assert.Equal(20, snapshot.FrameTime);
        Assert.Equal(550, snapshot.WindowFrames);
        Assert.Equal(Math.Round(550 * 1000 / 6000.0, 1), snapshot.Average);
    }

    [Fact]
    public void The_window_keeps_its_seconds_and_starts_over_for_another_process_or_after_a_gap()
    {
        var metrics = new OnlineMetrics(new AnalysisSettings(), windowSeconds: 2);
        var time = 0.0;

        for (var i = 0; i < 500; i++)
        {
            metrics.Add(new FrameSample { ProcessId = 1, TimeInSeconds = time += 0.010, MsBetweenPresents = 10 });
        }

        Assert.Equal(201, metrics.Snapshot().WindowFrames);

        metrics.Add(new FrameSample { ProcessId = 2, TimeInSeconds = time += 0.010, MsBetweenPresents = 10 });
        Assert.Equal(1, metrics.Snapshot().WindowFrames);

        metrics.Add(new FrameSample { ProcessId = 2, TimeInSeconds = time += 3, MsBetweenPresents = 10 });
        Assert.Equal(1, metrics.Snapshot().WindowFrames);
    }

    [Fact]
    public async Task A_live_subscription_keeps_the_frames_coming_and_sends_them_in_batches()
    {
        var clock = new FakeTimeProvider();
        using var demand = new DemandRegistry(clock, TimeSpan.FromSeconds(5));
        var source = new FakeFrameSource(clock);
        var catalog = new ProcessCatalog([], new Dictionary<string, string?>());
        var settings = new FakeCaptureSettings();
        await using var list = new CaptureProcessList(source, new CaptureIgnoreList(catalog), catalog, demand, clock);
        await using var capture = new CaptureOrchestrator(
            source, list, new RunHistory(new AnalysisSettings(), settings), settings, new RecordingWriter(), catalog, new RecordingEvents(), clock);
        var topic = new CaptureLiveTopic(capture, list, new AnalysisSettings(), clock);
        source.Processes.Add(new PresentingProcess(7, "Game"));

        Assert.Equal(0, source.WatchesStarted);

        var batches = new List<CaptureLiveBatchDto>();
        var subscription = topic.Subscribe(payload =>
        {
            lock (batches)
            {
                batches.Add((CaptureLiveBatchDto)payload);
            }
        });

        await Eventually.True(() => source.SubscriptionsOf(7).Count == 1, "the subscription did not bring the target's frames");

        var expected = capture.FramesReceived + 100;
        source.Present(7, 10, TimeSpan.FromSeconds(1));
        await Eventually.True(() => capture.FramesReceived >= expected);
        clock.Advance(TimeSpan.FromMilliseconds(100));

        await Eventually.True(() => { lock (batches) { return batches.Sum(b => b.Times.Length) == 100; } }, "the frames did not all arrive in batches");

        lock (batches)
        {
            Assert.All(batches, batch => Assert.Equal(7, batch.ProcessId));
            Assert.Equal(CaptureStates.Armed, batches[^1].State);
            Assert.Equal(100, batches[^1].Metrics.Current);
        }

        subscription.Dispose();
        clock.Advance(TimeSpan.FromSeconds(5));

        await Eventually.True(() => source.ActiveWatches == 0, "the frame source kept running after the last subscriber");
    }
}
