using CapFrameX.Data.Session.Classes;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;
using Newtonsoft.Json;

namespace CapFrameX.Service.Shared.Tests.Telemetry;

/// <summary>
/// The reads of a capture as the sensor data of its run: on the run's time line, and in the form
/// CapFrameX 1.x reads.
/// </summary>
public sealed class CaptureSensorDataTests
{
    private static SensorDescriptor Sensor(string hardwareId, string hardwareName, string kind, string type, int index, string name) =>
        new($"{hardwareId}/{type}/{index}", name, hardwareName, string.Empty)
        {
            HardwareId = hardwareId,
            HardwareKind = kind,
            Type = type,
            LoggedByDefault = true,
        };

    private static readonly SensorDescriptor CpuLoad = Sensor("/intelcpu/0", "Core i5-12600HX", SensorHardwareKinds.Cpu, "load", 0, "CPU Total");
    private static readonly SensorDescriptor CpuPower = Sensor("/intelcpu/0", "Core i5-12600HX", SensorHardwareKinds.Cpu, "power", 0, "CPU Package");
    private static readonly SensorDescriptor IntelLoad = Sensor("/gpu-intel/0", "UHD Graphics 770", SensorHardwareKinds.Gpu, "load", 0, "GPU Core");
    private static readonly SensorDescriptor IntelClock = Sensor("/gpu-intel/0", "UHD Graphics 770", SensorHardwareKinds.Gpu, "clock", 0, "GPU Core");
    private static readonly SensorDescriptor NvidiaLoad = Sensor("/gpu-nvidia/0", "RTX A2000", SensorHardwareKinds.Gpu, "load", 0, "GPU Core");
    private static readonly SensorDescriptor NvidiaPower = Sensor("/gpu-nvidia/0", "RTX A2000", SensorHardwareKinds.Gpu, "power", 0, "GPU Power");
    private static readonly SensorDescriptor NvidiaVram = Sensor("/gpu-nvidia/0", "RTX A2000", SensorHardwareKinds.Gpu, "data", 0, "GPU Memory Dedicated");
    private static readonly SensorDescriptor Ram = Sensor("/ram", "Memory", SensorHardwareKinds.Memory, "data", 0, "RAM Used");

    private static CaptureSensorData.Tick Tick(double seconds, params double[] values) => new(seconds, values);

    [Fact]
    public void A_read_counts_from_the_runs_first_frame_and_only_between_its_first_and_its_last()
    {
        // The run's first frame started at 100.0 on the frames' clock and its last one 1.0 s later.
        var data = CaptureSensorData.Build(
            [CpuLoad],
            [Tick(99.9, 10), Tick(100.15, 20), Tick(100.4, 30), Tick(100.65, 40), Tick(100.9, 50), Tick(101.15, 60)],
            new CaptureSensorWindow(100, 1))!;

        Assert.Equal(new double[] { 0.15, 0.4, 0.65, 0.9 }, data.MeasureTime.Values);
        Assert.Equal(new double[] { 20d, 30, 40, 50 }, data[CpuLoad.Id].Values);

        // The first interval is the time since the first frame, so the intervals add up to the last
        // read's time: what chaining the runs of an aggregated record relies on.
        Assert.Equal(new double[] { 0.15, 0.25, 0.25, 0.25 }, data.BetweenMeasureTime.Values);
    }

    [Fact]
    public void A_read_at_the_first_and_at_the_last_frame_belongs_to_the_run()
    {
        var data = CaptureSensorData.Build([CpuLoad], [Tick(5, 1), Tick(7, 2)], new CaptureSensorWindow(5, 2))!;

        Assert.Equal(new double[] { 0d, 2 }, data.MeasureTime.Values);
    }

    [Fact]
    public void Without_a_read_inside_the_run_there_is_no_sensor_data()
    {
        Assert.Null(CaptureSensorData.Build([CpuLoad], [Tick(4.9, 1), Tick(7.1, 2)], new CaptureSensorWindow(5, 2)));
        Assert.Null(CaptureSensorData.Build([CpuLoad], [], new CaptureSensorWindow(5, 2)));
    }

    [Fact]
    public void A_sensor_is_stored_as_1x_stores_it()
    {
        var data = CaptureSensorData.Build(
            [CpuLoad, NvidiaVram],
            [Tick(0.25, 12.34567, 1.5)],
            new CaptureSensorWindow(0, 1))!;

        var load = data["/intelcpu/0/load/0"];
        Assert.Equal(("CPU Total", "Load", "Core i5-12600HX/load/CPU Total"), (load.Name, load.Type, load.StableIdentifier));
        Assert.Equal(new double[] { 12.3457 }, load.Values);

        var vram = data["/gpu-nvidia/0/data/0"];
        Assert.Equal(("GPU Memory Dedicated", "Data", "RTX A2000/data/GPU Memory Dedicated"), (vram.Name, vram.Type, vram.StableIdentifier));

        // The two time series first, as 1.x writes them, and typed so that they count as no sensor.
        Assert.Equal(new string[] { "MeasureTime", "BetweenMeasureTime", "/intelcpu/0/load/0", "/gpu-nvidia/0/data/0" }, data.Keys);
        Assert.Equal("Time", data.MeasureTime.Type);
    }

