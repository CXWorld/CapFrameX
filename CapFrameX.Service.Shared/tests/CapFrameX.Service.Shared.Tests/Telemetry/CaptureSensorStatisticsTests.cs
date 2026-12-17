using CapFrameX.Data.Session.Classes;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Telemetry;

namespace CapFrameX.Service.Shared.Tests.Telemetry;

/// <summary>The sensor statistics of a recorded capture, worked out as CapFrameX 1.x reports them.</summary>
public sealed class CaptureSensorStatisticsTests
{
    private static SessionSensorData2 Sensors(params (string Id, string Name, string Type, double[] Values)[] sensors)
    {
        var data = new SessionSensorData2();

        foreach (var (id, name, type, values) in sensors)
        {
            var entry = new SessionSensorEntry(name, type);

            foreach (var value in values)
            {
                entry.Values.AddLast(value);
            }

            data.Add(id, entry);
        }

        return data;
    }

    private static Session Capture(params SessionSensorData2?[] runs) => new()
    {
        Info = new SessionInfo { Processor = "Core Ultra 9 285K", GPU = "GeForce RTX 5090", SystemRam = "32 GB DDR5-6400" },
        Runs = [.. runs.Select(data => (ISessionRun)new SessionRun { SensorData2 = data })],
    };

    [Fact]
    public void Every_run_counts_and_a_reading_that_is_not_a_number_does_not()
    {
        var capture = Capture(
            Sensors(("/gpu-nvidia/0/temperature/0", "GPU Core", "Temperature", [70, 72, double.NaN])),
            Sensors(("/gpu-nvidia/0/temperature/0", "GPU Core", "Temperature", [68, 74])));

        var device = Assert.Single(CaptureSensorStatistics.Describe(Guid.Empty, capture).Devices);
        var sensor = Assert.Single(device.Sensors);

        Assert.Equal(("/gpu-nvidia/0", "GeForce RTX 5090", "gpu"), (device.Id, device.Name, device.Kind));
        Assert.Equal(new RecordSensorStatisticsDto("/gpu-nvidia/0/temperature/0", "GPU Core", "temperature", "°C", 68, 71, 74, 4), sensor);
    }

    [Fact]
    public void A_sensor_only_some_runs_logged_is_left_out()
    {
        var capture = Capture(
            Sensors(("/intelcpu/0/load/0", "CPU Total", "Load", [10]), ("/intelcpu/0/power/0", "CPU Package", "Power", [50])),
            Sensors(("/intelcpu/0/load/0", "CPU Total", "Load", [20])));

        var sensors = CaptureSensorStatistics.Describe(Guid.Empty, capture).Devices.Single().Sensors;

        Assert.Equal(new[] { "/intelcpu/0/load/0" }, sensors.Select(sensor => sensor.Id));
    }

    [Fact]
    public void Values_are_rounded_as_1x_rounds_each_kind_of_reading()
    {
        var capture = Capture(Sensors(
            ("/intelcpu/0/power/0", "CPU Package", "Power", [100.04, 100.16]),
            ("/intelcpu/0/voltage/0", "CPU Core", "Voltage", [1.23456]),
            ("/ram/data/0", "RAM Used", "Data", [21.4567])));

        var response = CaptureSensorStatistics.Describe(Guid.Empty, capture);
        var cpu = response.Devices[0].Sensors;

        Assert.Equal(100.1, cpu[0].Average);
        Assert.Equal(1.235, cpu[1].Maximum);
        Assert.Equal(21.46, response.Devices[1].Sensors[0].Minimum);
        Assert.Equal("32 GB DDR5-6400", response.Devices[1].Name);
    }

    [Fact]
    public void Hardware_is_listed_by_kind_the_measure_times_are_not_sensors_and_unknown_hardware_keeps_its_id()
    {
        var data = Sensors(
            ("/nvme/0/temperature/0", "Temperature", "Temperature", [40]),
            ("/gpu-intel/0/load/0", "GPU Core", "Load", [3]),
            ("/amdcpu/0/load/0", "CPU Total", "Load", [30]),
            ("/gpu-nvidia/0/load/0", "GPU Core", "Load", [98]));

        data.MeasureTime.Values.AddLast(0.25);
        data.BetweenMeasureTime.Values.AddLast(0.25);

        var devices = CaptureSensorStatistics.Describe(Guid.Empty, Capture(data)).Devices;

        Assert.Equal(new[] { "/amdcpu/0", "/gpu-intel/0", "/gpu-nvidia/0", "/nvme/0" }, devices.Select(device => device.Id));

        // The capture names one GPU; the first one logged takes the name.
        Assert.Equal(new[] { "Core Ultra 9 285K", "GeForce RTX 5090", "gpu-nvidia/0", "nvme/0" }, devices.Select(device => device.Name));
        Assert.Equal("storage", devices[3].Kind);
    }

    [Fact]
    public void A_capture_without_sensor_data_has_no_statistics()
    {
        var response = CaptureSensorStatistics.Describe(Guid.Empty, Capture(null, null));

        Assert.Equal(2, response.RunCount);
        Assert.Empty(response.Devices);
    }

    [Fact]
    public void Hardware_the_capture_does_not_name_takes_the_name_its_sensors_carry()
    {
        var data = new SessionSensorData2();

        void Add(string id, string name, string type, string? stable)
        {
            var entry = new SessionSensorEntry(name, type) { StableIdentifier = stable };
            entry.Values.AddLast(1);
            data.Add(id, entry);
        }

        // A capture of 2.0 has no system information yet; its sensors say what they belong to.
        Add("/intelcpu/0/load/0", "CPU Total", "Load", "Core i5-12600HX/load/CPU Total");
        Add("/gpu-nvidia/0/load/0", "GPU Core", "Load", "NVIDIA RTX A2000 8GB Laptop GPU/load/GPU Core");
        Add("/gpu-intel/0/load/0", "GPU Core", "Load", "Intel UHD Graphics 770/load/GPU Core");
        Add("/nvme/0/temperature/0", "Temperature", "Temperature", null);
        Add("/battery/0/level/0", "Charge Level", "Level", "not the sensor's own identifier");

        var capture = new Session
        {
            Info = new SessionInfo(),
            Runs = [new SessionRun { SensorData2 = data }],
        };

        var devices = CaptureSensorStatistics.Describe(Guid.Empty, capture).Devices;

        Assert.Equal(
            new[] { "Core i5-12600HX", "NVIDIA RTX A2000 8GB Laptop GPU", "Intel UHD Graphics 770", "nvme/0", "battery/0" },
            devices.Select(device => device.Name));
    }

    [Fact]
    public void What_the_capture_names_itself_comes_before_what_its_sensors_carry()
    {
        var data = new SessionSensorData2();
        var entry = new SessionSensorEntry("RAM Used", "Data") { StableIdentifier = "Generic Memory/data/RAM Used" };
        entry.Values.AddLast(21.5);
        data.Add("/ram/data/0", entry);

        var devices = CaptureSensorStatistics.Describe(Guid.Empty, Capture(data)).Devices;

        Assert.Equal("32 GB DDR5-6400", Assert.Single(devices).Name);
    }
}
