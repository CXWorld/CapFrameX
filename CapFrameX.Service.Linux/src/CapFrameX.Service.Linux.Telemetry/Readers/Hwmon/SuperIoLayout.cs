using System.Globalization;
using CapFrameX.Service.Monitoring.Hardware.Motherboard;
using CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;

/// <summary>
/// Where the kernel's channels of a monitoring chip stand in the board tables, which number the inputs as the Windows service reads them.
/// </summary>
/// <remarks>
/// <para>
/// Both sides read the same registers in the same order, with three differences. The kernel calls the third temperature of a Nuvoton chip <c>temp3</c> and
/// labels it "AUXTIN0", the tables count by the chip's sources, so a temperature is found by its label. The kernel doubles the supplies the chip halves
/// inside (+3.3 V, standby, battery), the tables want what the chip measured. And a <c>name</c> covers several chips: <c>nct6799</c> is an NCT6799D, an
/// NCT6701D or an NCT6796D-S, which the Windows service tells apart by a revision that the kernel does not show.
/// </para>
/// <para>
/// Read off the drivers of kernel 7.3 (<c>nct6775-core.c</c>, <c>nct6683.c</c>, <c>it87.c</c>). Run on real hardware with an NCT6799D only.
/// </para>
/// </remarks>
internal static class SuperIoLayout
{
    private static readonly string?[] Agents = ["AGENT0_DIMM0", "AGENT0_DIMM1", "AGENT1_DIMM0", "AGENT1_DIMM1"];
    private static readonly string?[] Pch = ["PCH_CHIP_CPU_MAX_TEMP", "PCH_CHIP_TEMP", "PCH_CPU_TEMP", "PCH_MCH_TEMP"];
    private static readonly string?[] Master = ["SMBUSMASTER0", "SMBUSMASTER1"];
    private static readonly string?[] First = ["PECI_0", "CPUTIN", "SYSTIN", "AUXTIN0", "AUXTIN1", "AUXTIN2", "AUXTIN3"];
    private static readonly string?[] Last = ["BYTE_TEMP0", "BYTE_TEMP1", "PECI_0_CAL", "PECI_1_CAL", "VIRTUAL_TEMP", "SPARE_TEMP", "SPARE_TEMP2"];

    /// <summary>
    /// The chip behind a hwmon name, or <c>null</c> for one without a place in the tables: no Super I/O chip, one of a family the tables hardly have
    /// (Fintek, Winbond), or one nobody mapped.
    /// </summary>
    public static Chip? Identify(string hwmonName, MainboardIdentity board)
    {
        switch (hwmonName)
        {
            case "nct6775": return Chip.NCT6771F;
            case "nct6776": return Chip.NCT6776F;
            case "nct6779": return Chip.NCT6779D;
            case "nct6791": return Chip.NCT6791D;
            case "nct6792": return Chip.NCT6792D;
            case "nct6793": return Chip.NCT6793D;
            case "nct6795": return Chip.NCT6795D;
            case "nct6796": return Chip.NCT6796D;
            case "nct6797": return Chip.NCT6797D;

            // Also the NCT6796D-R, whose first eight temperatures, fans and voltages are the same.
            case "nct6798": return board.Model == Model.X870E_NOVA_WIFI ? Chip.NCT5585D : Chip.NCT6798D;

            // ASUS took the NCT6701D for the chipsets of 2024 and later, ASRock stayed with the NCT6799D (SuperIoLayoutTests asks the tables).
            case "nct6799":
                return board.Model is Model.X870E_NOVA_WIFI or Model.B650M_HDV_M_2 ? Chip.NCT6796DS
                    : board.Manufacturer == Manufacturer.ASUS
                        && MainboardSensorCatalog.GetChipset(board.ProductName) is "B840" or "B850" or "X870" or "H810" or "B860" or "Z890" ? Chip.NCT6701D
                    : Chip.NCT6799D;

            case "nct6683": return Chip.NCT6683D;
            case "nct6686": return Chip.NCT6686D;

            // MSI's boards with these chipsets count their fans from the other end.
            case "nct6687":
                return board.Manufacturer == Manufacturer.MSI
                    && MainboardSensorCatalog.GetChipset(board.ProductName) is "B840" or "B850" or "B860" or "X870" or "Z890" ? Chip.NCT6687DR : Chip.NCT6687D;
        }

        // "it8689" is the IT8689E, "it8728" the IT8728F, "it87952" the IT87952E. An IT8705F is plain "it87" and stays out.
        return hwmonName.Length > 5 && hwmonName.StartsWith("it8", StringComparison.Ordinal)
            && Enum.GetNames<Chip>().FirstOrDefault(name => name.Length == hwmonName.Length + 1 && name.StartsWith(hwmonName, StringComparison.OrdinalIgnoreCase)) is { } found
                ? Enum.Parse<Chip>(found)
                : null;
    }

