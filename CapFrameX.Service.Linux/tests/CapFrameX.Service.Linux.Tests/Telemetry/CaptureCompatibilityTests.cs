using System.Globalization;
using System.Text.RegularExpressions;
using CapFrameX.Service.Application.Report;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// A capture from Linux reads in the shared core as one from Windows does.
/// </summary>
/// <remarks>
/// The shared sensor statistics know a capture's hardware by the shape of its sensor ids, and the
/// shared report finds its columns by the sensor names of CapFrameX 1.x. Both are the real classes
/// here, handed what the Linux source offers: a rule copied into a test would only show that the
/// copy agrees with itself.
/// </remarks>
public sealed partial class CaptureCompatibilityTests
{
    public static TheoryData<string> AllMachines => new(["amd", "intel", "nvidia"]);

    private static LinuxMachine Machine(string name) => name switch
    {
        "amd" => Machines.AmdDesktop(raplReadable: true),
        "intel" => Machines.IntelHybridLaptop(),
        _ => Machines.NvidiaDesktop(),
    };

    [Theory]
    [MemberData(nameof(AllMachines))]
    public async Task The_shared_statistics_find_every_sensors_hardware_and_its_kind_from_the_id(string name)
    {
        await using var source = Machine(name).CreateSource();

        var sensors = await source.GetSensorsAsync();

        Assert.All(sensors, sensor => Assert.Equal(sensor.HardwareId, CaptureSensorStatistics.HardwareOf(sensor.Id)));
        Assert.All(sensors, sensor => Assert.Equal(sensor.HardwareKind, CaptureSensorStatistics.KindOf(sensor.HardwareId)));
    }

    [Theory]
    [MemberData(nameof(AllMachines))]
    public async Task The_names_of_cores_and_threads_are_the_ones_the_windows_mapping_reads_their_place_from(string name)
    {
        await using var source = Machine(name).CreateSource();

        var sensors = await source.GetSensorsAsync();

        foreach (var sensor in sensors.Where(sensor => sensor is { HardwareKind: "cpu", Type: "load" or "clock" }))
        {
            var match = WindowsCoreName().Match(sensor.Name.Trim());

            // Exactly the per-core and per-thread readings match, and they say what the name says.
            Assert.Equal(sensor.Topology is not null, match.Success);

            if (sensor.Topology is { } topology)
            {
                Assert.Equal(topology.CoreType, match.Groups["type"].Value);
                Assert.Equal(topology.Core, int.Parse(match.Groups["core"].Value, CultureInfo.InvariantCulture));
                Assert.Equal(topology.Thread, match.Groups["thread"].Success ? (int?)int.Parse(match.Groups["thread"].Value, CultureInfo.InvariantCulture) : null);
            }
        }
    }

    [Fact]
    public async Task A_first_capture_on_an_amd_desktop_fills_the_reports_columns_from_the_defaults()
    {
        await using var source = Machines.AmdDesktop(raplReadable: true).CreateSource();
        var sensors = await source.GetSensorsAsync();

        var (statistics, averages) = Capture(sensors.Where(sensor => sensor.LoggedByDefault));
        var columns = ReportSensors.Read(statistics);

        Assert.Equal(
            new Dictionary<string, string>
            {
                [ReportColumns.CpuMaxThreadLoad] = "/amdcpu/0/load/1",
                [ReportColumns.CpuClock] = "/amdcpu/0/clock/0",
                [ReportColumns.CpuPower] = "/amdcpu/0/power/0",
                [ReportColumns.CpuTemperature] = "/amdcpu/0/temperature/1",

                // The card's, not the integrated graphics': it is the first GPU of the capture.
                [ReportColumns.GpuLoad] = "/gpu-amd/0000-03-00.0/load/0",
                [ReportColumns.GpuClock] = "/gpu-amd/0000-03-00.0/clock/0",
                [ReportColumns.GpuTemperature] = "/gpu-amd/0000-03-00.0/temperature/0",
            },
            columns.ToDictionary(column => column.Key, column => averages[column.Value]));

        // A Radeon's chip power is not among the defaults of CapFrameX 1.x, which logs the board's;
        // logged by the user's choice it is what the column reads.
        (statistics, averages) = Capture(sensors);

        Assert.Equal("/gpu-amd/0000-03-00.0/power/0", averages[ReportSensors.Read(statistics)[ReportColumns.GpuPower]]);
    }

