using CapFrameX.Service.Linux.Telemetry.Helper;

namespace CapFrameX.Service.Linux.Tests.Telemetry.Helper;

/// <summary>
/// The registers of an Intel processor through the low-level telemetry helper: core voltage and
/// VIDs, bus and ring clock, the performance limit reasons - their names and ids, and what is
/// listed without the helper, on other models and on other vendors' processors.
/// </summary>
public sealed class IntelRegisterReaderTests
{
    private const string Cpu = "/intelcpu/0";
    private const string RaptorLakeP = "0xBA";
    private const string UncoreDirectory = "/sys/devices/system/cpu/intel_uncore_frequency/package_00_die_00";

    private static readonly string[] LimitNames =
    [
        "CPU PROCHOT Limit", "CPU Thermal Limit", "CPU Residency State Limit", "CPU Average Thermal Limit", "CPU VR Thermal Limit",
        "CPU VR Current Limit", "CPU Electrical Limit", "CPU PL1 Limit", "CPU PL2 Limit", "CPU Max Turbo Limit", "CPU Turbo Attenuation Limit",
    ];

    [Fact]
    public async Task With_the_low_level_helper_the_processor_has_the_windows_readers_register_sensors()
    {
        var lowLevel = new FakeTelemetryHelper { Access = HelperProtocol.AccessRegisters };
        await using var source = Laptop().CreateSource(new FakeTelemetryHelper { IsInstalled = false }, lowLevel);

        var sensors = await source.GetSensorsAsync();

        string[] expected =
            [
                $"{Cpu}/voltage/0 | CPU Core | voltage | V | - | -",
                .. Enumerable.Range(1, 6).Select(core => $"{Cpu}/voltage/{core} | Core #{core} P | voltage | V | - | -"),
                .. Enumerable.Range(7, 8).Select(core => $"{Cpu}/voltage/{core} | Core #{core} E | voltage | V | - | -"),
                $"{Cpu}/clock/15 | Bus Speed | clock | MHz | - | -",
                $"{Cpu}/clock/16 | Uncore Ring Clock | clock | MHz | - | -",
                .. LimitNames.Select((name, index) => $"{Cpu}/factor/{index} | {name} | factor |  | - | -"),
            ];

        var registers = sensors.Where(sensor => sensor.HardwareId == Cpu && (sensor.Type is "voltage" or "factor" || sensor.Name is "Bus Speed" or "Uncore Ring Clock")).ToArray();

        Assert.Equal(expected, registers.Select(Catalogue.Line));
        Assert.All(registers, sensor => Assert.Equal(TimeSpan.FromSeconds(1), sensor.MinInterval));

        // The clocks of the cores and "CPU Max" keep their ids beside them.
        Assert.Equal("CPU Max", sensors.WithId($"{Cpu}/clock/0").Name);
        Assert.Equal("Core #14 E", sensors.WithId($"{Cpu}/clock/14").Name);

        Assert.Empty(lowLevel.Reads);
        Assert.True(Assert.Single(source.Readers, reader => reader.Reader == "cpu.registers").Availability.IsAvailable);
        Assert.EndsWith(", telemetry helper for registers", source.Description);
    }

    [Fact]
    public async Task A_sensor_reads_its_value_of_the_helper_on_its_core()
    {
        var lowLevel = new FakeTelemetryHelper();
        lowLevel.Values[Register("core-voltage")] = 1.024;
        lowLevel.Values[new HelperValueKey(HelperValueSource.Register, string.Empty, 0, 2, "core-vid")] = 0.9;
        lowLevel.Values[new HelperValueKey(HelperValueSource.Register, string.Empty, 0, 12, "core-vid")] = 0.85;
        lowLevel.Values[Register("bus-clock")] = 100;
        lowLevel.Values[new HelperValueKey(HelperValueSource.Kernel, string.Empty, 0, -1, "uncore-clock")] = 3400;
        lowLevel.Values[Register("limit-pl2")] = 1;

        await using var source = Laptop().CreateSource(new FakeTelemetryHelper(), lowLevel);
        await source.GetSensorsAsync();

        var values = await source.ReadByIdAsync(
            [$"{Cpu}/voltage/0", $"{Cpu}/voltage/2", $"{Cpu}/voltage/7", $"{Cpu}/clock/15", $"{Cpu}/clock/16", $"{Cpu}/factor/8", $"{Cpu}/factor/7"]);

        Assert.Equal(1.024, values[$"{Cpu}/voltage/0"]);
        Assert.Equal(0.9, values[$"{Cpu}/voltage/2"]);       // Core #2 P: cpu2, its first thread
        Assert.Equal(0.85, values[$"{Cpu}/voltage/7"]);      // Core #7 E: cpu12
        Assert.Equal(100, values[$"{Cpu}/clock/15"]);
        Assert.Equal(3400, values[$"{Cpu}/clock/16"]);
        Assert.Equal(1, values[$"{Cpu}/factor/8"]);
        Assert.Null(values[$"{Cpu}/factor/7"]);
    }

    [Fact]
    public async Task Without_the_low_level_helper_there_are_no_register_sensors_and_the_reason_names_it()
    {
        await using var source = Laptop().CreateSource(new FakeTelemetryHelper(), new FakeTelemetryHelper { IsInstalled = false });

        var sensors = await source.GetSensorsAsync();

        Assert.DoesNotContain(sensors, sensor => sensor.HardwareId == Cpu && sensor.Type is "voltage" or "factor");
        Assert.DoesNotContain(sensors, sensor => sensor.Name == "Bus Speed");

        var status = Assert.Single(source.Readers, reader => reader.Reader == "cpu.registers");

        Assert.False(status.Availability.IsAvailable);
        Assert.Equal(
            "The core voltages, the bus and ring clocks and the performance limit reasons need the low-level telemetry helper "
            + "(capframex-telemetry-helper-lowlevel), which is not installed.",
            status.Availability.Reason);
        Assert.Equal(Cpu, status.HardwareId);
    }