    /// <summary>
    /// The sources of a chip's temperatures in the order of the tables; empty for a chip whose temperatures have no labels, or other ones
    /// (<see cref="IsEsio"/>). The same list as in <c>Nct677X</c> of the hardware library (its test compares them).
    /// </summary>
    public static IReadOnlyList<string?> TemperatureSources(Chip chip) => chip switch
    {
        Chip.NCT6771F or Chip.NCT6776F => ["PECI_0", "CPUTIN", "AUXTIN", "SYSTIN"],
        Chip.NCT6779D => First,
        Chip.NCT6791D or Chip.NCT6792D or Chip.NCT6793D or Chip.NCT6795D => [.. First, "AUXTIN4", "PECI_1", .. Pch, .. Agents, .. Master, .. Last],
        Chip.NCT6796D or Chip.NCT6797D => [.. First, "AUXTIN4", .. Master, "PECI_1", .. Pch, .. Agents, .. Last],
        Chip.NCT6798D or Chip.NCT6799D => [.. First, "AUXTIN4", "TSENSOR", .. Master, "PECI_1", .. Pch, .. Agents, .. Last],
        Chip.NCT6701D => [.. First, "AUXTIN4", "PECI_1", .. Pch, .. Agents, .. Master, .. Last, null, null, null],
        Chip.NCT6796DS => ["CPUTIN", "SYSTIN", "AUXTIN0", "AUXTIN1", "AUXTIN2", "AUXTIN3", "AUXTIN4", "AUXTIN5", "SMBUSMASTER0", "PECI_0", "VIRTUAL_TEMP"],
        Chip.NCT5585D => ["PECI_0", "CPUTIN", "AUXTIN1", "AUXTIN3"],
        _ => [],
    };

    /// <summary>What a source measures, as far as the chip's own documentation says; the same as in <c>Nct677X</c>.</summary>
    public static SuperIoSource Source(string? name) => name switch
    {
        null => SuperIoSource.Unknown,
        "PECI_0" => new SuperIoSource(name, SuperIoSourceKind.Processor),
        "CPUTIN" => new SuperIoSource(name, SuperIoSourceKind.ProcessorSocket),
        "SYSTIN" => new SuperIoSource(name, SuperIoSourceKind.Board),
        "TSENSOR" => new SuperIoSource(name, SuperIoSourceKind.Thermistor),
        "PCH_CHIP_TEMP" => new SuperIoSource(name, SuperIoSourceKind.Chipset),
        _ when name.StartsWith("AUXTIN", StringComparison.Ordinal) => new SuperIoSource(name, SuperIoSourceKind.Thermistor),
        _ when name.StartsWith("AGENT", StringComparison.Ordinal) => new SuperIoSource(name, SuperIoSourceKind.Memory),
        _ => new SuperIoSource(name, SuperIoSourceKind.Internal),
    };

