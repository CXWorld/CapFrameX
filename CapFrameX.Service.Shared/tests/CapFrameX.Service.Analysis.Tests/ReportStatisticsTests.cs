using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Records;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Analysis.Tests;

/// <summary>
/// A report row's frame statistics must be the numbers CapFrameX 1.x's report shows.
/// </summary>
/// <remarks>
/// The expected values are computed the way <c>ReportViewModel.GetReportInfoFromRecordInfo</c>
/// computes them, written out here line for line (<see cref="Desktop"/>) rather than through the
/// class under test: the same provider, 1.x's sequences, 1.x's rounding. Where 1.x wrote 0 or
/// <c>NaN</c> for a value the capture cannot give, the service gives nothing, and the tests say so.
/// </remarks>
public sealed class ReportStatisticsTests
{
    private static readonly AnalysisSettings Settings = new();

    public static TheoryData<EMetric> FrameRateMetrics()
    {
        var data = new TheoryData<EMetric>();

        foreach (var metric in ReportStatistics.FrameRateMetrics)
        {
            data.Add(metric);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(FrameRateMetrics))]
    public void A_frame_rate_column_is_the_desktop_report_value(EMetric metric)
    {
        var session = Captures.Of(Captures.Run(AnalysisServiceTests.Uneven()));

        Assert.Equal(Desktop.FrameRate(session, metric), new ReportStatistics(Settings).Describe(session).FrameRates[metric]);
    }

    [Theory]
    [MemberData(nameof(FrameRateMetrics))]
    public void Several_runs_are_one_sequence_and_a_zero_or_missing_frame_time_is_left_out(EMetric metric)
    {
        // 1.x reads a capture's runs as one sequence of positive, finite frame times; a run that
        // starts with a frame time of zero, as recorded runs do, keeps that frame out.
        var first = AnalysisServiceTests.Uneven(300);
        first[0] = 0;
        var second = AnalysisServiceTests.Uneven(400);
        second[17] = double.NaN;
        var session = Captures.Of(Captures.Run(first), Captures.Run(second, startSeconds: 7));

        var described = new ReportStatistics(Settings).Describe(session);

        Assert.Equal(Desktop.FrameRate(session, metric), described.FrameRates[metric]);
        Assert.Equal(698, described.Frames);
    }

    [Fact]
    public void The_report_removes_no_outliers_whatever_the_analysis_is_set_to()
    {
        // 1.x's report takes every frame; its analysis takes the outlier method. The two differ, in
        // 1.x as here, and the report has to stay 1.x's report.
        var frametimes = AnalysisServiceTests.Uneven();
        frametimes[100] = 400;
        var session = Captures.Of(Captures.Run(frametimes));
        var analysed = new AnalysisService(Settings)
            .Analyze(session, new AnalysisRequest { Metrics = [EMetric.Min], OutlierMethod = ERemoveOutlierMethod.DeciPercentile })
            .Metrics
            .Single()
            .Value;

        var reported = new ReportStatistics(Settings).Describe(session).FrameRates[EMetric.Min];

        Assert.Equal(Desktop.FrameRate(session, EMetric.Min), reported);
        Assert.NotEqual(analysed, reported);
    }

    [Fact]
    public void Rounding_follows_the_configured_digits()
    {
        var session = Captures.Of(Captures.Run(AnalysisServiceTests.Uneven()));
        var settings = new AnalysisSettings { FpsValuesRoundingDigits = 3 };

        var average = new ReportStatistics(settings).Describe(session).FrameRates[EMetric.Average];

        Assert.Equal(Desktop.FrameRate(session, EMetric.Average, settings), average);
        Assert.NotEqual(average, Math.Round(average!.Value, 1));
    }

    [Fact]
    public void The_animation_error_is_the_desktop_report_value_of_its_magnitude()
    {
        var frametimes = AnalysisServiceTests.Uneven();
        var run = Captures.Run(frametimes);
        var random = new Random(4);
        run.CaptureData.AnimationError = [.. frametimes.Select(_ => random.NextDouble() * 6 - 3)];
        run.CaptureData.AnimationError[5] = double.NaN;
        var session = Captures.Of(run);

        var described = new ReportStatistics(Settings).Describe(session);

        Assert.Equal(Desktop.AnimationErrorP99(session), described.AnimationErrorP99);
        Assert.Equal(Desktop.AnimationErrorAverage(session), described.AnimationErrorAverage);
    }

    [Fact]
    public void A_capture_without_an_animation_error_has_none_where_the_desktop_wrote_nan()
    {
        var session = Captures.Of(Captures.Run(AnalysisServiceTests.Uneven()));

        var described = new ReportStatistics(Settings).Describe(session);

        Assert.True(double.IsNaN(Desktop.AnimationErrorP99(session)));
        Assert.Null(described.AnimationErrorP99);
        Assert.Null(described.AnimationErrorAverage);
    }

