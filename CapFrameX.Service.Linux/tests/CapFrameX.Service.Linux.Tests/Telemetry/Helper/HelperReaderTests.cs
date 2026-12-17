using CapFrameX.Service.Linux.Telemetry.Helper;

namespace CapFrameX.Service.Linux.Tests.Telemetry.Helper;

/// <summary>
/// What the readers do with the telemetry helper: the processor's RAPL powers where the service may
/// not read the powercap files, the Intel GPU's load from its PMU and the integrated GPU's power -
/// and every way of not having it.
/// </summary>
public sealed class HelperReaderTests
{
    private const string Cpu = "/intelcpu/0";
    private const string Package = Cpu + "/power/0";
    private const string Gpu = "/gpu-intel/0000-00-02.0";
    private const string IntegratedAddress = "0000:00:02.0";

    private static readonly HelperValueKey PackageEnergy = HelperValueKey.Rapl(0, "energy-pkg");
    private static readonly HelperValueKey GraphicsEnergy = HelperValueKey.Rapl(0, "energy-gpu");

    // ---- RAPL ---------------------------------------------------------------------------------

    [Fact]
    public async Task With_the_helper_the_powers_are_listed_under_the_ids_and_names_the_powercap_files_give_them()
    {
        var helper = new FakeTelemetryHelper();
        await using var source = Machines.IntelHybridLaptop().PerfPower().CreateSource(helper);

        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                $"{Package} | CPU Package | power | W | cpu.power | logged",
                $"{Cpu}/power/1 | CPU Cores | power | W | - | -",
                $"{Cpu}/power/2 | CPU Graphics | power | W | - | -",
                $"{Cpu}/power/4 | CPU Platform | power | W | - | -",
            ];

        Assert.Equal(expected, sensors.Where(sensor => sensor.Type == "power" && sensor.HardwareId == Cpu).Select(Catalogue.Line));

        // The same ids the counters give when the service may read them itself.
        var readable = Machines.IntelHybridLaptop().PerfPower();

        foreach (var zone in new[] { "intel-rapl:0", "intel-rapl:0:0", "intel-rapl:0:1", "intel-rapl:1" })
        {
            readable.Attribute($"/sys/class/powercap/{zone}/energy_uj", "1000000");
        }

        await using var powercap = readable.CreateSource(new FakeTelemetryHelper());