    [Fact]
    public async Task A_first_capture_on_the_intel_laptop_fills_what_the_kernel_lets_it()
    {
        await using var source = Machines.IntelHybridLaptop().CreateSource();
        var sensors = await source.GetSensorsAsync();

        var (statistics, averages) = Capture(sensors.Where(sensor => sensor.LoggedByDefault));
        var columns = ReportSensors.Read(statistics);

        // No CPU power without root, and no load or power of an integrated GPU through files.
        Assert.Equal(
            new Dictionary<string, string>
            {
                [ReportColumns.CpuMaxThreadLoad] = "/intelcpu/0/load/1",
                [ReportColumns.CpuClock] = "/intelcpu/0/clock/0",
                [ReportColumns.CpuTemperature] = "/intelcpu/0/temperature/1",
                [ReportColumns.GpuClock] = "/gpu-intel/0000-00-02.0/clock/0",
            },
            columns.ToDictionary(column => column.Key, column => averages[column.Value]));
    }

    [Fact]
    public async Task A_capture_beside_an_nvidia_card_has_the_processors_columns_and_none_of_the_gpus()
    {
        await using var source = Machines.NvidiaDesktop().CreateSource();
        var sensors = await source.GetSensorsAsync();

        var (statistics, averages) = Capture(sensors.Where(sensor => sensor.LoggedByDefault));
        var columns = ReportSensors.Read(statistics);

        Assert.Equal(
            new Dictionary<string, string>
            {
                [ReportColumns.CpuMaxThreadLoad] = "/amdcpu/0/load/1",
                [ReportColumns.CpuClock] = "/amdcpu/0/clock/0",

                // The package, not a rail of zenpower.
                [ReportColumns.CpuPower] = "/amdcpu/0/power/0",
                [ReportColumns.CpuTemperature] = "/amdcpu/0/temperature/1",
            },
            columns.ToDictionary(column => column.Key, column => averages[column.Value]));
    }

    [Theory]
    [MemberData(nameof(AllMachines))]
    public async Task The_sensor_view_gets_the_hardware_in_the_order_of_its_kinds(string name)
    {
        await using var source = Machine(name).CreateSource();
        var sensors = await source.GetSensorsAsync();

        var catalogue = SensorCatalog.Describe(
            sensors,
            new SensorSettingsDto(250, new Dictionary<string, bool>()),
            source.Availability,
            source.LowLevelAvailability,
            source.Description);

        Assert.Equal("available", catalogue.Telemetry.State);
        Assert.Equal(sensors.Count, catalogue.Devices.Sum(device => device.Sensors.Count));
        Assert.Equal(sensors.Select(sensor => sensor.HardwareId).Distinct().Count(), catalogue.Devices.Count);
        Assert.Equal(SensorHardwareKinds.Cpu, catalogue.Devices[0].Kind);
        Assert.DoesNotContain(catalogue.Devices, device => device.Kind == SensorHardwareKinds.Other);
        Assert.Equal(sensors.Count(sensor => sensor.LoggedByDefault), catalogue.Devices.Sum(device => device.Sensors.Count(sensor => sensor.Logged)));

        // What the low-level line of the view says is the source's own sentence.
        Assert.Equal(source.LowLevelAvailability.Reason, catalogue.LowLevel.Reason);
    }

    /// <summary>
    /// The statistics a capture of these sensors would have, in the order the shared catalogue
    /// puts hardware in, with an average per sensor that names it.
    /// </summary>
    private static (RecordSensorsResponse Statistics, Dictionary<double, string> Averages) Capture(IEnumerable<SensorDescriptor> logged)
    {
        var averages = new Dictionary<double, string>();

        var catalogue = SensorCatalog.Describe(
            [.. logged],
            new SensorSettingsDto(250, new Dictionary<string, bool>()),
            PlatformAvailability.Available,
            PlatformAvailability.Available,
            null);

        var devices = catalogue.Devices
            .Select(device => new RecordSensorDeviceDto(
                CaptureSensorStatistics.HardwareOf(device.Sensors[0].Id),
                device.Name,
                CaptureSensorStatistics.KindOf(device.Id),
                [.. device.Sensors.Select(sensor =>
                {
                    var average = 1000d + averages.Count;
                    averages.Add(average, sensor.Id);

                    return new RecordSensorStatisticsDto(sensor.Id, sensor.Name, sensor.Type, sensor.Unit, average, average, average, 100);
                })]))
            .ToArray();

        return (new RecordSensorsResponse(Guid.NewGuid(), 1, devices), averages);
    }

    // LhmSensorMapping.CoreName of the Windows source, which a Linux library cannot reference.
    [GeneratedRegex(@"^(?:CPU\s+)?Core\s+#(?<core>\d{1,5})(?:\s+(?<type>LPE|LP|P|E|D))?(?:\s+Thread\s+#(?<thread>\d{1,3}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsCoreName();
}
