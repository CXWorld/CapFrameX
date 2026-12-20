using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Telemetry.Helper;
using CapFrameX.Service.Linux.Tests.Telemetry.Helper;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// An AMD desktop: a Ryzen on k10temp, a Radeon card beside the processor's integrated graphics,
/// an NVMe drive, a Super-I/O chip and two memory modules.
/// </summary>
public sealed class AmdDesktopTests
{
    private const string Card = "/gpu-amd/0000-03-00.0";
    private const string Integrated = "/gpu-amd/0000-0f-00.0";

    [Fact]
    public async Task The_catalogue_lists_the_machine_under_the_names_of_the_windows_source()
    {
        await using var source = Machines.AmdDesktop().CreateSource();

        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                "/amdcpu/0/load/0 | CPU Total | load | % | cpu.load | logged",
                "/amdcpu/0/load/1 | CPU Max | load | % | - | logged",
                "/amdcpu/0/clock/0 | CPU Max | clock | MHz | cpu.clock | logged",
                "/amdcpu/0/temperature/1 | CPU Package (Tctl/Tdie) | temperature | °C | cpu.temp | logged",
                "/amdcpu/0/temperature/3 | CCD1 (Tdie) | temperature | °C | - | -",
                "/gpu-amd/0000-03-00.0/load/0 | GPU Core | load | % | gpu.load | logged",
                "/gpu-amd/0000-03-00.0/load/1 | GPU Memory Controller | load | % | - | -",
                "/gpu-amd/0000-03-00.0/temperature/0 | GPU Core | temperature | °C | gpu.temp | logged",
                "/gpu-amd/0000-03-00.0/temperature/2 | GPU Hot Spot | temperature | °C | gpu.temp.hotspot | -",
                "/gpu-amd/0000-03-00.0/temperature/1 | GPU Memory | temperature | °C | - | -",
                "/gpu-amd/0000-03-00.0/clock/0 | GPU Core | clock | MHz | gpu.clock | logged",
                "/gpu-amd/0000-03-00.0/clock/1 | GPU Memory | clock | MHz | - | -",
                "/gpu-amd/0000-03-00.0/power/0 | GPU Power | power | W | gpu.power | -",
                "/gpu-amd/0000-03-00.0/fan/0 | GPU Fan | fan | RPM | - | -",
                "/gpu-amd/0000-03-00.0/control/0 | GPU Fan | control | % | - | -",
                "/gpu-amd/0000-03-00.0/voltage/0 | GPU Core | voltage | V | - | -",
                "/gpu-amd/0000-03-00.0/data/0 | GPU Memory Dedicated | data | GB | gpu.vram.used | logged",
                "/gpu-amd/0000-03-00.0/data/1 | GPU Memory Total | data | GB | gpu.vram.total | -",
                "/gpu-amd/0000-03-00.0/data/3 | GPU Memory Shared | data | GB | - | -",
                "/gpu-amd/0000-0f-00.0/load/0 | GPU Core | load | % | gpu.load | logged",
                "/gpu-amd/0000-0f-00.0/temperature/0 | GPU Core | temperature | °C | gpu.temp | logged",
                "/gpu-amd/0000-0f-00.0/clock/0 | GPU Core | clock | MHz | gpu.clock | logged",
                "/gpu-amd/0000-0f-00.0/power/0 | GPU Power | power | W | gpu.power | -",
                "/gpu-amd/0000-0f-00.0/voltage/0 | GPU Core | voltage | V | - | -",
                "/gpu-amd/0000-0f-00.0/voltage/11 | vddnb | voltage | V | - | -",
                "/gpu-amd/0000-0f-00.0/data/0 | GPU Memory Dedicated | data | GB | gpu.vram.used | logged",
                "/gpu-amd/0000-0f-00.0/data/1 | GPU Memory Total | data | GB | gpu.vram.total | -",
                "/gpu-amd/0000-0f-00.0/data/3 | GPU Memory Shared | data | GB | - | -",
                "/memory/0/data/0 | RAM Used | data | GB | ram.used | -",
                "/memory/0/data/1 | RAM Available | data | GB | - | -",
                "/memory/0/data/5 | RAM Total | data | GB | ram.total | -",
                "/memory/0/load/0 | RAM Usage | load | % | - | -",
                "/memory/0/data/2 | Swap Used | data | GB | - | -",
                "/memory/0/data/3 | Swap Free | data | GB | - | -",
                "/memory/0/load/1 | Swap Usage | load | % | - | -",
                "/nvme/0000-04-00.0/temperature/1 | Composite | temperature | °C | - | -",
                "/nvme/0000-04-00.0/temperature/2 | Sensor 1 | temperature | °C | - | -",
                "/nvme/0000-04-00.0/temperature/3 | Sensor 2 | temperature | °C | - | -",
                "/memory/spd5118-0000-00-14.0-i2c-0051/temperature/1 | Temperature #1 | temperature | °C | - | -",
                "/memory/spd5118-0000-00-14.0-i2c-0053/temperature/1 | Temperature #1 | temperature | °C | - | -",
                "/motherboard/nct6799-nct6775.656/temperature/1 | SYSTIN | temperature | °C | - | -",
                "/motherboard/nct6799-nct6775.656/temperature/2 | CPUTIN | temperature | °C | - | -",
                "/motherboard/nct6799-nct6775.656/fan/1 | Fan #1 | fan | RPM | - | -",
                "/motherboard/nct6799-nct6775.656/fan/2 | Fan #2 | fan | RPM | - | -",
                "/motherboard/nct6799-nct6775.656/fan/7 | Fan #7 | fan | RPM | - | -",
                "/motherboard/nct6799-nct6775.656/voltage/0 | Voltage #0 | voltage | V | - | -",
                "/motherboard/nct6799-nct6775.656/voltage/1 | Voltage #1 | voltage | V | - | -",
                "/motherboard/nct6799-nct6775.656/voltage/2 | Voltage #2 | voltage | V | - | -",
            ];