        Assert.Equal(expected, (await powercap.GetSensorsAsync()).Where(sensor => sensor.Type == "power" && sensor.HardwareId == Cpu).Select(Catalogue.Line));
    }

    [Fact]
    public async Task Listing_the_sensors_and_asking_for_the_low_level_access_never_ask_the_helper()
    {
        var helper = new FakeTelemetryHelper();
        await using var source = Machines.IntelHybridLaptop().PerfPower().PerfI915().CreateSource(helper);

        Assert.True(source.LowLevelAvailability.IsAvailable);
        await source.GetSensorsAsync();
        Assert.True(source.LowLevelAvailability.IsAvailable);
        _ = source.Description;

        Assert.Empty(helper.Reads);
    }

    [Fact]
    public async Task A_power_is_what_the_helper_reads()
    {
        var helper = new FakeTelemetryHelper();
        helper.Values[PackageEnergy] = 18.52;
        await using var source = Machines.IntelHybridLaptop().PerfPower().CreateSource(helper);
        await source.GetSensorsAsync();

        Assert.Equal(18.52, await source.ReadOneAsync(Package));
        Assert.Equal([PackageEnergy], helper.Reads);
    }

    [Fact]
    public async Task Where_the_service_may_read_the_powercap_files_the_helper_is_not_asked()
    {
        var helper = new FakeTelemetryHelper();
        var machine = Machines.IntelHybridLaptop().PerfPower();
        const string Energy = "/sys/class/powercap/intel-rapl:0/energy_uj";
        machine.Attribute(Energy, "1000000");
        await using var source = machine.CreateSource(helper);
        await source.GetSensorsAsync();

        await source.ReadOneAsync(Package);
        machine.Time.Advance(TimeSpan.FromSeconds(1));
        machine.Attribute(Energy, "13000000");

        Assert.Equal(12.0, await source.ReadOneAsync(Package));
        Assert.Empty(helper.Reads);
        Assert.True(source.LowLevelAvailability.IsAvailable);
    }

    [Fact]
    public async Task Without_the_helper_the_package_power_is_not_offered_and_the_reason_names_it()
    {
        await using var source = Machines.IntelHybridLaptop().PerfPower().CreateSource(new FakeTelemetryHelper { IsInstalled = false, State = HelperState.NotInstalled });

        var sensors = await source.GetSensorsAsync();

        Assert.DoesNotContain(sensors, sensor => sensor.Type == "power" && sensor.HardwareId == Cpu);
        Assert.False(source.LowLevelAvailability.IsAvailable);
        Assert.StartsWith(
            "CPU package power needs the telemetry helper (capframex-telemetry-helper), which is not installed: the kernel lets only root read the RAPL energy counters (/sys/class/powercap/intel-rapl:0/energy_uj)",
            source.LowLevelAvailability.Reason);
        Assert.Equal(source.LowLevelAvailability, source.Readers.Single(reader => reader.Reader == "cpu.power").Availability);
    }

    [Fact]
    public async Task A_helper_that_did_not_answer_is_the_reason_with_what_the_connection_said()
    {
        var helper = new FakeTelemetryHelper();
        await using var source = Machines.IntelHybridLaptop().PerfPower().CreateSource(helper);
        await source.GetSensorsAsync();

        Assert.True(source.LowLevelAvailability.IsAvailable);

        // The connection fails after the discovery: the sensors stay, the availability follows.
        helper.Failing("nothing listens on its socket /run/capframex-telemetry-helper/1000/helper.sock: its socket unit is stopped");

        Assert.False(source.LowLevelAvailability.IsAvailable);
        Assert.Equal(
            "CPU package power needs the telemetry helper (capframex-telemetry-helper), which did not answer: nothing listens on its socket /run/capframex-telemetry-helper/1000/helper.sock: its socket unit is stopped.",
            source.LowLevelAvailability.Reason);
        Assert.Contains((await source.GetSensorsAsync()), sensor => sensor.Id == Package);
    }

    [Fact]
    public async Task Without_a_package_domain_in_perf_the_helper_cannot_stand_in()
    {
        await using var source = Machines.IntelHybridLaptop().PerfPower("0", "energy-cores").CreateSource(new FakeTelemetryHelper());

        var sensors = await source.GetSensorsAsync();

        Assert.DoesNotContain(sensors, sensor => sensor.Type == "power" && sensor.HardwareId == Cpu);
        Assert.Contains("perf's power PMU has no energy-pkg event", source.LowLevelAvailability.Reason);
    }

    [Fact]
    public async Task A_machine_without_any_rapl_counters_says_so_whatever_the_helper()
    {
        await using var bare = Bare().CreateSource(new FakeTelemetryHelper());
        await bare.GetSensorsAsync();

        Assert.Contains("no RAPL energy counters", bare.LowLevelAvailability.Reason);

        static LinuxMachine Bare()
        {
            var machine = new LinuxMachine();
            machine.Processor("GenuineIntel", "Intel(R) Core(TM) i5-12600HX", [new SimulatedCore(0, [0])]);
            machine.CpuTimes((0, 100, 900));
            return machine;
        }
    }

    [Fact]
    public async Task Two_packages_have_a_power_each_and_one_platform()
    {
        var machine = new LinuxMachine();
        machine.Processor("GenuineIntel", "Intel(R) Xeon(R) w9-3495X", [new SimulatedCore(0, [0])], package: 0);
        machine.Processor("GenuineIntel", "Intel(R) Xeon(R) w9-3495X", [new SimulatedCore(0, [1])], package: 1);
        machine.CpuTimes((0, 100, 900), (1, 100, 900));
        machine.PerfPower("0-1", "energy-pkg", "energy-ram", "energy-psys");

        await using var source = machine.CreateSource(new FakeTelemetryHelper());
        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                "/intelcpu/0/power/0 | CPU Package",
                "/intelcpu/1/power/0 | CPU Package",
                "/intelcpu/0/power/3 | CPU Memory",
                "/intelcpu/1/power/3 | CPU Memory",
                "/intelcpu/0/power/4 | CPU Platform",
            ];

        Assert.Equal(expected, sensors.Where(sensor => sensor.Type == "power").Select(sensor => $"{sensor.Id} | {sensor.Name}"));
    }

    // ---- the Intel GPU ------------------------------------------------------------------------

    [Fact]
    public async Task With_the_helper_the_integrated_gpu_has_its_loads_and_its_power()
    {
        await using var source = Machines.IntelHybridLaptop().PerfPower().PerfI915().CreateSource(new FakeTelemetryHelper());

        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                $"{Gpu}/load/0 | GPU Core | load | % | gpu.load | logged",
                $"{Gpu}/load/1 | GPU Computing | load | % | - | -",
                $"{Gpu}/load/2 | GPU Media Engine | load | % | - | -",
                $"{Gpu}/clock/0 | GPU Core | clock | MHz | gpu.clock | logged",
                $"{Gpu}/power/0 | GPU Power | power | W | gpu.power | -",
            ];

        Assert.Equal(expected, sensors.Where(sensor => sensor.HardwareId == Gpu).Select(Catalogue.Line));
    }

    [Fact]
    public async Task The_loads_combine_the_engines_by_class()
    {
        var helper = new FakeTelemetryHelper();
        helper.Values[Engine("rcs0-busy")] = 73.1;
        helper.Values[Engine("bcs0-busy")] = 2.0;
        helper.Values[Engine("vcs0-busy")] = 60.0;
        helper.Values[Engine("vcs1-busy")] = 20.0;
        helper.Values[Engine("vecs0-busy")] = 5.0;
        helper.Values[GraphicsEnergy] = 4.49;

        await using var source = Machines.IntelHybridLaptop().PerfPower().PerfI915().CreateSource(helper);
        await source.GetSensorsAsync();

        var values = await source.ReadByIdAsync([$"{Gpu}/load/0", $"{Gpu}/load/1", $"{Gpu}/load/2", $"{Gpu}/power/0", $"{Cpu}/power/2"]);

        // The two video engines are one class at their mean; the busiest class is the GPU's load.
        Assert.Equal(73.1, values[$"{Gpu}/load/0"]);
        Assert.Equal(73.1, values[$"{Gpu}/load/1"]);
        Assert.Equal(40.0, values[$"{Gpu}/load/2"]);

        // The graphics domain is both the integrated GPU's power and the processor's "CPU Graphics".
        Assert.Equal(4.49, values[$"{Gpu}/power/0"]);
        Assert.Equal(4.49, values[$"{Cpu}/power/2"]);

        // Each engine once per read, whatever number of sensors it serves.
        Assert.Equal(5, helper.Reads.Count(key => key.Source == HelperValueSource.I915));
        Assert.DoesNotContain(helper.Reads, key => key.Name.EndsWith("-wait", StringComparison.Ordinal));
    }

    [Fact]
    public async Task While_the_helper_has_no_value_yet_the_drm_clients_are_not_asked()
    {
        var machine = LaptopWithClients().PerfI915();
        var helper = new FakeTelemetryHelper { State = HelperState.Answering };
        await using var source = machine.CreateSource(helper);
        await source.GetSensorsAsync();

        await source.ReadOneAsync($"{Gpu}/load/0");
        machine.Time.Advance(TimeSpan.FromSeconds(1));
        Client(machine, 2_000_000_000);

        // The clients' times would read 100 %; the helper's first values are still to come.
        Assert.Null(await source.ReadOneAsync($"{Gpu}/load/0"));
    }

    [Fact]
    public async Task A_helper_that_stops_answering_leaves_the_load_to_the_drm_clients()
    {
        var machine = LaptopWithClients().PerfI915();
        var helper = new FakeTelemetryHelper().Failing("the connection broke: Connection reset by peer");
        await using var source = machine.CreateSource(helper);
        await source.GetSensorsAsync();

        await source.ReadOneAsync($"{Gpu}/load/0");
        machine.Time.Advance(TimeSpan.FromSeconds(1));
        Client(machine, 1_500_000_000);

        Assert.Equal(50.0, await source.ReadOneAsync($"{Gpu}/load/0"));
    }

    [Fact]
    public async Task Without_the_helper_the_drm_clients_are_the_source_and_the_integrated_gpu_has_no_power()
    {
        var machine = LaptopWithClients().PerfPower().PerfI915();
        var helper = new FakeTelemetryHelper { IsInstalled = false, State = HelperState.NotInstalled };
        await using var source = machine.CreateSource(helper);
        var sensors = await source.GetSensorsAsync();

        Assert.DoesNotContain(sensors, sensor => sensor.Id == $"{Gpu}/power/0");

        await source.ReadOneAsync($"{Gpu}/load/0");
        machine.Time.Advance(TimeSpan.FromSeconds(1));
        Client(machine, 1_250_000_000);

        Assert.Equal(25.0, await source.ReadOneAsync($"{Gpu}/load/0"));
        Assert.Empty(helper.Reads);
    }

    [Fact]
    public async Task A_gpu_without_a_pmu_keeps_the_drm_clients_with_the_helper_installed()
    {
        var machine = LaptopWithClients().PerfPower();
        var helper = new FakeTelemetryHelper();
        await using var source = machine.CreateSource(helper);
        await source.GetSensorsAsync();

        await source.ReadOneAsync($"{Gpu}/load/0");
        machine.Time.Advance(TimeSpan.FromSeconds(1));
        Client(machine, 1_250_000_000);

        Assert.Equal(25.0, await source.ReadOneAsync($"{Gpu}/load/0"));
        Assert.DoesNotContain(helper.Reads, key => key.Source != HelperValueSource.Rapl);
    }

    [Fact]
    public async Task An_xe_card_is_read_through_its_own_pmu_and_has_no_rapl_power()
    {
        const string Address = "0000:03:00.0";
        const string Card = "/gpu-intel/0000-03-00.0";

        var machine = Machines.IntelHybridLaptop().PerfPower().PerfXe(Address);
        machine.GraphicsCard("/sys/devices/pci0000:00/0000:00:01.0/0000:01:00.0/0000:02:01.0/0000:03:00.0", "xe", 0x8086, 0xe20b, 0x00);

        var helper = new FakeTelemetryHelper();
        helper.Values[HelperValueKey.Gpu(HelperValueSource.Xe, Address, "rcs0-busy")] = 96.4;
        helper.Values[HelperValueKey.Gpu(HelperValueSource.Xe, Address, "ccs0-busy")] = null;
        helper.Values[HelperValueKey.Gpu(HelperValueSource.Xe, Address, "vcs0-busy")] = 12.0;

        await using var source = machine.CreateSource(helper);
        var sensors = await source.GetSensorsAsync();

        Assert.DoesNotContain(sensors, sensor => sensor.Id == $"{Card}/power/0" && sensor.Name == "GPU Power");

        var values = await source.ReadByIdAsync([$"{Card}/load/0", $"{Card}/load/1", $"{Card}/load/2"]);

        Assert.Equal(96.4, values[$"{Card}/load/0"]);
        Assert.Equal(96.4, values[$"{Card}/load/1"]);
        Assert.Equal(12.0, values[$"{Card}/load/2"]);
    }

    [Fact]
    public async Task The_description_names_the_helper_where_it_is_installed()
    {
        await using var with = Machines.IntelHybridLaptop().PerfPower().CreateSource(new FakeTelemetryHelper());
        await using var without = Machines.IntelHybridLaptop().PerfPower().CreateSource(new FakeTelemetryHelper { IsInstalled = false });

        await with.GetSensorsAsync();
        await without.GetSensorsAsync();

        Assert.EndsWith(", telemetry helper", with.Description);
        Assert.DoesNotContain("helper", without.Description);
    }

    [Fact]
    public async Task The_source_disposes_its_helper()
    {
        var helper = new FakeTelemetryHelper();
        var source = Machines.IntelHybridLaptop().CreateSource(helper);

        await source.DisposeAsync();

        Assert.True(helper.Disposed);
    }

    private static HelperValueKey Engine(string name) => HelperValueKey.Gpu(HelperValueSource.I915, IntegratedAddress, name);

    /// <summary>The laptop with /proc, and one client of the integrated GPU that rendered for a second.</summary>
    private static LinuxMachine LaptopWithClients()
    {
        var machine = Machines.IntelHybridLaptop();

        machine.Files.CreateDirectory("/proc/self/fdinfo");
        Client(machine, 1_000_000_000);

        return machine;
    }

    private static void Client(LinuxMachine machine, long render)
    {
        machine.Files.Link("/proc/2343/fd/67", "/dev/dri/renderD128");
        machine.Text(
            "/proc/2343/fdinfo/67",
            "drm-driver:\ti915",
            "drm-client-id:\t59",
            $"drm-pdev:\t{IntegratedAddress}",
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"drm-engine-render:\t{render} ns"));
    }
}
