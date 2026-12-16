using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// The processor's readings: loads from the tick counters, clocks from cpufreq, the core types of
/// hybrid processors, and the temperature names of the AMD drivers.
/// </summary>
public sealed class CpuReadingTests
{
    private const string Total = "/amdcpu/0/load/0";
    private const string Busiest = "/amdcpu/0/load/1";
    private const string FirstThread = "/amdcpu/0/load/2";
    private const string SecondCore = "/amdcpu/0/load/3";

    /// <summary>Every CPU of the AMD desktop the given ticks further than the fixture starts with.</summary>
    private static (int Cpu, long Busy, long Idle)[] Ticks(Func<int, (long Busy, long Idle)> since) =>
        [.. Enumerable.Range(0, 16).Select(cpu => (cpu, 10_000 + since(cpu).Busy, 90_000 + since(cpu).Idle))];

    [Fact]
    public async Task A_first_read_has_no_load_and_the_second_has_the_share_of_the_time_between_them()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        var first = await source.ReadByIdAsync([Total, Busiest, FirstThread, SecondCore]);

        Assert.All(first.Values, value => Assert.Null(value));

        // cpu0 was busy for half of its hundred ticks, every other CPU for a tenth.
        machine.CpuTimes(Ticks(cpu => cpu == 0 ? (50, 50) : (10, 90)));

        var second = await source.ReadByIdAsync([Total, Busiest, FirstThread, SecondCore]);

        Assert.Equal(50, second[FirstThread]);
        Assert.Equal(10, second[SecondCore]);
        Assert.Equal(50, second[Busiest]);