        Assert.Equal(expected, Catalogue.Summary(sensors));
    }

    [Fact]
    public async Task Every_thread_has_a_load_and_every_core_a_clock_with_its_place_in_the_processor()
    {
        await using var source = Machines.AmdDesktop().CreateSource();

        var sensors = await source.GetSensorsAsync();
        var loads = sensors.Where(sensor => sensor is { Type: "load", Topology: not null }).ToList();
        var clocks = sensors.Where(sensor => sensor is { Type: "clock", Topology: not null }).ToList();

        // Eight cores of two threads: cpu0 and cpu8 are the two threads of the first.
        Assert.Equal(16, loads.Count);
        Assert.Equal(("Core #1 Thread #1", new CpuTopology(string.Empty, 1, 1)), (sensors.WithId("/amdcpu/0/load/2").Name, sensors.WithId("/amdcpu/0/load/2").Topology));
        Assert.Equal(("Core #1 Thread #2", new CpuTopology(string.Empty, 1, 2)), (sensors.WithId("/amdcpu/0/load/10").Name, sensors.WithId("/amdcpu/0/load/10").Topology));
        Assert.Equal(("Core #8 Thread #2", new CpuTopology(string.Empty, 8, 2)), (sensors.WithId("/amdcpu/0/load/17").Name, sensors.WithId("/amdcpu/0/load/17").Topology));

        // A thread is no core: the vocabulary's per-core load stays unserved, as on Windows.
        Assert.All(loads, load => Assert.Null(load.MetricKey));
        Assert.All(loads, load => Assert.False(load.LoggedByDefault));

        Assert.Equal(Enumerable.Range(1, 8).Select(core => $"Core #{core}"), clocks.Select(clock => clock.Name));
        Assert.Equal(Enumerable.Range(1, 8).Select(core => $"/amdcpu/0/clock/{core}"), clocks.Select(clock => clock.Id));
        Assert.Equal(Enumerable.Range(0, 8).Select(WellKnownMetrics.CpuCoreClock), clocks.Select(clock => clock.MetricKey));
        Assert.All(clocks, clock => Assert.Null(clock.Topology!.Thread));
    }

    [Fact]
    public async Task The_hardware_is_named_and_sorted_into_its_kinds()
    {
        await using var source = Machines.AmdDesktop().CreateSource();

        var sensors = await source.GetSensorsAsync();

        var hardware = sensors
            .Select(sensor => (sensor.HardwareId, sensor.HardwareName, sensor.HardwareKind))
            .Distinct()
            .ToArray();

        // The card before the processor's own graphics: a capture's report reads the first GPU.
        (string, string, string)[] expected =
            [
                ("/amdcpu/0", "AMD Ryzen 7 9800X3D", "cpu"),
                (Card, "AMD Radeon RX 7900 XT", "gpu"),
                (Integrated, "AMD Radeon Graphics", "gpu"),
                ("/memory/0", "Memory", "memory"),
                ("/nvme/0000-04-00.0", "Samsung SSD 990 PRO 2TB", "storage"),
                ("/memory/spd5118-0000-00-14.0-i2c-0051", "spd5118", "memory"),
                ("/memory/spd5118-0000-00-14.0-i2c-0053", "spd5118", "memory"),
                ("/motherboard/nct6799-nct6775.656", "nct6799", "motherboard"),
            ];

        Assert.Equal(expected, hardware);
    }

    [Fact]
    public async Task The_kernels_units_arrive_as_the_units_of_the_catalogue()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        var sensors = await source.GetSensorsAsync();

        var values = await source.ReadByIdAsync(sensors.Select(sensor => sensor.Id));

        // Millidegrees.
        Assert.Equal(58.625, values["/amdcpu/0/temperature/1"]);
        Assert.Equal(51.25, values["/amdcpu/0/temperature/3"]);
        Assert.Equal(52, values[$"{Card}/temperature/0"]);
        Assert.Equal(64, values[$"{Card}/temperature/2"]);
        Assert.Equal(60, values[$"{Card}/temperature/1"]);
        Assert.Equal(38.85, values["/nvme/0000-04-00.0/temperature/1"]);
        Assert.Equal(36.25, values["/memory/spd5118-0000-00-14.0-i2c-0051/temperature/1"]);

        // Kilohertz from cpufreq, hertz from the card.
        Assert.Equal(3000, values["/amdcpu/0/clock/0"]);
        Assert.Equal(2254, values[$"{Card}/clock/0"]);
        Assert.Equal(1250, values[$"{Card}/clock/1"]);

        // Microwatts: the mean where the card has one, the momentary value where it has only that.
        Assert.Equal(143, values[$"{Card}/power/0"]);
        Assert.Equal(21.043, values[$"{Integrated}/power/0"]);

        // Millivolts, revolutions per minute as they are, and a duty cycle of 76 in 255.
        Assert.Equal(0.868, values[$"{Card}/voltage/0"]);
        Assert.Equal(0.968, values[$"{Integrated}/voltage/11"]);
        Assert.Equal(1.304, values["/motherboard/nct6799-nct6775.656/voltage/0"]);
        Assert.Equal(1180, values[$"{Card}/fan/0"]);
        Assert.Equal(0, values["/motherboard/nct6799-nct6775.656/fan/7"]);
        Assert.Equal(29.8, values[$"{Card}/control/0"]);

        // Percent as they are.
        Assert.Equal(97, values[$"{Card}/load/0"]);
        Assert.Equal(41, values[$"{Card}/load/1"]);

        // Bytes of video memory and kibibytes of main memory, both in GB of 1024³ bytes as on Windows.
        Assert.Equal(8.807, values[$"{Card}/data/0"]);
        Assert.Equal(19.984, values[$"{Card}/data/1"]);
        Assert.Equal(0.143, values[$"{Card}/data/3"]);
        Assert.Equal(0.5, values[$"{Integrated}/data/1"]);
        Assert.Equal(7.987, values["/memory/0/data/0"]);
        Assert.Equal(23.067, values["/memory/0/data/1"]);
        Assert.Equal(31.055, values["/memory/0/data/5"]);
        Assert.Equal(25.72, values["/memory/0/load/0"]);
        Assert.Equal(0, values["/memory/0/data/2"]);
        Assert.Equal(8, values["/memory/0/data/3"]);
        Assert.Equal(0, values["/memory/0/load/1"]);
    }

    [Fact]
    public async Task Memory_in_use_is_what_is_not_available_and_not_what_is_not_free()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        // 32 GB, 2 GB free, but 20 GB could be had: 18 GB of it is page cache.
        machine.Memory(total: 33_554_432, free: 2_097_152, available: 20_971_520, cached: 18_874_368, swapTotal: 8_388_608, swapFree: 6_291_456);

        var values = await source.ReadByIdAsync(["/memory/0/data/0", "/memory/0/data/1", "/memory/0/load/0", "/memory/0/data/2", "/memory/0/load/1"]);

        Assert.Equal(12, values["/memory/0/data/0"]);
        Assert.Equal(20, values["/memory/0/data/1"]);
        Assert.Equal(37.5, values["/memory/0/load/0"]);
        Assert.Equal(2, values["/memory/0/data/2"]);
        Assert.Equal(25, values["/memory/0/load/1"]);
    }

    [Fact]
    public async Task Without_the_right_to_read_the_energy_counters_no_cpu_power_is_offered_and_the_reason_is_given()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();

        var before = source.LowLevelAvailability;
        var sensors = await source.GetSensorsAsync();

        Assert.DoesNotContain(sensors, sensor => sensor is { HardwareKind: "cpu", Type: "power" });
        Assert.DoesNotContain(sensors, sensor => sensor.MetricKey == WellKnownMetrics.CpuPower);

        // The same answer before and after the hardware was discovered.
        Assert.Equal(before, source.LowLevelAvailability);
        Assert.False(before.IsAvailable);
        Assert.Equal(
            "CPU package power needs the telemetry helper (capframex-telemetry-helper), which is not installed: "
            + "the kernel lets only root read the RAPL energy counters (/sys/class/powercap/intel-rapl:0/energy_uj), "
            + "and the service runs as an ordinary user. Every other sensor works without it.",
            before.Reason);

        var power = Assert.Single(source.Readers, reader => reader.Reader == "cpu.power");
        Assert.Equal(before, power.Availability);

        // Everything else is there all the same.
        Assert.True(source.Availability.IsAvailable);
        Assert.Contains(sensors, sensor => sensor.MetricKey == WellKnownMetrics.CpuTemperature);
    }

    [Fact]
    public void Asking_for_privileged_access_before_the_discovery_tries_the_counters_once()
    {
        var machine = Machines.AmdDesktop();
        var source = machine.CreateSource();

        Assert.False(source.LowLevelAvailability.IsAvailable);

        // Only the power capping zones - their names and their counters - and perf's power PMU, which
        // says whether the telemetry helper could read them: its events and the package of its CPU.
        Assert.All(machine.Files.Reads, path => Assert.True(
            path.StartsWith("/sys/devices/virtual/powercap/", StringComparison.Ordinal)
                || path.StartsWith("/sys/bus/event_source/devices/power/", StringComparison.Ordinal)
                || path == "/sys/devices/system/cpu/cpu0/topology/physical_package_id",
            path));
        Assert.DoesNotContain(machine.Files.Reads, path => path.Contains("power_core", StringComparison.Ordinal));
        Assert.Equal(new[] { "/sys/bus/event_source/devices", "/sys/class/powercap" }, machine.Files.Listings);

        var reads = machine.Files.Reads.Count;

        // Asked with every list of capabilities: the answer is kept.
        Assert.False(source.LowLevelAvailability.IsAvailable);
        Assert.False(source.LowLevelAvailability.IsAvailable);
        Assert.Equal(reads, machine.Files.Reads.Count);
    }

    [Fact]
    public async Task With_readable_counters_the_package_power_is_offered_and_privileged_access_is_available()
    {
        var machine = Machines.AmdDesktop(raplReadable: true);
        await using var source = machine.CreateSource();

        Assert.True(source.LowLevelAvailability.IsAvailable);

        var sensors = await source.GetSensorsAsync();

        Assert.True(source.LowLevelAvailability.IsAvailable);

        // The package alone: the core zone is the first core's energy (below).
        Assert.Equal(
            ["/amdcpu/0/power/0 | CPU Package | power | W | cpu.power | logged"],
            sensors.Where(sensor => sensor is { HardwareKind: "cpu", Type: "power" }).Select(Catalogue.Line));

        await source.ReadOneAsync("/amdcpu/0/power/0");
        machine.Time.Advance(TimeSpan.FromSeconds(1));
        machine.Attribute("/sys/class/powercap/intel-rapl:0/energy_uj", "51254567890");

        Assert.Equal(20, await source.ReadOneAsync("/amdcpu/0/power/0"));
    }

    [Fact]
    public async Task The_core_zone_of_a_ryzen_is_its_first_core_alone_and_no_cpu_cores_power()
    {
        // The kernel reads AMD's per-core energy register for the zone on one CPU of the package. On
        // the 9800X3D the zone read 0.08 W while another core drew 6.4 W, and 4.50 W with the first
        // core busy, exactly what that core's own counter read: "CPU Cores" would be the first core.
        var machine = Machines.AmdDesktop(raplReadable: true);
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        Assert.DoesNotContain(sensors, sensor => sensor.Name == "CPU Cores");
        Assert.DoesNotContain(sensors, sensor => sensor.Id == "/amdcpu/0/power/1");

        // On Windows that id is the first core's own power, "Core #1 (SMU)", which this source does
        // not have yet: perf's power_core PMU is not read.
        Assert.DoesNotContain(sensors, sensor => sensor is { HardwareKind: "cpu", Type: "power" } && sensor.Name.StartsWith("Core #", StringComparison.Ordinal));
    }

    [Fact]
    public async Task With_the_helper_the_package_is_the_one_power_it_reads_and_the_cores_counters_are_not_asked_for()
    {
        var helper = new FakeTelemetryHelper();
        helper.Values[HelperValueKey.Rapl(0, "energy-pkg")] = 31.98;
        await using var source = Machines.AmdDesktop().CreateSource(helper);

        var sensors = await source.GetSensorsAsync();

        Assert.True(source.LowLevelAvailability.IsAvailable);
        Assert.Equal(
            ["/amdcpu/0/power/0 | CPU Package | power | W | cpu.power | logged"],
            sensors.Where(sensor => sensor is { HardwareKind: "cpu", Type: "power" }).Select(Catalogue.Line));

        var values = await source.ReadByIdAsync(sensors.Select(sensor => sensor.Id));

        Assert.Equal(31.98, values["/amdcpu/0/power/0"]);
        Assert.Equal([HelperValueKey.Rapl(0, "energy-pkg")], helper.Reads.Distinct());
    }
}
