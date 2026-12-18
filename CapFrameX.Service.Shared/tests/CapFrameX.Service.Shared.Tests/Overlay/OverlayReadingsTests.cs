using System.Text.Json.Nodes;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>The values of a refresh: the latest readings, the means, and the numbers about the frames.</summary>
public sealed class OverlayReadingsTests
{
    private const long Second = 1000;

    private static readonly SensorDescriptor Load = new("load", "CPU Total", "CPU", "%", WellKnownMetrics.CpuLoad)
    {
        HardwareKind = SensorHardwareKinds.Cpu,
        Type = "load",
    };

    private static OverlayReadings Readings(params string[] keys) =>
        new(OverlayBinding.Create(keys, [Load], (FrameMetrics)~0, null), Second);

    private static SensorReadings Read(long at, double? value) =>
        new(at, DateTimeOffset.UnixEpoch, [new SensorSample("load", value, DateTimeOffset.UnixEpoch), new SensorSample("other", 5, DateTimeOffset.UnixEpoch)]);

    private static JsonObject Values(OverlayReadings readings, long now, Func<string, object?>? session = null) =>
        JsonNode.Parse(readings.Compose(new Dictionary<string, double> { ["fps"] = 143.92 }, session ?? (_ => null), now))!.AsObject();

    [Fact]
    public void Every_key_with_a_value_is_there_and_the_others_are_not()
    {
        var readings = Readings("cpuLoad", "fps", "fpsP1", "cpuNameShort", "captureTimer", "captureStatus", "processName", "gpuLoad");

        readings.Take(Read(0, 41.23456));

        var values = Values(readings, 0, key => key switch { "captureTimer" => -3d, "captureStatus" => "Grün", _ => null });

        Assert.Equal(
            ["captureStatus", "captureTimer", "cpuLoad", "cpuNameShort", "fps"],
            values.Select(value => value.Key).Order(StringComparer.Ordinal));
        Assert.Equal(41.235, (double)values["cpuLoad"]!);
        Assert.Equal(143.92, (double)values["fps"]!);
        Assert.Equal(-3, (double)values["captureTimer"]!);
        Assert.Equal("Grün", (string)values["captureStatus"]!);
        Assert.Equal("CPU", (string)values["cpuNameShort"]!);
    }

    /// <summary>The layer looks a value up by the key the design has, so that is the one it gets.</summary>
    [Fact]
    public void A_key_1x_saved_gets_its_value_under_its_own_name()
    {
        var readings = Readings("metric/OnlineAverage", "metric/CaptureTimer", "metric/CustomCPUShort", "sensor:CPU%2Fload%2FCPU%20Total");

        readings.Take(Read(0, 41));

        var values = Values(readings, 0, key => key == "captureTimer" ? 12d : null);

        Assert.Equal(143.92, (double)values["metric/OnlineAverage"]!);
        Assert.Equal(12, (double)values["metric/CaptureTimer"]!);
        Assert.Equal("CPU", (string)values["metric/CustomCPUShort"]!);
        Assert.Equal(41, (double)values["sensor:CPU%2Fload%2FCPU%20Total"]!);
        Assert.Equal(4, values.Count);
    }

    [Fact]
    public void A_sensor_that_fails_has_no_value_rather_than_its_last_one()
    {
        var readings = Readings("cpuLoad");

        readings.Take(Read(0, 41));
        readings.Take(Read(Second, null));
        Assert.Empty(Values(readings, Second));

        readings.Take(Read(2 * Second, double.NaN));
        Assert.Empty(Values(readings, 2 * Second));
    }

    [Fact]
    public void An_average_runs_over_its_own_seconds()
    {
        var readings = Readings("avg:2:cpuLoad", "avg:10:cpuLoad");

        for (var second = 0; second <= 4; second++)
        {
            readings.Take(Read(second * Second, second * 10));
        }

        var values = Values(readings, 4 * Second);

        Assert.Equal(30, (double)values["avg:2:cpuLoad"]!);
        Assert.Equal(20, (double)values["avg:10:cpuLoad"]!);

        // Nothing was read for a while: the short mean has nothing left to say.
        Assert.Equal(["avg:10:cpuLoad"], Values(readings, 8 * Second).Select(value => value.Key));
        Assert.Empty(Values(readings, 20 * Second));
    }

    [Fact]
    public void The_frames_of_the_target_make_the_numbers_of_1x()
    {
        var frames = new OverlayFrameMetrics(new AnalysisSettings());

        Assert.Empty(frames.Snapshot());

        for (var index = 1; index <= 300; index++)
        {
            frames.Add(new FrameSample
            {
                ProcessId = 1,
                TimeInSeconds = index * 0.01,
                MsBetweenPresents = 10,
                MsCpuBusy = index % 2 == 0 ? 4 : 6,
                MsAnimationError = index % 2 == 0 ? 0.5 : -0.5,
            });
        }

        var values = frames.Snapshot();

        Assert.Equal(100, values["fps"], 1);
        Assert.Equal(100, values["fpsCurrent"], 1);
        Assert.Equal(100, values["fps1pctLow"], 1);
        Assert.Equal(10, values["frametime"], 2);
        Assert.Equal(10, values["frametimeCurrent"], 2);
        Assert.Equal(5, values["cpuActiveTime"], 2);
        Assert.Equal(0.5, values["animationError"], 2);
        Assert.DoesNotContain("gpuActiveTime", values.Keys);

        // Another game starts from nothing.
        frames.Add(new FrameSample { ProcessId = 2, TimeInSeconds = 3.1, MsBetweenPresents = 20 });
        Assert.DoesNotContain("cpuActiveTime", frames.Snapshot().Keys);
        frames.Reset();
        Assert.Empty(frames.Snapshot());
    }
}
