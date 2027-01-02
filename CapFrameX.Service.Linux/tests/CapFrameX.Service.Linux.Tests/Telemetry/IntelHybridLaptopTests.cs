using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// An Intel hybrid laptop: P-cores and E-cores on coretemp, integrated graphics on i915, RAPL that
/// only root may read, and the chips a laptop adds - battery, thermal zone, WLAN, its own fans.
/// </summary>
public sealed class IntelHybridLaptopTests
{
    [Fact]
    public async Task The_catalogue_lists_the_machine_under_the_names_of_the_windows_source()
    {
        await using var source = Machines.IntelHybridLaptop().CreateSource();

        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                "/intelcpu/0/load/0 | CPU Total | load | % | cpu.load | logged",
                "/intelcpu/0/load/1 | CPU Max | load | % | - | logged",
                "/intelcpu/0/clock/0 | CPU Max | clock | MHz | cpu.clock | logged",
                "/intelcpu/0/clock/1000 | CPU P Max | clock | MHz | - | -",
                "/intelcpu/0/clock/1001 | CPU E Max | clock | MHz | - | -",
                "/intelcpu/0/temperature/1 | CPU Package | temperature | °C | cpu.temp | logged",
                "/intelcpu/0/temperature/1000 | Core Max | temperature | °C | - | -",
                "/intelcpu/0/temperature/1001 | Core Average | temperature | °C | - | -",
                "/gpu-intel/0000-00-02.0/clock/0 | GPU Core | clock | MHz | gpu.clock | logged",
                "/memory/0/data/0 | RAM Used | data | GB | ram.used | -",
                "/memory/0/data/1 | RAM Available | data | GB | - | -",
                "/memory/0/data/5 | RAM Total | data | GB | ram.total | -",
                "/memory/0/load/0 | RAM Usage | load | % | - | -",
                "/memory/0/data/2 | Swap Used | data | GB | - | -",
                "/memory/0/data/3 | Swap Free | data | GB | - | -",
                "/memory/0/load/1 | Swap Usage | load | % | - | -",
                "/battery/bat0/voltage/0 | Voltage #0 | voltage | V | - | -",
                "/battery/bat0/power/1 | Power #1 | power | W | - | -",
                "/nvme/0000-02-00.0/temperature/1 | Composite | temperature | °C | - | -",
                "/network/iwlwifi_1-0000-00-14.3/temperature/1 | Temperature #1 | temperature | °C | - | -",
                "/motherboard/thinkpad_hwmon/temperature/1 | Temperature #1 | temperature | °C | - | -",
                "/motherboard/thinkpad_hwmon/temperature/2 | Temperature #2 | temperature | °C | - | -",
                "/motherboard/thinkpad_hwmon/fan/1 | Fan #1 | fan | RPM | - | -",
                "/motherboard/thinkpad_hwmon/fan/2 | Fan #2 | fan | RPM | - | -",
                "/motherboard/acpitz-thermal_zone0/temperature/1 | Temperature #1 | temperature | °C | - | -",
            ];

