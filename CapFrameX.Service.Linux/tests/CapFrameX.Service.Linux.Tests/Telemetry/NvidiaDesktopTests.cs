using CapFrameX.Service.Contracts.Telemetry;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// A desktop with an NVIDIA card on NVIDIA's own driver, a Ryzen on the zenpower driver, and RAPL
/// counters the service may read. The card's library is not loaded for a file system in memory,
/// so here it has no sensors; <see cref="NvidiaNvmlTests"/> reads it through an NVML of its own.
/// </summary>
public sealed class NvidiaDesktopTests
{
    private const string PackageEnergy = "/sys/class/powercap/intel-rapl:0/energy_uj";
    private const string PackagePower = "/amdcpu/0/power/0";
    private const string CoresPower = "/amdcpu/0/power/1";

    [Fact]
    public async Task The_catalogue_lists_everything_but_the_graphics_card()
    {
        await using var source = Machines.NvidiaDesktop().CreateSource();

        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                "/amdcpu/0/load/0 | CPU Total | load | % | cpu.load | logged",
                "/amdcpu/0/load/1 | CPU Max | load | % | - | logged",
                "/amdcpu/0/clock/0 | CPU Max | clock | MHz | cpu.clock | logged",
                "/amdcpu/0/power/0 | CPU Package | power | W | cpu.power | logged",
                "/amdcpu/0/power/1 | CPU Cores | power | W | - | -",
                "/amdcpu/0/temperature/1 | CPU Package (Tctl/Tdie) | temperature | °C | cpu.temp | logged",
                "/amdcpu/0/temperature/2 | CPU (Tctl) | temperature | °C | - | -",
                "/amdcpu/0/temperature/3 | CCD1 (Tdie) | temperature | °C | - | -",
                "/amdcpu/0/temperature/4 | CCD2 (Tdie) | temperature | °C | - | -",
                "/amdcpu/0/temperature/1000 | CCDs Max (Tdie) | temperature | °C | - | -",
                "/amdcpu/0/temperature/1001 | CCDs Average (Tdie) | temperature | °C | - | -",
                "/amdcpu/0/voltage/1 | CPU Core (SVI2 TFN) | voltage | V | - | -",
                "/amdcpu/0/voltage/2 | CPU SoC (SVI2 TFN) | voltage | V | - | -",
                "/amdcpu/0/current/1 | CPU Core (SVI2 TFN) | current | A | - | -",
                "/amdcpu/0/current/2 | CPU SoC (SVI2 TFN) | current | A | - | -",
                "/amdcpu/0/power/11 | CPU Core (SVI2 TFN) | power | W | - | -",
                "/amdcpu/0/power/12 | CPU SoC (SVI2 TFN) | power | W | - | -",
                "/memory/0/data/0 | RAM Used | data | GB | ram.used | -",
                "/memory/0/data/1 | RAM Available | data | GB | - | -",
                "/memory/0/data/5 | RAM Total | data | GB | ram.total | -",
                "/memory/0/load/0 | RAM Usage | load | % | - | -",
                "/nvme/0000-02-00.0/temperature/1 | Composite | temperature | °C | - | -",
                "/nvme/0000-04-00.0/temperature/1 | Composite | temperature | °C | - | -",
                "/storage/drivetemp-0000-07-00.0/temperature/1 | Temperature #1 | temperature | °C | - | -",
                "/storage/drivetemp-0000-07-00.0-2/temperature/1 | Temperature #1 | temperature | °C | - | -",
                "/motherboard/it8688-it87.2624/temperature/1 | Temperature #1 | temperature | °C | - | -",
                "/motherboard/it8688-it87.2624/temperature/2 | Temperature #2 | temperature | °C | - | -",
                "/motherboard/it8688-it87.2624/fan/1 | Fan #1 | fan | RPM | - | -",
                "/motherboard/it8688-it87.2624/voltage/0 | Voltage #0 | voltage | V | - | -",
            ];