        // 200 busy ticks of 1600.
        Assert.Equal(12.5, second[Total]);
    }

    [Fact]
    public async Task A_load_covers_the_time_since_the_previous_read_whatever_that_read_asked_for()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        await source.ReadAsync([Total]);

        machine.CpuTimes(Ticks(_ => (40, 60)));
        await source.ReadAsync([Total]);

        machine.CpuTimes(Ticks(_ => (40 + 75, 60 + 25)));

        // Not asked for before, and still the last interval alone: 75 of 100 ticks.
        Assert.Equal(75, await source.ReadOneAsync(FirstThread));
    }

    [Fact]
    public async Task Two_reads_within_one_tick_repeat_the_load_instead_of_losing_it()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        await source.ReadAsync([Total]);
        machine.CpuTimes(Ticks(_ => (30, 70)));

        Assert.Equal(30, await source.ReadOneAsync(Total));
        Assert.Equal(30, await source.ReadOneAsync(Total));

        machine.CpuTimes(Ticks(_ => (30 + 5, 70 + 5)));

        Assert.Equal(50, await source.ReadOneAsync(Total));
    }

    [Fact]
    public async Task Time_spent_waiting_for_io_is_idle_and_stolen_time_is_not()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        // user nice system idle iowait irq softirq steal guest guest_nice
        machine.Text("/proc/stat", "cpu  0 0 0 0 0 0 0 0 0 0", "cpu0 1000 0 500 8000 500 0 0 0 0 0", "intr 0");
        await source.ReadAsync([FirstThread]);

        // 10 user, 5 nice, 5 system, 50 idle, 20 iowait, 2 irq, 3 softirq, 5 steal; the guest time is part of user.
        machine.Text("/proc/stat", "cpu  0 0 0 0 0 0 0 0 0 0", "cpu0 1010 5 505 8050 520 2 3 5 10 0", "intr 0");

        // 30 of 100 ticks were neither idle nor waiting.
        Assert.Equal(30, await source.ReadOneAsync(FirstThread));

        // The other CPUs are not in the file any more: no value, and no failure.
        Assert.Null(await source.ReadOneAsync(SecondCore));
    }

    [Fact]
    public async Task Without_the_file_there_is_no_load_and_with_it_back_the_loads_resume()
    {
        var machine = Machines.AmdDesktop();
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();
        await source.ReadAsync([Total]);

        machine.Files.Delete("/proc/stat");

        Assert.Null(await source.ReadOneAsync(Total));

        machine.CpuTimes(Ticks(_ => (20, 80)));

        Assert.Equal(20, await source.ReadOneAsync(Total));
    }

    [Fact]
    public async Task A_cores_clock_is_the_higher_of_its_threads_and_the_processors_the_highest_of_all()
    {
        var machine = Machines.AmdDesktop();
        machine.Attribute("/sys/devices/system/cpu/cpu0/cpufreq/scaling_cur_freq", "4484277");
        machine.Attribute("/sys/devices/system/cpu/cpu8/cpufreq/scaling_cur_freq", "5050000");
        machine.Attribute("/sys/devices/system/cpu/cpu3/cpufreq/scaling_cur_freq", "545123");
        machine.Attribute("/sys/devices/system/cpu/cpu11/cpufreq/scaling_cur_freq", "544000");
        await using var source = machine.CreateSource();
        await source.GetSensorsAsync();

        var values = await source.ReadByIdAsync(["/amdcpu/0/clock/0", "/amdcpu/0/clock/1", "/amdcpu/0/clock/2", "/amdcpu/0/clock/4"]);

        // Kilohertz in, megahertz out.
        Assert.Equal(5050, values["/amdcpu/0/clock/0"]);
        Assert.Equal(5050, values["/amdcpu/0/clock/1"]);
        Assert.Equal(3000, values["/amdcpu/0/clock/2"]);
        Assert.Equal(545.123, values["/amdcpu/0/clock/4"]);
    }

    [Fact]
    public async Task A_machine_without_frequency_scaling_has_loads_and_no_clocks()
    {
        var machine = new LinuxMachine();
        machine.Processor("AuthenticAMD", "AMD EPYC 7B13", [new SimulatedCore(0, [0]), new SimulatedCore(1, [1])], frequencies: false);
        machine.CpuTimes((0, 100, 900), (1, 100, 900));
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        Assert.DoesNotContain(sensors, sensor => sensor.Type == "clock");
        Assert.Equal(new[] { "CPU Total", "CPU Max", "Core #1", "Core #2" }, sensors.Select(sensor => sensor.Name));

        // One thread per core: the load is the core's and serves the per-core metric.
        Assert.Equal(WellKnownMetrics.CpuCoreLoad(1), sensors[3].MetricKey);
        Assert.Equal(new CpuTopology(string.Empty, 2), sensors[3].Topology);
    }

    [Fact]
    public async Task Each_socket_is_a_processor_with_its_own_total_and_its_own_core_numbers()
    {
        var machine = new LinuxMachine();
        machine.Processor("GenuineIntel", "Intel(R) Xeon(R) Gold 6248R CPU @ 3.00GHz", [new SimulatedCore(0, [0, 4]), new SimulatedCore(1, [1, 5])], package: 0);
        machine.Processor("GenuineIntel", "Intel(R) Xeon(R) Gold 6248R CPU @ 3.00GHz", [new SimulatedCore(0, [2, 6]), new SimulatedCore(1, [3, 7])], package: 1);
        machine.CpuTimes([.. Enumerable.Range(0, 8).Select(cpu => (cpu, 1_000L, 9_000L))]);
        machine.Hwmon("/sys/devices/platform/coretemp.0", "coretemp", ("temp1_input", "50000"), ("temp1_label", "Package id 0"), ("temp2_input", "48000"), ("temp2_label", "Core 0"));
        machine.Hwmon("/sys/devices/platform/coretemp.1", "coretemp", ("temp1_input", "70000"), ("temp1_label", "Package id 1"), ("temp3_input", "66000"), ("temp3_label", "Core 1"));
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        Assert.Equal(
            new[] { ("/intelcpu/0", "Intel Xeon Gold 6248R"), ("/intelcpu/1", "Intel Xeon Gold 6248R") },
            sensors.Select(sensor => (sensor.HardwareId, sensor.HardwareName)).Distinct());
        Assert.Equal("Core #2 Thread #2", sensors.WithId("/intelcpu/1/load/9").Name);
        Assert.Equal("Core #2", sensors.WithId("/intelcpu/1/temperature/3").Name);

        await source.ReadAsync(["/intelcpu/0/load/0"]);

        // The second socket works, the first idles.
        machine.CpuTimes([.. Enumerable.Range(0, 8).Select(cpu => cpu is 2 or 3 or 6 or 7 ? (cpu, 1_090L, 9_010L) : (cpu, 1_000L, 9_100L))]);

        var values = await source.ReadByIdAsync(["/intelcpu/0/load/0", "/intelcpu/1/load/0", "/intelcpu/0/temperature/1", "/intelcpu/1/temperature/1"]);

        Assert.Equal(0, values["/intelcpu/0/load/0"]);
        Assert.Equal(90, values["/intelcpu/1/load/0"]);
        Assert.Equal(50, values["/intelcpu/0/temperature/1"]);
        Assert.Equal(70, values["/intelcpu/1/temperature/1"]);
    }

    [Fact]
    public async Task An_efficiency_core_outside_the_shared_cache_is_a_low_power_one()
    {
        // Meteor Lake in small: a P-core, two E-cores on the compute tile's cache, two E-cores
        // without a third-level cache on the SoC tile.
        var machine = new LinuxMachine();
        machine.Processor(
            "GenuineIntel",
            "Intel(R) Core(TM) Ultra 7 155H",
            [
                new SimulatedCore(0, [0, 1]),
                new SimulatedCore(8, [2]),
                new SimulatedCore(9, [3]),
                new SimulatedCore(32, [4], SharesThirdLevelCache: false),
                new SimulatedCore(33, [5], SharesThirdLevelCache: false),
            ],
            caches: true);
        machine.Attribute("/sys/devices/cpu_core/cpus", "0-1");
        machine.Attribute("/sys/devices/cpu_atom/cpus", "2-5");
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();
        var clocks = sensors.Where(sensor => sensor is { Type: "clock", Topology: not null }).ToList();

        Assert.Equal(new[] { "Core #1 P", "Core #2 E", "Core #3 E", "Core #4 LPE", "Core #5 LPE" }, clocks.Select(clock => clock.Name));
        Assert.Equal(new CpuTopology("LPE", 5), clocks[4].Topology);
        Assert.Equal("Intel Core Ultra 7 155H", clocks[0].HardwareName);
    }

    [Fact]
    public async Task The_kernels_own_group_of_low_power_cores_counts_without_looking_at_caches()
    {
        var machine = new LinuxMachine();
        machine.Processor("GenuineIntel", "Intel(R) Core(TM) Ultra 5 225H", [new SimulatedCore(0, [0]), new SimulatedCore(8, [1]), new SimulatedCore(32, [2])]);
        machine.Attribute("/sys/devices/cpu_core/cpus", "0");
        machine.Attribute("/sys/devices/cpu_atom/cpus", "1");
        machine.Attribute("/sys/devices/cpu_lowpower/cpus", "2");
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        // No cache directories in this machine: an E-core is not renamed on a guess.
        Assert.Equal(
            new[] { "Core #1 P", "Core #2 E", "Core #3 LPE" },
            sensors.Where(sensor => sensor is { Type: "clock", Topology: not null }).Select(sensor => sensor.Name));
    }

    [Fact]
    public async Task A_hybrid_processor_whose_efficiency_cores_are_off_has_cores_that_are_all_alike()
    {
        var machine = new LinuxMachine();
        machine.Processor("GenuineIntel", "12th Gen Intel(R) Core(TM) i5-12600K", [new SimulatedCore(0, [0, 1]), new SimulatedCore(4, [2, 3])]);
        machine.Attribute("/sys/devices/cpu_core/cpus", "0-3");
        machine.CpuTimes((0, 100, 900), (1, 100, 900), (2, 100, 900), (3, 100, 900));
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        Assert.All(sensors.Where(sensor => sensor.Topology is not null), sensor => Assert.Equal(string.Empty, sensor.Topology!.CoreType));
        Assert.Contains(sensors, sensor => sensor.Name == "Core #2 Thread #1");
    }

    [Fact]
    public async Task K10temp_with_an_offset_shows_both_temperatures_as_windows_names_them()
    {
        // A Threadripper 2950X: Tctl is reported 27 degrees high, so the driver adds Tdie.
        var machine = new LinuxMachine();
        machine.Processor("AuthenticAMD", "AMD Ryzen Threadripper 2950X 16-Core Processor", [new SimulatedCore(0, [0, 1])]);
        machine.Hwmon(
            Machines.AmdCpuDevice,
            "k10temp",
            ("temp1_input", "77000"),
            ("temp1_label", "Tctl"),
            ("temp2_input", "50000"),
            ("temp2_label", "Tdie"));
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                "/amdcpu/0/temperature/1 | CPU (Tctl) | temperature | °C | - | -",
                "/amdcpu/0/temperature/2 | CPU (Tdie) | temperature | °C | - | -",
            ];

        // Neither serves the CPU temperature, as on Windows: its mapping names only the package's.
        Assert.Equal(expected, sensors.Where(sensor => sensor.Type == "temperature").Select(Catalogue.Line));
        Assert.Equal("AMD Ryzen Threadripper 2950X", sensors[0].HardwareName);
    }

    [Fact]
    public async Task A_processor_before_zen_has_the_one_unlabelled_temperature()
    {
        var machine = new LinuxMachine();
        machine.Processor("AuthenticAMD", "AMD FX(tm)-8350 Eight-Core Processor", [new SimulatedCore(0, [0]), new SimulatedCore(1, [1])]);
        machine.Hwmon("/sys/devices/pci0000:00/0000:00:18.3", "k10temp", ("temp1_input", "33125"), ("temp1_max", "70000"));
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();
        var temperature = Assert.Single(sensors, sensor => sensor.Type == "temperature");

        Assert.Equal("/amdcpu/0/temperature/1 | CPU Cores | temperature | °C | - | -", Catalogue.Line(temperature));
        Assert.Equal("AMD FX -8350", temperature.HardwareName);
        Assert.Equal(33.125, await source.ReadOneAsync(temperature.Id));
    }

    [Fact]
    public async Task Without_a_topology_in_sysfs_every_cpu_of_the_tick_counters_is_a_core()
    {
        var machine = new LinuxMachine();
        machine.Text("/proc/cpuinfo", "processor\t: 0", "BogoMIPS\t: 108.00", "CPU implementer\t: 0x41", string.Empty, "processor\t: 1", "BogoMIPS\t: 108.00");
        machine.CpuTimes((0, 100, 900), (1, 100, 900));
        await using var source = machine.CreateSource();

        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                "/genericcpu/0/load/0 | CPU Total | load | % | cpu.load | logged",
                "/genericcpu/0/load/1 | CPU Max | load | % | - | logged",
                "/genericcpu/0/load/2 | Core #1 | load | % | cpu.load.core[0] | -",
                "/genericcpu/0/load/3 | Core #2 | load | % | cpu.load.core[1] | -",
            ];

        Assert.Equal(expected, sensors.Select(Catalogue.Line));
        Assert.Equal("CPU", sensors[0].HardwareName);
    }
}