    [Fact]
    public async Task A_low_level_helper_that_did_not_answer_is_the_readers_reason()
    {
        var lowLevel = new FakeTelemetryHelper().Failing("it did not send its catalogue within 2 s");
        await using var source = Laptop().CreateSource(new FakeTelemetryHelper(), lowLevel);

        var sensors = await source.GetSensorsAsync();

        Assert.Contains(sensors, sensor => sensor.Id == $"{Cpu}/voltage/0");
        Assert.Equal(
            "The low-level telemetry helper (capframex-telemetry-helper-lowlevel) did not answer: it did not send its catalogue within 2 s",
            Assert.Single(source.Readers, reader => reader.Reader == "cpu.registers").Availability.Reason);
    }

    [Theory]
    [InlineData(6, 0x55)]   // Skylake-X: another layout of the limit reasons
    [InlineData(6, 0xBE)]   // Alder Lake-N, E-cores only
    [InlineData(6, 0x3C)]   // Haswell
    public async Task A_model_the_windows_reader_does_not_list_has_no_limit_reasons(int family, int model)
    {
        await using var source = Machines.IntelHybridLaptop().CpuModel(family, model).CreateSource(new FakeTelemetryHelper(), new FakeTelemetryHelper());

        var sensors = await source.GetSensorsAsync();

        Assert.DoesNotContain(sensors, sensor => sensor.HardwareId == Cpu && sensor.Type == "factor");
        Assert.Contains(sensors, sensor => sensor.Id == $"{Cpu}/voltage/0");
    }

    [Theory]
    [InlineData(6, 0x97)]   // Alder Lake-S, the test laptop's
    [InlineData(6, 0xC6)]   // Arrow Lake
    [InlineData(0x12, 0x01)] // Nova Lake
    public async Task The_models_the_windows_reader_lists_have_the_limit_reasons(int family, int model)
    {
        await using var source = Machines.IntelHybridLaptop().CpuModel(family, model).CreateSource(new FakeTelemetryHelper(), new FakeTelemetryHelper());

        var sensors = await source.GetSensorsAsync();

        Assert.Equal(LimitNames, sensors.Where(sensor => sensor.HardwareId == Cpu && sensor.Type == "factor").Select(sensor => sensor.Name));
    }

    [Fact]
    public async Task Without_the_kernels_uncore_frequency_driver_there_is_no_ring_clock()
    {
        await using var source = Machines.IntelHybridLaptop().CpuModel(6, 0xBA).CreateSource(new FakeTelemetryHelper(), new FakeTelemetryHelper());

        var sensors = await source.GetSensorsAsync();

        Assert.DoesNotContain(sensors, sensor => sensor.Name == "Uncore Ring Clock");
        Assert.Contains(sensors, sensor => sensor.Name == "Bus Speed");
    }

    [Fact]
    public async Task An_amd_processor_has_no_register_table_yet()
    {
        var lowLevel = new FakeTelemetryHelper();
        await using var source = Machines.AmdDesktop().CpuModel(25, 0x61).CreateSource(new FakeTelemetryHelper(), lowLevel);

        var sensors = await source.GetSensorsAsync();

        Assert.DoesNotContain(sensors, sensor => sensor.Type == "voltage" && sensor.HardwareId == "/amdcpu/0");
        Assert.DoesNotContain(source.Readers, reader => reader.Reader == "cpu.registers");
    }

    [Fact]
    public async Task The_two_helpers_are_asked_for_their_own_values_only()
    {
        var perf = new FakeTelemetryHelper();
        var lowLevel = new FakeTelemetryHelper();
        await using var source = Laptop().PerfPower().CreateSource(perf, lowLevel);
        var sensors = await source.GetSensorsAsync();

        await source.ReadAsync([.. sensors.Select(sensor => sensor.Id)]);

        Assert.All(perf.Reads, key => Assert.Contains(key.Source, new[] { HelperValueSource.Rapl, HelperValueSource.I915, HelperValueSource.Xe }));
        Assert.All(lowLevel.Reads, key => Assert.Contains(key.Source, new[] { HelperValueSource.Register, HelperValueSource.Kernel }));
        Assert.NotEmpty(perf.Reads);
        Assert.NotEmpty(lowLevel.Reads);
        Assert.EndsWith(", telemetry helper with registers", source.Description);
    }

    [Fact]
    public async Task The_source_disposes_its_low_level_helper()
    {
        var lowLevel = new FakeTelemetryHelper();
        var source = Laptop().CreateSource(new FakeTelemetryHelper(), lowLevel);

        await source.DisposeAsync();

        Assert.True(lowLevel.Disposed);
    }

    private static HelperValueKey Register(string name) => new(HelperValueSource.Register, string.Empty, 0, -1, name);

    /// <summary>The hybrid laptop as a Raptor Lake-P (family 6, model 0xBA) with the kernel's uncore frequency driver.</summary>
    private static LinuxMachine Laptop()
    {
        var machine = Machines.IntelHybridLaptop().CpuModel(6, Convert.ToInt32(RaptorLakeP, 16));

        machine.Attribute($"{UncoreDirectory}/initial_max_freq_khz", "4600000");

        return machine;
    }
}
