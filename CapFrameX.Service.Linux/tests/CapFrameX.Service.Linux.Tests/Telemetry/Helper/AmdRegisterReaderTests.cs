using CapFrameX.Service.Linux.Telemetry.Helper;
using CapFrameX.Service.Linux.Telemetry.Readers.Cpu;

namespace CapFrameX.Service.Linux.Tests.Telemetry.Helper;

/// <summary>
/// "Core #n VID" of an AMD processor through the low-level telemetry helper: names, ids and the thread it is read on, on which processors it is
/// listed, and what is said without the helper. The helper's own test (<c>helper_test.py</c>) has the voltages.
/// </summary>
public sealed class AmdRegisterReaderTests
{
    private const string Cpu = "/amdcpu/0";

    [Fact]
    public async Task Every_core_has_the_voltage_it_asks_for_under_the_name_of_windows()
    {
        var lowLevel = new FakeTelemetryHelper { Access = HelperProtocol.AccessRegisters };
        await using var source = Desktop().CreateSource(new FakeTelemetryHelper { IsInstalled = false }, lowLevel);

        var voltages = (await source.GetSensorsAsync()).Where(sensor => sensor.HardwareId == Cpu && sensor.Type == "voltage").ToArray();

        Assert.Equal(Enumerable.Range(1, 8).Select(core => $"{Cpu}/voltage/{10 + core} | Core #{core} VID | voltage | V | - | -"), voltages.Select(Catalogue.Line));
        Assert.Equal(Enumerable.Range(1, 8), voltages.Select(sensor => sensor.Topology!.Core));
        Assert.All(voltages, sensor => Assert.Equal(TimeSpan.FromSeconds(1), sensor.MinInterval));
        Assert.Empty(lowLevel.Reads);
        Assert.True(Assert.Single(source.Readers, reader => reader.Reader == "cpu.registers").Availability.IsAvailable);
    }

    [Fact]
    public async Task A_core_is_read_on_its_first_thread()
    {
        var lowLevel = new FakeTelemetryHelper();
        lowLevel.Values[Vid(0)] = 1.25;
        lowLevel.Values[Vid(7)] = 0.4;

        await using var source = Desktop().CreateSource(new FakeTelemetryHelper(), lowLevel);
        await source.GetSensorsAsync();

        var values = await source.ReadByIdAsync([$"{Cpu}/voltage/11", $"{Cpu}/voltage/12", $"{Cpu}/voltage/18"]);

        Assert.Equal(1.25, values[$"{Cpu}/voltage/11"]);
        Assert.Null(values[$"{Cpu}/voltage/12"]);
        Assert.Equal(0.4, values[$"{Cpu}/voltage/18"]);
        Assert.Equal([Vid(0), Vid(1), Vid(7)], lowLevel.Reads.Distinct());
    }

    [Fact]
    public async Task Without_the_low_level_helper_the_reason_names_it()
    {
        await using var source = Desktop().CreateSource(new FakeTelemetryHelper(), new FakeTelemetryHelper { IsInstalled = false });

        Assert.DoesNotContain(await source.GetSensorsAsync(), sensor => sensor.Name.EndsWith(" VID", StringComparison.Ordinal));

        var status = Assert.Single(source.Readers, reader => reader.Reader == "cpu.registers");

        Assert.False(status.Availability.IsAvailable);
        Assert.Equal(
            "The voltages the cores ask for need the low-level telemetry helper (capframex-telemetry-helper-lowlevel), which is not installed.",
            status.Availability.Reason);
        Assert.Equal(Cpu, status.HardwareId);
    }

    [Fact]
    public async Task A_helper_that_did_not_answer_is_the_reason()
    {
        await using var source = Desktop().CreateSource(new FakeTelemetryHelper(), new FakeTelemetryHelper().Failing("it did not send its catalogue within 2 s"));
        await source.GetSensorsAsync();

        Assert.Equal(
            "The low-level telemetry helper (capframex-telemetry-helper-lowlevel) did not answer: it did not send its catalogue within 2 s",
            Assert.Single(source.Readers, reader => reader.Reader == "cpu.registers").Availability.Reason);
    }

    /// <summary>The same processors as in the helper's test, which has the voltages.</summary>
    [Theory]
    [InlineData(0x17, 0x08, true)] // Zen+: Pinnacle Ridge
    [InlineData(0x17, 0x71, true)] // Zen 2: Matisse
    [InlineData(0x17, 0xA0, true)] // Zen 2: Mendocino
    [InlineData(0x19, 0x18, true)] // Zen 4: Threadripper 7000
    [InlineData(0x19, 0x21, true)] // Zen 3: Vermeer
    [InlineData(0x19, 0x44, true)] // Zen 3+: Rembrandt
    [InlineData(0x19, 0x61, true)] // Zen 4: Raphael
    [InlineData(0x1A, 0x24, true)] // Zen 5: Strix Point
    [InlineData(0x1A, 0x44, true)] // Zen 5: Granite Ridge
    [InlineData(0x15, 0x02, false)] // before Zen
    [InlineData(0x1A, 0x51, false)] // Zen 6: nobody has a source
    [InlineData(0x1A, 0xE0, false)]
    [InlineData(0x1B, 0x00, false)]
    public async Task Only_a_processor_with_a_known_code_has_the_voltages(int family, int model, bool isListed)
    {
        await using var source = Machines.AmdDesktop().CpuModel(family, model).CreateSource(new FakeTelemetryHelper(), new FakeTelemetryHelper());

        var sensors = await source.GetSensorsAsync();

        Assert.Equal(isListed, AmdRegisterReader.HasCoreVid(family, model));
        Assert.Equal(isListed ? 8 : 0, sensors.Count(sensor => sensor.Name.EndsWith(" VID", StringComparison.Ordinal)));
        Assert.Equal(isListed, source.Readers.Any(reader => reader.Reader == "cpu.registers"));
    }

    private static HelperValueKey Vid(int cpu) => new(HelperValueSource.Register, string.Empty, 0, cpu, "core-vid");

    /// <summary>The second Linux PC, a Ryzen 7 9800X3D (family 26, model 68).</summary>
    private static LinuxMachine Desktop() => Machines.AmdDesktop().CpuModel(0x1A, 0x44);
}