    /// <summary>
    /// The chip's own name for what the kernel labels a temperature: "PECI Agent 0" is PECI_0, "PECI/TSI Agent 0 Calibration" PECI_0_CAL, "Agent0 Dimm0"
    /// AGENT0_DIMM0, "SMBUSMASTER 0" SMBUSMASTER0.
    /// </summary>
    public static string SourceOf(string label)
    {
        var text = label.Trim().ToUpperInvariant();

        if (text.StartsWith("PECI", StringComparison.Ordinal) && text.IndexOf("AGENT ", StringComparison.Ordinal) is > 0 and var agent)
        {
            var number = text[(agent + 6)..].Split(' ')[0];

            return text.EndsWith("CALIBRATION", StringComparison.Ordinal) ? $"PECI_{number}_CAL" : $"PECI_{number}";
        }

        return text.Replace("SMBUSMASTER ", "SMBUSMASTER", StringComparison.Ordinal).Replace(' ', '_');
    }

    /// <summary>Whether the chip is an NCT668X, a controller whose firmware decides what its channels are.</summary>
    public static bool IsEsio(Chip chip) => chip is Chip.NCT6683D or Chip.NCT6686D or Chip.NCT6687D or Chip.NCT6687DR;

    /// <summary>Whether the chip is from ITE.</summary>
    public static bool IsIte(Chip chip) => chip.ToString().StartsWith("IT", StringComparison.Ordinal);

    /// <summary>The input of a fan channel, or <c>null</c>.</summary>
    public static int? Fan(Chip chip, int number) => chip == Chip.NCT6687DR && number is > 10 and <= 16 ? 26 - number : number > 0 ? number - 1 : null;

    /// <summary>
    /// The input of a voltage channel and the factor from the kernel's millivolts to the volts the tables expect, or <c>null</c> for a channel without a
    /// place in them.
    /// </summary>
    /// <param name="hwmonName">The chip's hwmon name; what the kernel scales depends on it.</param>
    /// <param name="chip">The chip.</param>
    /// <param name="number">The channel's number.</param>
    /// <param name="label">Its label; an NCT668X names the pin, an ITE chip only its internal supplies.</param>
    /// <param name="kernel">The kernel's version.</param>
    public static (int Index, double Factor)? Voltage(string hwmonName, Chip chip, int number, string? label, Version? kernel)
    {
        const double volts = 0.001;

        if (IsEsio(chip))
        {
            // The tables' order, and the three dividers the Windows service applies on reading. The supplies inside the chip stay out: the kernel
            // doubles them and the Windows service does not, and no such chip was at hand to see who is right.
            return label switch
            {
                "VIN0" => (0, 12 * volts),
                "VIN1" => (1, 5 * volts),
                "VIN4" => (4, 2 * volts),
                "VIN2" or "VIN3" or "VIN5" or "VIN6" or "VIN7" => (label[3] - '0', volts),
                _ => null,
            };
        }

        if (IsIte(chip))
        {
            // The label stands exactly at the supplies inside the chip. The old ones with 16 mV a step do not halve them.
            var halved = label is not null && chip is not (Chip.IT8712F or Chip.IT8716F or Chip.IT8718F or Chip.IT8720F or Chip.IT8726F);

            return (number, halved ? volts / 2 : volts);
        }

        if (number > 15)
        {
            return null;
        }

        if (number is >= 9 and <= 11 && hwmonName is "nct6798" or "nct6799")
        {
            // Doubled since kernel 6.5; before it the same channel read half, and a kernel in between may have the correction or not.
            return kernel is { } version && version >= new Version(6, 5) ? (number, volts / 2) : null;
        }

        return (number, number is 2 or 3 or 7 or 8 ? volts / 2 : volts);
    }

    /// <summary>The version in a kernel release, "7.3.9-2-cachyos", or <c>null</c>.</summary>
    public static Version? KernelVersion(string? release)
    {
        var numbers = (release ?? string.Empty).Split('.', '-');

        return numbers.Length > 1
            && int.TryParse(numbers[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            && int.TryParse(numbers[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
                ? new Version(major, minor)
                : null;
    }
}
