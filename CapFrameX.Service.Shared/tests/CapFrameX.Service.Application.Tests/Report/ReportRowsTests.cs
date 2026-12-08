using CapFrameX.Data.Session.Classes;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Report;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Application.Tests.Report;

/// <summary>What a row says: the record's description, its frame statistics and its sensors.</summary>
public sealed class ReportRowsTests
{
    private static readonly ReportStatistics Statistics = new(new AnalysisSettings());

    [Fact]
    public void The_description_is_what_the_record_list_says_and_the_memory_what_the_capture_names()
    {
        var record = Summary();

        var row = ReportRows.Row(record, Capture(), sensors: null, Statistics, usePmdValues: false);

        Assert.Equal(record.Id, row.Id);
        Assert.Null(row.Error);
        Assert.Equal("Cyberpunk 2077", row.Values[ReportColumns.Game]);
        Assert.Equal("2026-10-26T20:18:00.0000000+00:00", row.Values[ReportColumns.Date]);
        Assert.Equal(row.Values[ReportColumns.Date], row.Values[ReportColumns.Time]);
        Assert.Equal("Core Ultra 9 285K", row.Values[ReportColumns.Cpu]);
        Assert.Equal("GeForce RTX 5090", row.Values[ReportColumns.Gpu]);
        Assert.Equal("32 GB DDR5-6400", row.Values[ReportColumns.Ram]);
        Assert.Equal("8P + 16E", row.Values[ReportColumns.Comment]);
    }

    [Fact]
    public void Every_frame_rate_column_is_filled_from_the_report_statistics()
    {
        var session = Capture();

        var row = ReportRows.Row(Summary(), session, sensors: null, Statistics, usePmdValues: false);
        var expected = Statistics.Describe(session);

        Assert.Equal(expected.Frames, row.Values[ReportColumns.Frames]);
        Assert.Equal(expected.DurationSeconds, row.Values[ReportColumns.Duration]);

        foreach (var metric in ReportStatistics.FrameRateMetrics)
        {
            Assert.Equal(expected.FrameRates[metric], row.Values[MetricCatalog.Key(metric)]);
        }
    }

    [Fact]
    public void Without_sensor_data_the_sensor_and_power_columns_are_empty_not_zero()
    {
        var row = ReportRows.Row(Summary(), Capture(), sensors: null, Statistics, usePmdValues: false);

        foreach (var column in new[]
        {
            ReportColumns.CpuPower, ReportColumns.GpuPower, ReportColumns.CpuFpsPerTenWatts, ReportColumns.GpuFpsPerTenWatts,
            ReportColumns.CpuMaxThreadLoad, ReportColumns.CpuClock, ReportColumns.GpuTemperature, ReportColumns.GpuTbpSim,
        })
        {
            Assert.Null(row.Values[column]);
        }
    }

    [Fact]
    public void Frames_per_watt_are_made_of_the_sensor_power_or_with_pmd_values_of_the_device()
    {
        var session = Capture();
        session.Runs[0].PmdCpuPower = [90f, 92f, 94f];
        session.Runs[0].PmdGpuPower = [300f, 310f];
        var sensors = new RecordSensorsResponse(Guid.NewGuid(), 1,
        [
            new RecordSensorDeviceDto("/intelcpu/0", "Core Ultra 9 285K", "cpu",
                [new RecordSensorStatisticsDto("/intelcpu/0/power/0", "CPU Package", "power", "W", 110, 118.4, 126, 240)]),
            new RecordSensorDeviceDto("/gpu-nvidia/0", "GeForce RTX 5090", "gpu",
                [new RecordSensorStatisticsDto("/gpu-nvidia/0/power/0", "GPU Power", "power", "W", 400, 412.3, 420, 240)]),
        ]);

        var fromSensors = ReportRows.Row(Summary(), session, sensors, Statistics, usePmdValues: false);
        var fromDevice = ReportRows.Row(Summary(), session, sensors, Statistics, usePmdValues: true);

        Assert.Equal(118.4, fromSensors.Values[ReportColumns.CpuPower]);
        Assert.Equal(412.3, fromSensors.Values[ReportColumns.GpuPower]);
        Assert.Equal(Statistics.Describe(session, 118.4, 412.3).CpuFpsPerTenWatts, fromSensors.Values[ReportColumns.CpuFpsPerTenWatts]);

        Assert.Equal(92.0, fromDevice.Values[ReportColumns.CpuPower]);
        Assert.Equal(305.0, fromDevice.Values[ReportColumns.GpuPower]);
        Assert.Equal(Statistics.Describe(session, 92, 305).GpuFpsPerTenWatts, fromDevice.Values[ReportColumns.GpuFpsPerTenWatts]);
    }

    [Fact]
    public void Pmd_values_a_capture_does_not_have_leave_the_power_empty()
    {
        var row = ReportRows.Row(Summary(), Capture(), sensors: null, Statistics, usePmdValues: true);

        Assert.Null(row.Values[ReportColumns.CpuPower]);
        Assert.Null(row.Values[ReportColumns.CpuFpsPerTenWatts]);
    }

    [Fact]
    public void A_row_that_could_not_be_read_keeps_its_description_and_says_why()
    {
        var row = ReportRows.Failed(Guid.NewGuid(), Summary(), "The file is gone.");

        Assert.Equal("The file is gone.", row.Error);
        Assert.Equal("Cyberpunk 2077", row.Values[ReportColumns.Game]);
        Assert.False(row.Values.ContainsKey("average"));
    }

    private static RecordSummaryDto Summary() => new(
        Id: Guid.NewGuid(),
        Name: "Cyberpunk 2077",
        GameName: "Cyberpunk 2077",
        ProcessName: "Cyberpunk2077",
        CreatedAt: new DateTimeOffset(2026, 10, 26, 20, 18, 0, TimeSpan.Zero),
        DurationSeconds: 60,
        RunCount: 1,
        FrameCount: 600,
        Sparkline: [],
        Processor: " \"Core Ultra 9 285K\"",
        Gpu: "GeForce RTX 5090",
        HasPcLatency: false,
        HasDisplayChange: false,
        AverageFps: 104.8,
        P1Fps: 77.8,
        P99Fps: 140.2,
        Comment: "8P + 16E");

    private static ISession Capture()
    {
        var random = new Random(26);
        var frametimes = Enumerable.Range(0, 600).Select(_ => 8 + random.NextDouble() * 4).ToArray();
        var elapsed = 0d;

        return new Session
        {
            Hash = "0123456789abcdef",
            Info = new SessionInfo { Id = Guid.NewGuid(), GameName = "Cyberpunk 2077", SystemRam = "32 GB DDR5-6400" },
            Runs =
            [
                new SessionRun
                {
                    PresentMonRuntime = "DXGI",
                    SampleTime = 6,
                    CaptureData = new SessionCaptureData(frametimes.Length)
                    {
                        MsBetweenPresents = frametimes,
                        TimeInSeconds = [.. frametimes.Select(time => (elapsed += time) / 1000)],
                        AnimationError = [],
                    },
                },
            ],
        };
    }
}