    [Fact]
    public void The_gpu_busy_columns_are_the_desktop_report_values()
    {
        var frametimes = AnalysisServiceTests.Uneven();
        var session = Captures.Of(Captures.Run(frametimes, gpuActive: [.. frametimes.Select(time => time * 0.82)]));

        var described = new ReportStatistics(Settings).Describe(session);

        Assert.Equal(Desktop.GpuBusyAverage(session), described.GpuBusyAverage);
        Assert.Equal(Desktop.GpuBusyDeviation(session), described.GpuBusyDeviation);
        Assert.Equal(18.0, described.GpuBusyDeviation);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_capture_without_gpu_busy_times_has_no_gpu_busy_columns(bool zeros)
    {
        // Zeros are what the format has where nobody measured them, as on Linux.
        var frametimes = AnalysisServiceTests.Uneven();
        var described = new ReportStatistics(Settings).Describe(Captures.Of(Captures.Run(frametimes, gpuActive: zeros ? new double[frametimes.Count()] : null)));

        Assert.Null(described.GpuBusyAverage);
        Assert.Null(described.GpuBusyDeviation);
    }

    [Fact]
    public void The_duration_is_when_the_last_frame_started_to_two_places()
    {
        var session = Captures.Of(Captures.Run(Captures.Steady(120, 16.6)), Captures.Run(Captures.Steady(60, 16.6), startSeconds: 3));

        var described = new ReportStatistics(Settings).Describe(session);

        Assert.Equal(Math.Round(session.Runs[1].CaptureData.TimeInSeconds[^1], 2), described.DurationSeconds);
        Assert.Equal(3.98, described.DurationSeconds);
    }

    [Fact]
    public void Frames_per_ten_watts_are_the_desktop_report_values_and_nothing_without_power()
    {
        var session = Captures.Of(Captures.Run(AnalysisServiceTests.Uneven()));
        var statistics = new ReportStatistics(Settings);

        var described = statistics.Describe(session, cpuWatts: 118.4, gpuWatts: 412.3);
        var without = statistics.Describe(session);

        Assert.Equal(Desktop.PerTenWatts(session, EMetric.CpuFpsPerWatt, 118.4), described.CpuFpsPerTenWatts);
        Assert.Equal(Desktop.PerTenWatts(session, EMetric.GpuFpsPerWatt, 412.3), described.GpuFpsPerTenWatts);
        Assert.Equal(0d, Desktop.PerTenWatts(session, EMetric.CpuFpsPerWatt, 0));
        Assert.Null(without.CpuFpsPerTenWatts);
        Assert.Null(without.GpuFpsPerTenWatts);
    }

    [Fact]
    public void The_pmd_average_is_the_desktop_report_value_over_every_run_that_has_readings()
    {
        var first = Captures.Run(Captures.Steady());
        var second = Captures.Run(Captures.Steady(), startSeconds: 2);
        var third = Captures.Run(Captures.Steady(), startSeconds: 4);
        first.PmdCpuPower = [101.3f, 99.8f, 104.06f];
        third.PmdCpuPower = [97.55f, 98.1f];
        first.PmdGpuPower = [];
        var session = Captures.Of(first, second, third);

        var expected = Math.Round(new[] { first, third }.SelectMany(run => run.PmdCpuPower).Average(), 1);

        Assert.Equal(expected, ReportStatistics.PmdAverage(session, gpu: false));
        Assert.Null(ReportStatistics.PmdAverage(session, gpu: true));
    }

    [Fact]
    public void The_app_latency_is_the_desktop_report_value_and_nothing_without_display_times()
    {
        var frametimes = Captures.Steady(240, 8.3);
        var run = Captures.Run(frametimes);
        run.CaptureData.Dropped = new bool[frametimes.Length];
        run.CaptureData.MsUntilDisplayed = [.. frametimes.Select((_, index) => 9 + index % 5)];
        run.CaptureData.MsInPresentAPI = [.. frametimes.Select(_ => 0.4)];
        var session = Captures.Of(run);

        Assert.Equal(Desktop.AppLatency(session), new ReportStatistics(Settings).Describe(session).AppLatency);
        Assert.Null(new ReportStatistics(Settings).Describe(Captures.Of(Captures.Run(frametimes))).AppLatency);
    }

    [RequiresRealCapturesFact]
    public void Every_capture_in_the_folder_gives_the_desktop_report_row()
    {
        // Recorded captures carry what hand-built ones do not: dropped frames, several runs, a first
        // frame time of zero, columns of different lengths.
        var reader = new RecordFileReader();
        var statistics = new ReportStatistics(Settings);
        var checkedFiles = 0;

        foreach (var path in CaptureFolder.Records())
        {
            var read = reader.Parse(File.ReadAllText(path), path);

            if (read.Session is not { } session || ReportStatistics.Frametimes(session).Count == 0)
            {
                continue;
            }

            var described = statistics.Describe(session);

            foreach (var metric in ReportStatistics.FrameRateMetrics)
            {
                Assert.Equal(Desktop.FrameRate(session, metric), described.FrameRates[metric]);
            }

            Assert.Equal(Desktop.Frames(session), described.Frames);
            Assert.Equal(Desktop.Duration(session), described.DurationSeconds);
            Assert.Equal(Missing(Desktop.AnimationErrorP99(session)), described.AnimationErrorP99);
            Assert.Equal(Missing(Desktop.AnimationErrorAverage(session)), described.AnimationErrorAverage);
            Assert.Equal(Missing(Desktop.GpuBusyAverage(session)), described.GpuBusyAverage);
            Assert.Equal(Missing(Desktop.GpuBusyDeviation(session)), described.GpuBusyDeviation);

            checkedFiles++;
        }

        Assert.True(checkedFiles > 0, $"No usable capture under '{CaptureFolder.Path}'.");
    }

    /// <summary>What 1.x wrote as <c>NaN</c> is, here, nothing.</summary>
    private static double? Missing(double value) => double.IsFinite(value) ? value : null;

    /// <summary>1.x's <c>ReportViewModel.GetReportInfoFromRecordInfo</c>, as it reads.</summary>
    private static class Desktop
    {
        private static List<double> FrameTimes(ISession session) =>
            session.Runs.SelectMany(r => r.CaptureData.MsBetweenPresents)
                .Where(time => time > 0 && !double.IsNaN(time) && !double.IsInfinity(time))
                .ToList();

        public static double FrameRate(ISession session, EMetric metric, AnalysisSettings? settings = null) =>
            new FrametimeStatisticProvider(settings ?? Settings).GetFpsMetricValue(FrameTimes(session), metric);

        public static int Frames(ISession session) => FrameTimes(session).Count;

        public static double Duration(ISession session) =>
            Math.Round(session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).Last(), 2);

        private static List<double> AnimationErrors(ISession session) =>
            session.Runs
                .Where(run => run.CaptureData.AnimationError is { Length: > 0 })
                .SelectMany(run => run.CaptureData.AnimationError)
                .Where(animationError => !double.IsNaN(animationError))
                .Select(Math.Abs)
                .ToList();

        public static double AnimationErrorP99(ISession session)
        {
            var sequence = AnimationErrors(session);

            return sequence.Any()
                ? Math.Round(new FrametimeStatisticProvider(Settings).GetPQuantileSequence(sequence, 0.99),
                    Settings.FpsValuesRoundingDigits, MidpointRounding.AwayFromZero)
                : double.NaN;
        }

        public static double AnimationErrorAverage(ISession session)
        {
            var sequence = AnimationErrors(session);

            return sequence.Any()
                ? Math.Round(sequence.Average(), Settings.FpsValuesRoundingDigits, MidpointRounding.AwayFromZero)
                : double.NaN;
        }

        public static double GpuBusyAverage(ISession session)
        {
            var gpuActiveTimes = session.Runs.SelectMany(r => r.CaptureData.GpuActive).ToList();

            return Math.Round(1000 / new FrametimeStatisticProvider(Settings).GetFpsMetricValue(gpuActiveTimes, EMetric.GpuActiveAverage), 1);
        }

        public static double GpuBusyDeviation(ISession session)
        {
            var gpuActiveTimes = session.Runs.SelectMany(r => r.CaptureData.GpuActive).ToList();
            var frameTimes = FrameTimes(session);

            return gpuActiveTimes.Any()
                ? Math.Round(Math.Abs(gpuActiveTimes.Average() - frameTimes.Average()) / frameTimes.Average() * 100, 1)
                : double.NaN;
        }

        public static double PerTenWatts(ISession session, EMetric metric, double watts) =>
            new FrametimeStatisticProvider(Settings).GetPhysicalMetricValue(FrameTimes(session), metric, watts);

        public static double AppLatency(ISession session)
        {
            var inputLagTimes = session.CalculateInputLagTimes(EInputLagType.Expected).Where(t => !double.IsNaN(t));

            return inputLagTimes.Any() ? Math.Round(inputLagTimes.Average(), 1) : 0;
        }
    }
}
