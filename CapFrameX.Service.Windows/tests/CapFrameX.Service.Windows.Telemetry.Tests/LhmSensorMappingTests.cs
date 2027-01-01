using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Monitoring.Hardware;
using CapFrameX.Service.Monitoring.Telemetry;

namespace CapFrameX.Service.Monitoring.Tests;

/// <summary>
/// The mapping of LibreHardwareMonitor's sensors onto the catalogue, with the names the hardware
/// classes give their sensors.
/// </summary>
public class LhmSensorMappingTests
{
    private static LhmSensorInfo Sensor(HardwareType hardware, SensorType type, string name) =>
        new(hardware, "/hw/0", "Hardware", type, $"/hw/0/{type.ToString().ToLowerInvariant()}/0", name);

    [Theory]
    [InlineData(HardwareType.Cpu, SensorType.Load, "CPU Total", WellKnownMetrics.CpuLoad)]
    [InlineData(HardwareType.Cpu, SensorType.Power, "CPU Package", WellKnownMetrics.CpuPower)]
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "CPU Package", WellKnownMetrics.CpuTemperature)]
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "CPU Package (Tctl/Tdie)", WellKnownMetrics.CpuTemperature)]
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "Core (Tctl/Tdie)", WellKnownMetrics.CpuTemperature)]
    [InlineData(HardwareType.Cpu, SensorType.Clock, "CPU Max", WellKnownMetrics.CpuClock)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Load, "GPU Core", WellKnownMetrics.GpuLoad)]
    [InlineData(HardwareType.GpuAmd, SensorType.Temperature, "GPU Core", WellKnownMetrics.GpuTemperature)]
    [InlineData(HardwareType.GpuAmd, SensorType.Temperature, "GPU Hot Spot", WellKnownMetrics.GpuHotSpot)]
    [InlineData(HardwareType.GpuIntel, SensorType.Clock, "GPU Core", WellKnownMetrics.GpuClock)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Power, "GPU Power", WellKnownMetrics.GpuPower)]
    [InlineData(HardwareType.GpuAmd, SensorType.Power, "GPU TBP", WellKnownMetrics.GpuPower)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Data, "GPU Memory Dedicated", WellKnownMetrics.GpuVramUsed)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Data, "GPU Memory Total", WellKnownMetrics.GpuVramTotal)]
    [InlineData(HardwareType.Memory, SensorType.Data, "RAM Used", WellKnownMetrics.RamUsed)]
    public void A_sensor_CapFrameX_summarises_serves_its_well_known_metric(HardwareType hardware, SensorType type, string name, string metric)
    {
        Assert.Equal(metric, LhmSensorMapping.MetricKey(Sensor(hardware, type, name)));
    }

    [Theory]
    [InlineData(HardwareType.Cpu, SensorType.Power, "CPU Cores")]
    [InlineData(HardwareType.Memory, SensorType.Load, "GPU Core")]
    [InlineData(HardwareType.GpuNvidia, SensorType.Fan, "GPU Fan")]
    [InlineData(HardwareType.Storage, SensorType.Temperature, "CPU Package")]
    public void Other_sensors_serve_none(HardwareType hardware, SensorType type, string name)
    {
        Assert.Null(LhmSensorMapping.MetricKey(Sensor(hardware, type, name)));
    }

    [Theory]
    [InlineData(HardwareType.Cpu, SensorType.Load, "CPU Total", true)]
    [InlineData(HardwareType.Cpu, SensorType.Load, "CPU Max", true)]
    [InlineData(HardwareType.Cpu, SensorType.Clock, "CPU Max", true)]
    [InlineData(HardwareType.Cpu, SensorType.Power, "CPU Package", true)]
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "CPU Package", true)]
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "CPU Package (Tctl/Tdie)", true)]
    [InlineData(HardwareType.Cpu, SensorType.Voltage, "CPU Package", false)]
    [InlineData(HardwareType.Cpu, SensorType.Voltage, "CPU System Agent", false)]
    [InlineData(HardwareType.Cpu, SensorType.Voltage, "CPU VDDQ TX", false)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Load, "GPU Core", true)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Voltage, "GPU Core", false)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Power, "GPU Power", true)]
    [InlineData(HardwareType.GpuAmd, SensorType.Power, "GPU Power", false)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Factor, "GPU Power Limit", true)]
    [InlineData(HardwareType.GpuAmd, SensorType.Power, "GPU TBP", true)]
    [InlineData(HardwareType.GpuIntel, SensorType.Power, "GPU TDP", true)]
    [InlineData(HardwareType.Memory, SensorType.Data, "RAM Game Used", true)]
    [InlineData(HardwareType.Memory, SensorType.Data, "RAM Used", false)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Data, "GPU Memory Dedicated", true)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Temperature, "GPU Hot Spot", false)]
    public void The_defaults_are_the_sensors_CapFrameX_1x_logs(HardwareType hardware, SensorType type, string name, bool logged)
    {
        Assert.Equal(logged, LhmSensorMapping.IsLoggedByDefault(Sensor(hardware, type, name)));
    }

    [Theory]
    [InlineData("Core #3 P Thread #2", "P", 3, 2)]
    [InlineData("Core #9 E", "E", 9, null)]
    [InlineData("Core #15 LPE", "LPE", 15, null)]
    [InlineData("CPU Core #2 D", "D", 2, null)]
    [InlineData("Core #1", "", 1, null)]
    [InlineData("Core #4 Thread #1", "", 4, 1)]
    public void A_per_core_reading_says_where_it_sits(string name, string coreType, int core, int? thread)
    {
        var topology = LhmSensorMapping.Topology(Sensor(HardwareType.Cpu, SensorType.Load, name));

        Assert.Equal(new CpuTopology(coreType, core, thread), topology);
    }

    [Theory]
    [InlineData(HardwareType.Cpu, SensorType.Clock, "Core #3 P Thread #2 (Effective)")]
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "Core #3 P")]
    [InlineData(HardwareType.Cpu, SensorType.Load, "CPU Total")]
    [InlineData(HardwareType.GpuNvidia, SensorType.Load, "Core #1")]
    public void Other_readings_sit_nowhere(HardwareType hardware, SensorType type, string name)
    {
        Assert.Null(LhmSensorMapping.Topology(Sensor(hardware, type, name)));
    }

    [Fact]
    public void A_per_core_load_without_threads_serves_the_core_metric_and_a_thread_does_not()
    {
        Assert.Equal(WellKnownMetrics.CpuCoreLoad(8), LhmSensorMapping.MetricKey(Sensor(HardwareType.Cpu, SensorType.Load, "Core #9 E")));
        Assert.Equal(WellKnownMetrics.CpuCoreClock(0), LhmSensorMapping.MetricKey(Sensor(HardwareType.Cpu, SensorType.Clock, "Core #1 P")));
        Assert.Null(LhmSensorMapping.MetricKey(Sensor(HardwareType.Cpu, SensorType.Load, "Core #1 P Thread #1")));
    }

    [Theory]
    [InlineData(HardwareType.Cpu, "cpu")]
    [InlineData(HardwareType.GpuIntel, "gpu")]
    [InlineData(HardwareType.SuperIO, "motherboard")]
    [InlineData(HardwareType.EmbeddedController, "motherboard")]
    [InlineData(HardwareType.Cooler, "other")]
    public void Hardware_classes_map_onto_kinds(HardwareType hardware, string kind)
    {
        Assert.Equal(kind, LhmSensorMapping.Kind(hardware));
    }

    [Fact]
    public void Of_the_mainboard_nothing_is_logged_by_default_and_the_controller_is_read_only_when_chosen()
    {
        // The board has a "CPU Package" of its own.
        var chip = LhmSensorMapping.Describe(Sensor(HardwareType.SuperIO, SensorType.Temperature, "Mainboard CPU Package (est.)"));
        var controller = LhmSensorMapping.Describe(Sensor(HardwareType.EmbeddedController, SensorType.Temperature, "Mainboard T Sensor"));
        var chipset = LhmSensorMapping.Describe(Sensor(HardwareType.Motherboard, SensorType.Temperature, "Mainboard Chipset"));

        Assert.All([chip, controller, chipset], sensor =>
        {
            Assert.Equal("motherboard", sensor.HardwareKind);
            Assert.False(sensor.LoggedByDefault);
            Assert.Null(sensor.MetricKey);
        });
        Assert.Equal([false, true, false], new[] { chip, controller, chipset }.Select(sensor => sensor.OnlyWhenChosen));
    }

    [Fact]
    public void A_sensor_counts_as_chosen_only_while_it_is_asked_for()
    {
        var config = new DemandSensorConfig();

        // Every sensor is evaluated the first time, so it has a value; that is no choice.
        Assert.False(config.IsSensorChosen("/lpc/ec/temperature/0"));
        Assert.True(config.GetSensorEvaluate("/lpc/ec/temperature/0"));
        Assert.False(config.IsSensorChosen("/lpc/ec/temperature/0"));

        config.Requested = new HashSet<string> { "/lpc/ec/temperature/0" };
        Assert.True(config.IsSensorChosen("/lpc/ec/temperature/0"));
        Assert.False(config.IsSensorChosen("/lpc/ec/temperature/1"));
    }

    [Fact]
    public void The_service_looks_for_the_mainboard()
    {
        Assert.True(LhmTelemetrySource.CreateDefaultComputer(new DemandSensorConfig()).IsMotherboardEnabled);
    }

    [Fact]
    public void Every_sensor_type_has_its_unit()
    {
        foreach (var type in Enum.GetValues<SensorType>().Where(type => type != SensorType.Factor))
        {
            Assert.NotEqual(string.Empty, LhmSensorMapping.Unit(type));
        }

        Assert.Equal("°C", LhmSensorMapping.Unit(SensorType.Temperature));
        Assert.Equal("GB", LhmSensorMapping.Unit(SensorType.Data));
    }
}
