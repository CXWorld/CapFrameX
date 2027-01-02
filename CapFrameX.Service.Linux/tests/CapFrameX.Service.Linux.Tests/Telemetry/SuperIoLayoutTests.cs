using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;
using CapFrameX.Service.Monitoring.Hardware.Motherboard;
using CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>Which chip of the tables stands behind a name of the kernel. The order of the inputs is compared with the hardware library in the Windows service's tests.</summary>
public sealed partial class SuperIoLayoutTests
{
    /// <summary>
    /// The kernel calls three chips <c>nct6799</c>. The chipset decides between them, and the tables note the chip of most boards: none of them may contradict.
    /// </summary>
    [Fact]
    public void The_chipset_tells_the_chips_apart_that_the_kernel_calls_by_one_name()
    {
        var maker = Manufacturer.Unknown;
        var noted = new List<(Manufacturer Maker, Model Model, string Chip)>();

        foreach (var line in File.ReadLines(Tables()))
        {
            if (Maker().Match(line) is { Success: true } made)
            {
                maker = Enum.Parse<Manufacturer>(made.Groups["maker"].Value);
            }

            if (BoardWithChip().Match(line) is { Success: true } board)
            {
                noted.Add((maker, Enum.Parse<Model>(board.Groups["model"].Value), board.Groups["chip"].Value.Replace("-", string.Empty, StringComparison.Ordinal)));
            }
        }

        Assert.True(noted.Count > 20, $"{noted.Count} boards with a note");

        foreach (var (made, model, chip) in noted)
        {
            var board = new MainboardIdentity(made, model, model.ToString().Replace('_', ' '));

            Assert.Equal((model, $"{chip}"), (model, $"{SuperIoLayout.Identify("nct6799", board)}"));
        }
    }

    [Theory]
    [InlineData("nct6798", nameof(Chip.NCT6798D))]
    [InlineData("nct6687", nameof(Chip.NCT6687D))]
    [InlineData("it8689", nameof(Chip.IT8689E))]
    [InlineData("it8728", nameof(Chip.IT8728F))]
    [InlineData("it8792", nameof(Chip.IT8792E))]
    [InlineData("it87952", nameof(Chip.IT87952E))]
    [InlineData("it8696", nameof(Chip.IT8696E))]
    [InlineData("it87", null)]
    [InlineData("it8603", null)]
    [InlineData("w83627ehf", null)]
    [InlineData("asusec", null)]
    [InlineData("nct7802", null)]
    public void A_name_of_the_kernel_is_one_chip_or_none(string name, string? chip) =>
        Assert.Equal(chip, SuperIoLayout.Identify(name, MainboardIdentity.Create("Gigabyte Technology Co., Ltd.", "B650 AORUS ELITE AX"))?.ToString());

    [Theory]
    [InlineData("MAG B850 TOMAHAWK MAX WIFI (MS-7E62)", nameof(Chip.NCT6687DR), 16, 10)]
    [InlineData("MAG B650 TOMAHAWK WIFI (MS-7D75)", nameof(Chip.NCT6687D), 16, 15)]
    public void Msi_counts_the_fans_of_newer_boards_from_the_other_end(string board, string chip, int channel, int input)
    {
        var found = SuperIoLayout.Identify("nct6687", MainboardIdentity.Create("Micro-Star International Co., Ltd.", board));

        Assert.Equal(chip, found.ToString());
        Assert.Equal(input, SuperIoLayout.Fan(found!.Value, channel));
        Assert.Equal(0, SuperIoLayout.Fan(found.Value, 1));
    }

    [Theory]
    [InlineData("SYSTIN", "SYSTIN")]
    [InlineData("PECI Agent 0", "PECI_0")]
    [InlineData("PECI Agent 1 Calibration", "PECI_1_CAL")]
    [InlineData("PECI/TSI Agent 0 Calibration", "PECI_0_CAL")]
    [InlineData("SMBUSMASTER 1", "SMBUSMASTER1")]
    [InlineData("Agent0 Dimm0 ", "AGENT0_DIMM0")]
    [InlineData("Virtual_TEMP", "VIRTUAL_TEMP")]
    [InlineData("TSI0_TEMP", "TSI0_TEMP")]
    public void A_label_of_the_kernel_is_a_source_of_the_chip(string label, string source) => Assert.Equal(source, SuperIoLayout.SourceOf(label));

    [Theory]
    [InlineData("7.3.9-2-cachyos", "7.3")]
    [InlineData("6.12.0-rc4", "6.12")]
    [InlineData("6.1-amd64", "6.1")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_version_is_read_from_a_release(string? release, string? version) => Assert.Equal(version, SuperIoLayout.KernelVersion(release)?.ToString());

    private static string Tables([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(here)!,
        "../../../../CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Telemetry/Hardware/Motherboard/MainboardSensorTables.cs"));

    [GeneratedRegex(@"case Manufacturer\.(?<maker>\w+)", RegexOptions.CultureInvariant)]
    private static partial Regex Maker();

    [GeneratedRegex(@"case Model\.(?<model>\w+): // (?<chip>NCT6799D|NCT6701D|NCT6796D-S)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex BoardWithChip();
}