        Assert.Equal(expected, Catalogue.Summary(sensors));
    }

    [Fact]
    public async Task The_hardware_is_named_and_sorted_into_its_kinds()
    {
        await using var source = Machines.IntelHybridLaptop().CreateSource();

        var sensors = await source.GetSensorsAsync();

        (string, string, string)[] expected =
            [
                ("/intelcpu/0", "13th Gen Intel Core i7-13700H", "cpu"),
                ("/gpu-intel/0000-00-02.0", "Intel Iris Xe Graphics", "gpu"),
                ("/memory/0", "Memory", "memory"),
                ("/battery/bat0", "BAT0", "battery"),
                ("/nvme/0000-02-00.0", "SKHynix_HFS001TEJ9X115N", "storage"),
                ("/network/iwlwifi_1-0000-00-14.3", "iwlwifi_1", "network"),
                ("/motherboard/thinkpad_hwmon", "thinkpad", "motherboard"),
                ("/motherboard/acpitz-thermal_zone0", "acpitz", "motherboard"),
            ];

        Assert.Equal(expected, sensors.Select(sensor => (sensor.HardwareId, sensor.HardwareName, sensor.HardwareKind)).Distinct());
    }

    [Fact]
    public async Task The_loads_carry_the_core_type_the_kernel_reports()
    {
        await using var source = Machines.IntelHybridLaptop().CreateSource();

        var sensors = await source.GetSensorsAsync();
        var loads = sensors.Where(sensor => sensor is { Type: "load", Topology: not null }).ToList();

        // Six P-cores of two threads, then eight E-cores of one: twenty logical CPUs, fourteen cores.
        Assert.Equal(20, loads.Count);
        Assert.Equal(12, loads.Count(load => load.Topology!.CoreType == "P"));
        Assert.Equal(8, loads.Count(load => load.Topology!.CoreType == "E"));
        Assert.Equal(Enumerable.Range(1, 14), loads.Select(load => load.Topology!.Core).Distinct());

        Assert.Equal("Core #1 P Thread #1", sensors.WithId("/intelcpu/0/load/2").Name);
        Assert.Equal("Core #1 P Thread #2", sensors.WithId("/intelcpu/0/load/3").Name);
        Assert.Equal(new CpuTopology("P", 6, 2), sensors.WithId("/intelcpu/0/load/13").Topology);

        // An E-core has one thread, so its load is the core's and serves the per-core metric.
        var efficient = sensors.WithId("/intelcpu/0/load/14");

        Assert.Equal(("Core #7 E", new CpuTopology("E", 7), WellKnownMetrics.CpuCoreLoad(6)), (efficient.Name, efficient.Topology, efficient.MetricKey));
        Assert.All(loads.Where(load => load.Topology!.Thread is not null), load => Assert.Null(load.MetricKey));
    }

    [Fact]
    public async Task Every_core_has_a_clock_and_a_temperature_under_one_name()
    {
        await using var source = Machines.IntelHybridLaptop().CreateSource();

        var sensors = await source.GetSensorsAsync();
        var clocks = sensors.Where(sensor => sensor is { Type: "clock", Topology: not null }).ToList();
        var temperatures = sensors.Where(sensor => sensor.Type == "temperature" && sensor.Name.StartsWith("Core #", StringComparison.Ordinal)).ToList();

        string[] names = [.. Enumerable.Range(1, 6).Select(core => $"Core #{core} P"), .. Enumerable.Range(7, 8).Select(core => $"Core #{core} E")];

        Assert.Equal(names, clocks.Select(clock => clock.Name));
        Assert.Equal(Enumerable.Range(0, 14).Select(WellKnownMetrics.CpuCoreClock), clocks.Select(clock => clock.MetricKey));

        // coretemp labels a core by the kernel's core id - 0, 4, 8 ... 20, then 24 to 31 - which is
        // matched to the core's number here; the channel number stays the id's.
        Assert.Equal(names, temperatures.Select(temperature => temperature.Name));
        Assert.Equal("/intelcpu/0/temperature/6", temperatures[1].Id);
        Assert.Equal("/intelcpu/0/temperature/26", temperatures[6].Id);

        // A place in the processor is for loads and clocks, as on Windows.
        Assert.All(temperatures, temperature => Assert.Null(temperature.Topology));
    }

    [Fact]
    public async Task Each_type_of_core_has_its_highest_clock_which_a_design_is_bound_to()
    {
        var machine = Machines.IntelHybridLaptop();
        machine.Attribute("/sys/devices/system/cpu/cpu3/cpufreq/scaling_cur_freq", "4700000");
        machine.Attribute("/sys/devices/system/cpu/cpu15/cpufreq/scaling_cur_freq", "3600000");
        await using var source = machine.CreateSource();
        var sensors = await source.GetSensorsAsync();

        var values = await source.ReadByIdAsync(["/intelcpu/0/clock/0", "/intelcpu/0/clock/1000", "/intelcpu/0/clock/1001"]);

        Assert.Equal((4700d, 4700d, 3600d), (values["/intelcpu/0/clock/0"], values["/intelcpu/0/clock/1000"], values["/intelcpu/0/clock/1001"]));
        Assert.Empty(OverlayBinding.Create(["cpuPCoreClock", "cpuECoreClock"], sensors, FrameMetrics.None, null).UnboundKeys);
    }

    [Fact]
    public async Task The_temperatures_of_the_cores_have_a_maximum_and_an_average()
    {
        var machine = Machines.IntelHybridLaptop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        var values = await source.ReadByIdAsync(["/intelcpu/0/temperature/1", "/intelcpu/0/temperature/2", "/intelcpu/0/temperature/33", "/intelcpu/0/temperature/1000", "/intelcpu/0/temperature/1001"]);

        Assert.Equal(61, values["/intelcpu/0/temperature/1"]);
        Assert.Equal(55, values["/intelcpu/0/temperature/2"]);
        Assert.Equal(58.1, values["/intelcpu/0/temperature/33"]);
        Assert.Equal(58.1, values["/intelcpu/0/temperature/1000"]);
        Assert.Equal(57, values["/intelcpu/0/temperature/1001"]);
    }

    [Fact]
    public async Task The_integrated_gpu_has_its_clock_and_nothing_the_kernel_does_not_publish()
    {
        var machine = Machines.IntelHybridLaptop();
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();
        var graphics = sensors.Where(sensor => sensor.HardwareKind == SensorHardwareKinds.Gpu).ToList();

        // i915 has no hwmon chip for integrated graphics, and its load is in performance counters.
        var clock = Assert.Single(graphics);

        Assert.Equal(1250, await source.ReadOneAsync(clock.Id));
        Assert.Equal(1, machine.Files.ReadCount($"{Machines.IntelIntegrated}/drm/card0/gt/gt0/rps_act_freq_mhz"));
        Assert.Contains(source.Readers, reader => reader is { Reader: "gpu", Subject: "Intel Iris Xe Graphics", Availability.IsAvailable: true });
    }

    [Fact]
    public async Task The_package_power_is_missing_with_the_reason_and_the_mmio_zone_is_not_a_second_package()
    {
        var machine = Machines.IntelHybridLaptop();
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        Assert.DoesNotContain(sensors, sensor => sensor is { HardwareKind: "cpu", Type: "power" });
        Assert.False(source.LowLevelAvailability.IsAvailable);
        Assert.Contains("only root", source.LowLevelAvailability.Reason);
        Assert.Contains("/sys/class/powercap/intel-rapl:0/energy_uj", source.LowLevelAvailability.Reason);
        Assert.DoesNotContain(machine.Files.Reads, path => path.Contains("intel-rapl-mmio", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Run_as_root_the_same_machine_offers_every_rapl_domain_under_intels_names()
    {
        var machine = Machines.IntelHybridLaptop();

        foreach (var zone in new[] { "intel-rapl:0", "intel-rapl:0:0", "intel-rapl:0:1", "intel-rapl:1", "intel-rapl-mmio:0" })
        {
            machine.Attribute($"/sys/class/powercap/{zone}/energy_uj", "1000000");
        }

        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                "/intelcpu/0/power/0 | CPU Package | power | W | cpu.power | logged",
                "/intelcpu/0/power/1 | CPU Cores | power | W | - | -",
                "/intelcpu/0/power/2 | CPU Graphics | power | W | - | -",
                "/intelcpu/0/power/4 | CPU Platform | power | W | - | -",
            ];

        Assert.Equal(expected, sensors.Where(sensor => sensor.Type == "power" && sensor.HardwareKind == "cpu").Select(Catalogue.Line));
        Assert.True(source.LowLevelAvailability.IsAvailable);
    }

    [Fact]
    public async Task Each_rapl_domain_is_measured_on_its_own_from_the_read_that_first_asked_for_it()
    {
        const string Package = "/sys/class/powercap/intel-rapl:0/energy_uj";
        const string Cores = "/sys/class/powercap/intel-rapl:0:0/energy_uj";
        var machine = Machines.IntelHybridLaptop();
        machine.Attribute(Package, "12000000000");
        machine.Attribute(Cores, "8000000000");
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        await source.ReadAsync(["/intelcpu/0/power/0"]);

        machine.Time.Advance(TimeSpan.FromSeconds(1));
        machine.Attribute(Package, "12100000000");
        machine.Attribute(Cores, "8060000000");

        var values = await source.ReadByIdAsync(["/intelcpu/0/power/0", "/intelcpu/0/power/1"]);

        // The cores were not asked for before, so this is their first read.
        Assert.Equal(100, values["/intelcpu/0/power/0"]);
        Assert.Null(values["/intelcpu/0/power/1"]);

        machine.Time.Advance(TimeSpan.FromSeconds(2));
        machine.Attribute(Cores, "8200000000");

        Assert.Equal(70, await source.ReadOneAsync("/intelcpu/0/power/1"));
    }

    [Fact]
    public async Task The_laptops_own_chips_read_in_their_units()
    {
        await using var source = Machines.IntelHybridLaptop().CreateSource();
        var sensors = await source.GetSensorsAsync();

        var values = await source.ReadByIdAsync(sensors.Select(sensor => sensor.Id));

        Assert.Equal(12.154, values["/battery/bat0/voltage/0"]);
        Assert.Equal(18.76, values["/battery/bat0/power/1"]);
        Assert.Equal(47, values["/motherboard/acpitz-thermal_zone0/temperature/1"]);
        Assert.Equal(41, values["/network/iwlwifi_1-0000-00-14.3/temperature/1"]);
        Assert.Equal(2840, values["/motherboard/thinkpad_hwmon/fan/1"]);
        Assert.Equal(6.371, values["/memory/0/data/0"]);
        Assert.Equal(1, values["/memory/0/data/2"]);
        Assert.Equal(25, values["/memory/0/load/1"]);
    }

    [Fact]
    public async Task What_a_driver_labels_is_not_taken_for_a_well_known_sensor()
    {
        var machine = Machines.IntelHybridLaptop();

        // A board driver may call its channels anything, also what the processor's sensors are called.
        machine.Hwmon(
            "/sys/devices/platform/asus-ec-sensors",
            "asusec",
            ("temp1_input", "44000"),
            ("temp1_label", "CPU Package"),
            ("power1_input", "65000000"),
            ("power1_label", "CPU Package"),
            ("temp2_input", "39000"),
            ("temp2_label", "GPU Core"));

        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();
        var board = sensors.Where(sensor => sensor.HardwareId == "/motherboard/asusec-asus-ec-sensors").ToList();

        Assert.Equal(new[] { "Mainboard CPU Package", "Mainboard GPU Core", "Mainboard CPU Package" }, board.Select(sensor => sensor.Name));
        Assert.All(board, sensor => Assert.Null(sensor.MetricKey));
        Assert.All(board, sensor => Assert.False(sensor.LoggedByDefault));
        Assert.Single(sensors, sensor => sensor.MetricKey == WellKnownMetrics.CpuTemperature);
    }
}