        Assert.Equal(expected, Catalogue.Summary(sensors));
        Assert.Equal(24, sensors.Count(sensor => sensor is { Type: "load", Topology.Thread: not null }));
        Assert.Equal(12, sensors.Count(sensor => sensor is { Type: "clock", Topology: not null }));
    }

    [Fact]
    public async Task Without_nvml_the_nvidia_card_has_no_sensors_and_the_source_says_so_by_name()
    {
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        // Nothing the kernel publishes, so nothing in the catalogue - and no reading invented for it.
        Assert.DoesNotContain(sensors, sensor => sensor.HardwareKind == SensorHardwareKinds.Gpu);
        Assert.DoesNotContain(sensors, sensor => sensor.Id.Contains("nvidia", StringComparison.Ordinal));

        var card = Assert.Single(source.Readers, reader => reader.Reader == "gpu");

        Assert.Equal("NVIDIA GeForce RTX 3080", card.Subject);
        Assert.Equal("/gpu-nvidia/0000-01-00.0", card.HardwareId);
        Assert.False(card.Availability.IsAvailable);
        Assert.Equal(
            "NVIDIA GeForce RTX 3080 runs on NVIDIA's own driver, which publishes temperature, load, power and memory use "
            + "only through its library NVML and not through the kernel, and that library cannot be used here: "
            + "libnvidia-ml.so.1 is not loaded for a file system that is not this machine's. So the card has no sensors.",
            card.Availability.Reason);

        // The line the sensor view shows under its list names the card too.
        Assert.Equal("Linux 6.11.5 · no sensors for NVIDIA GeForce RTX 3080 (needs NVML)", source.Description);

        // The rest of the machine is not affected.
        Assert.True(source.Availability.IsAvailable);
        Assert.Contains(sensors, sensor => sensor.MetricKey == WellKnownMetrics.CpuTemperature);
    }

    [Fact]
    public async Task The_drives_are_told_apart_by_their_place_and_carry_their_model()
    {
        await using var source = Machines.NvidiaDesktop().CreateSource();

        var sensors = await source.GetSensorsAsync();
        var drives = sensors
            .Where(sensor => sensor.HardwareKind == SensorHardwareKinds.Storage)
            .Select(sensor => (sensor.HardwareId, sensor.HardwareName))
            .ToArray();

        // Two disks on one controller have one PCI address; the second gets a number in the order
        // of their ports.
        (string, string)[] expected =
            [
                ("/nvme/0000-02-00.0", "Samsung SSD 980 PRO 1TB"),
                ("/nvme/0000-04-00.0", "WD_BLACK SN850X 2000GB"),
                ("/storage/drivetemp-0000-07-00.0", "ST4000DM004-2CV1"),
                ("/storage/drivetemp-0000-07-00.0-2", "WDC WD40EZAZ-00S"),
            ];

        Assert.Equal(expected, drives);
    }

    [Fact]
    public async Task Zenpower_reads_under_the_names_of_the_windows_source()
    {
        await using var source = Machines.NvidiaDesktop().CreateSource();
        await source.GetSensorsAsync();

        var values = await source.ReadByIdAsync(
            [
                "/amdcpu/0/temperature/1", "/amdcpu/0/temperature/2", "/amdcpu/0/temperature/3", "/amdcpu/0/temperature/4",
                "/amdcpu/0/temperature/1000", "/amdcpu/0/temperature/1001",
                "/amdcpu/0/voltage/1", "/amdcpu/0/current/1", "/amdcpu/0/power/11", "/amdcpu/0/power/12",
            ]);

        Assert.Equal(55.25, values["/amdcpu/0/temperature/1"]);
        Assert.Equal(55.25, values["/amdcpu/0/temperature/2"]);
        Assert.Equal(52.5, values["/amdcpu/0/temperature/3"]);
        Assert.Equal(49.75, values["/amdcpu/0/temperature/4"]);
        Assert.Equal(52.5, values["/amdcpu/0/temperature/1000"]);
        Assert.Equal(51.1, values["/amdcpu/0/temperature/1001"]);
        Assert.Equal(1.331, values["/amdcpu/0/voltage/1"]);
        Assert.Equal(21.5, values["/amdcpu/0/current/1"]);
        Assert.Equal(28.6165, values["/amdcpu/0/power/11"]);
        Assert.Equal(9.8917, values["/amdcpu/0/power/12"]);
    }

    [Fact]
    public async Task Power_is_the_energy_since_the_previous_read_over_the_time_since_then()
    {
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        // A first read has nothing to be the difference to.
        Assert.Null(await source.ReadOneAsync(PackagePower));

        // 95 J in one second.
        machine.Time.Advance(TimeSpan.FromSeconds(1));
        machine.Attribute(PackageEnergy, "12095000000");

        Assert.Equal(95, await source.ReadOneAsync(PackagePower));

        // 30.5 J in a quarter of a second.
        machine.Time.Advance(TimeSpan.FromMilliseconds(250));
        machine.Attribute(PackageEnergy, "12125500000");

        Assert.Equal(122, await source.ReadOneAsync(PackagePower));
    }

    [Fact]
    public async Task Each_domain_is_measured_on_its_own_from_the_read_that_first_asked_for_it()
    {
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        await source.ReadAsync([PackagePower]);

        machine.Time.Advance(TimeSpan.FromSeconds(1));
        machine.Attribute(PackageEnergy, "12100000000");
        machine.Attribute("/sys/class/powercap/intel-rapl:0:0/energy_uj", "8060000000");

        var values = await source.ReadByIdAsync([PackagePower, CoresPower]);

        // The cores were not asked for before, so this is their first read.
        Assert.Equal(100, values[PackagePower]);
        Assert.Null(values[CoresPower]);

        machine.Time.Advance(TimeSpan.FromSeconds(2));
        machine.Attribute("/sys/class/powercap/intel-rapl:0:0/energy_uj", "8200000000");

        Assert.Equal(70, await source.ReadOneAsync(CoresPower));
    }

    [Fact]
    public async Task A_counter_that_wrapped_is_carried_over_its_range()
    {
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        // 20 J before the end of the range, which is 65532.610987 J.
        machine.Attribute(PackageEnergy, "65512610987");
        await source.ReadAsync([PackagePower]);

        machine.Time.Advance(TimeSpan.FromSeconds(1));
        machine.Attribute(PackageEnergy, "40000000");

        // 20 J up to the range and 40 J beyond it.
        Assert.Equal(60, await source.ReadOneAsync(PackagePower));
    }

    [Fact]
    public async Task Of_two_zones_that_name_one_package_the_first_is_the_package_power()
    {
        // A package of two dies has a zone per die; there is one "CPU Package" to list them under.
        var machine = Machines.NvidiaDesktop();
        machine.Rapl("intel-rapl:1", "package-0-die-1", 500_000_000, 65_532_610_987, readable: true);
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        Assert.Single(sensors, sensor => sensor.MetricKey == WellKnownMetrics.CpuPower);

        await source.ReadAsync([PackagePower]);
        machine.Time.Advance(TimeSpan.FromSeconds(1));
        machine.Attribute(PackageEnergy, "12050000000");
        machine.Attribute("/sys/class/powercap/intel-rapl:1/energy_uj", "1499000000");

        Assert.Equal(50, await source.ReadOneAsync(PackagePower));
    }

    [Fact]
    public async Task Two_reads_in_the_same_moment_give_the_same_power_and_not_a_division_by_nothing()
    {
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        await source.ReadAsync([PackagePower]);
        machine.Time.Advance(TimeSpan.FromSeconds(1));
        machine.Attribute(PackageEnergy, "12080000000");

        Assert.Equal(80, await source.ReadOneAsync(PackagePower));

        // The clock did not move.
        machine.Attribute(PackageEnergy, "12080000500");

        Assert.Equal(80, await source.ReadOneAsync(PackagePower));

        // The next interval starts where the last counted read ended, so nothing is lost.
        machine.Time.Advance(TimeSpan.FromSeconds(1));
        machine.Attribute(PackageEnergy, "12140000000");

        Assert.Equal(60, await source.ReadOneAsync(PackagePower));
    }

    [Fact]
    public async Task A_counter_that_cannot_be_read_for_a_while_gives_the_mean_over_the_gap_afterwards()
    {
        var machine = Machines.NvidiaDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        await source.ReadAsync([PackagePower]);

        machine.Time.Advance(TimeSpan.FromSeconds(1));
        machine.Files.Fail(PackageEnergy, CapFrameX.Service.Linux.Telemetry.FileSystem.FileReadStatus.Failed);

        Assert.Null(await source.ReadOneAsync(PackagePower));

        machine.Time.Advance(TimeSpan.FromSeconds(1));
        machine.Attribute(PackageEnergy, "12150000000");

        // 150 J over the two seconds since the last read that worked.
        Assert.Equal(75, await source.ReadOneAsync(PackagePower));
    }

    [Fact]
    public async Task Without_the_right_to_read_them_the_counters_are_not_offered_here_either()
    {
        await using var source = Machines.NvidiaDesktop(raplReadable: false).CreateSource();

        var sensors = await source.GetSensorsAsync();

        // zenpower's rails are no package power and stay.
        Assert.DoesNotContain(sensors, sensor => sensor.MetricKey == WellKnownMetrics.CpuPower);
        Assert.Equal(new[] { "/amdcpu/0/power/11", "/amdcpu/0/power/12" }, sensors.Where(sensor => sensor.Type == "power").Select(sensor => sensor.Id));
        Assert.False(source.LowLevelAvailability.IsAvailable);
    }
}