    [Theory]
    [InlineData("load", "Load")]
    [InlineData("temperature", "Temperature")]
    [InlineData("smalldata", "SmallData")]
    [InlineData("timespan", "TimeSpan")]
    [InlineData("datarate", "DataRate")]
    [InlineData("Factor", "Factor")]
    [InlineData("something", "Something")]
    [InlineData("", "")]
    public void A_type_is_spelled_as_LibreHardwareMonitor_spells_it(string type, string stored)
    {
        Assert.Equal(stored, CaptureSensorData.TypeName(type));
    }

    [Fact]
    public void A_read_at_which_a_sensor_gave_nothing_holds_no_number_and_a_sensor_that_never_did_is_left_out()
    {
        var data = CaptureSensorData.Build(
            [CpuLoad, CpuPower, NvidiaLoad],
            [
                Tick(0.25, double.NaN, 15, double.NaN),
                Tick(0.5, 20, double.PositiveInfinity, double.NaN),
                Tick(0.75, 30, 17, double.NaN),
            ],
            new CaptureSensorWindow(0, 1))!;

        // The load has its first value with the second read; every series keeps the length of the times.
        Assert.Equal(new double[] { double.NaN, 20, 30 }, data[CpuLoad.Id].Values);
        Assert.Equal(new double[] { 15, double.NaN, 17 }, data[CpuPower.Id].Values);

        // The sleeping card gave nothing at all: it is no sensor of this capture.
        Assert.False(data.ContainsKey(NvidiaLoad.Id));
    }

    [Fact]
    public void The_card_that_did_the_work_comes_first_of_the_GPUs()
    {
        // A notebook: the catalogue lists the integrated GPU first, the game ran on the card.
        var data = CaptureSensorData.Build(
            [CpuLoad, IntelLoad, IntelClock, NvidiaLoad, NvidiaPower, Ram],
            [Tick(0.25, 8, 4, 600, 95, 27, 11), Tick(0.5, 9, 6, 650, 93, 26, 11)],
            new CaptureSensorWindow(0, 1))!;

        Assert.Equal(
            new[] { CpuLoad.Id, NvidiaLoad.Id, NvidiaPower.Id, IntelLoad.Id, IntelClock.Id, Ram.Id },
            data.Keys.Skip(2));

        // Which is what 1.x reads a capture's GPU by: the first sensor of that name.
        Assert.Equal(new[] { 95, 93 }, data.GpuUsage);
        Assert.Equal(new[] { 27, 26 }, data.GpuPower);
        Assert.Equal(new[] { 8, 9 }, data.CpuUsage);
    }

    [Fact]
    public void GPUs_keep_the_catalogues_order_where_the_load_does_not_tell_them_apart()
    {
        // No load logged for either: nothing says which one worked.
        var data = CaptureSensorData.Build(
            [IntelClock, NvidiaPower],
            [Tick(0.25, 600, 27)],
            new CaptureSensorWindow(0, 1))!;

        Assert.Equal(new string[] { IntelClock.Id, NvidiaPower.Id }, data.Keys.Skip(2));

        // A card whose load was not read stays behind the one whose load was.
        var logged = CaptureSensorData.Build(
            [IntelClock, NvidiaLoad],
            [Tick(0.25, 600, 1)],
            new CaptureSensorWindow(0, 1))!;

        Assert.Equal(new string[] { NvidiaLoad.Id, IntelClock.Id }, logged.Keys.Skip(2));
    }

    [Fact]
    public void A_run_with_its_sensors_survives_the_record_format()
    {
        var run = new SessionRun
        {
            SensorData2 = CaptureSensorData.Build(
                [CpuLoad, CpuPower],
                [Tick(0.25, double.NaN, 15.5), Tick(0.5, 20, 16.25)],
                new CaptureSensorWindow(0, 1)),
        };

        var read = JsonConvert.DeserializeObject<SessionRun>(JsonConvert.SerializeObject(run))!.SensorData2;

        Assert.Equal(new double[] { 0.25, 0.5 }, read.MeasureTime.Values);
        Assert.Equal(new double[] { 0.25, 0.25 }, read.BetweenMeasureTime.Values);
        Assert.Equal(new double[] { double.NaN, 20 }, read[CpuLoad.Id].Values);
        Assert.Equal("Core i5-12600HX/power/CPU Package", read[CpuPower.Id].StableIdentifier);

        // 1.x's own view of it: the slot without a reading takes the one after it.
        Assert.Equal(new[] { 20, 20 }, read.CpuUsage);
        Assert.Equal(new[] { 16, 16 }, read.CpuPower);
    }
}
