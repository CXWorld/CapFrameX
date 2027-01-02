using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Telemetry.FileSystem;
using CapFrameX.Service.Linux.Telemetry.Sensors;
using CapFrameX.Service.Monitoring.Hardware.Motherboard;
using CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc;
using SensorType = CapFrameX.Service.Monitoring.Hardware.SensorType;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;

/// <summary>
/// The chips of the mainboard whose channels can be named: the Super I/O chip through the board tables of the Windows service, the embedded controller of
/// ASUS boards and the chipset through what their drivers say.
/// </summary>
/// <remarks>
/// <para>
/// The kernel reads these chips, so no register is touched here, and no driver of ours is needed. What it cannot say is what a channel is wired to: it
/// calls them "CPUTIN" and <c>fan2</c>. The names, dividers and estimates are those of the Windows service, by the same code
/// (<see cref="MainboardSensorCatalog"/>), so a sensor has one name on both systems and a design finds it on either.
/// </para>
/// <para>
/// <b>The chips are read once when the hardware is discovered</b>, unlike all other hardware: which inputs of an unknown board have a sensor shows only
/// their value. Measured on an ASUS board, which the driver reaches through the firmware, that takes 45 ms for the Super I/O chip and 12 ms for the
/// controller. Afterwards a chip is read while one of its sensors is asked for, and at most once per <see cref="ReadIntervals.Board"/>.
/// </para>
/// <para>
/// A sensor that cannot be right is not listed: a temperature without a plausible value, a supply that is off by more than a tenth, a temperature of the
/// processor far below that of the board, an input the tables themselves call wrong and nobody put right. A fan at 0 stays, since it may be one at rest.
/// </para>
/// </remarks>
internal sealed class MainboardSensors
{
    private const string AsusController = "asusec";
    private const string AmdChipset = "prom21_xhci";

    // A processor that runs is not colder than the board around it. At idle and well cooled it can come close.
    private const double ProcessorBelowBoard = 10;

    // What a header without a sensor reads, and what no sensor on a board does.
    private const double Blank = -40;
    private const double Hottest = 127;

    // Voltages whose entry in the tables has the comment "This is wrong": the factor that is right, or null to leave them out. On the ROG STRIX X670E-E the
    // first input follows the voltage the processor asks for, without the divider of the tables: 1.25 V asked and 1.14 V read with one busy core, 1.11 and
    // 1.07 V with all (2027-01-02, the processor's register 0xC0010293 beside the chip). Nobody compared the sister boards.
    private static readonly Dictionary<(Model Model, int Voltage), double?> Corrections = new()
    {
        [(Model.ROG_STRIX_X670E_E_GAMING_WIFI, 0)] = 1,
        [(Model.ROG_STRIX_X670E_E_GAMING_WIFI, 9)] = null,
        [(Model.ROG_STRIX_X670E_A_GAMING_WIFI, 0)] = null,
        [(Model.ROG_STRIX_X670E_A_GAMING_WIFI, 9)] = null,
        [(Model.ROG_STRIX_X670E_F_GAMING_WIFI, 0)] = null,
        [(Model.ROG_STRIX_X670E_F_GAMING_WIFI, 9)] = null,
        [(Model.PROART_X670E_CREATOR_WIFI, 0)] = null,
    };

    private readonly DiscoveryContext _context;
    private readonly ReadPass _pass;
    private readonly MainboardIdentity _board;
    private readonly List<HwmonSuperIo> _superIo = [];
    private readonly List<HwmonChip> _named = [];

    private MainboardSensors(DiscoveryContext context)
    {
        _context = context;
        _pass = context.NewPass();
        _board = MainboardIdentity.Create(
            context.FileSystem.ReadTrimmed("/sys/class/dmi/id/board_vendor"),
            context.FileSystem.ReadTrimmed("/sys/class/dmi/id/board_name"));
    }

    /// <summary>Finds the chips among those no reader has taken.</summary>
    public static MainboardSensors Find(DiscoveryContext context)
    {
        var found = new MainboardSensors(context);
        var kernel = SuperIoLayout.KernelVersion(context.FileSystem.ReadTrimmed("/proc/sys/kernel/osrelease"));

        foreach (var chip in context.Hwmon.Unclaimed)
        {
            if (HwmonSuperIo.TryRead(chip, found._board, kernel, found._pass) is { } superIo)
            {
                found._superIo.Add(superIo);
            }
            else if (chip.Name == AsusController || IsChipset(chip))
            {
                found._named.Add(chip);
            }
        }

        return found;
    }

    /// <summary>Whether the chip is one of these, so that it is not listed as the kernel shows it.</summary>
    public bool Has(HwmonChip chip) => _named.Contains(chip) || _superIo.Any(superIo => superIo.Hwmon == chip);

    /// <summary>
    /// The sensors, chip by chip: those of a board the tables know, the controller, those of a board they do not know, the chipset. So the plain name goes
    /// to the sensor that is known best, and a second one with the same meaning gets a number.
    /// </summary>
    /// <param name="hardware">Names the hardware of a chip.</param>
    /// <returns>The chips that have sensors.</returns>
    public IReadOnlyList<HwmonChip> AddSensors(Func<HwmonChip, string, HardwareInfo> hardware)
    {
        var chips = _superIo.Select((superIo, position) => new Listed(superIo, position, IsKnown(superIo))).ToArray();
        var names = new MainboardSensorNames();
        var found = new List<(HwmonChip Chip, string Name, List<Candidate> Sensors)>();
        var isBoardKnown = chips.Any(chip => chip.IsKnown);

        foreach (var chip in chips.Where(chip => chip.IsKnown))
        {
            found.Add(Describe(chip, names));
        }

        foreach (var controller in _named.Where(chip => chip.Name == AsusController))
        {
            // The tables name what both can read, and the Windows service leaves those of the controller out on such a board.
            var taken = isBoardKnown ? found.SelectMany(chip => chip.Sensors).Select(sensor => (sensor.Type, sensor.Name)).ToHashSet() : [];

            found.Add((controller, "Embedded Controller", FromLabels(controller, names, taken)));
        }

        foreach (var chip in chips.Where(chip => !chip.IsKnown))
        {
            found.Add(Describe(chip, names));
        }

        foreach (var chipset in _named.Where(IsChipset))
        {
            found.Add((chipset, chipset.Name == AmdChipset ? "AMD Chipset" : "Intel Chipset", FromLabels(chipset, names, [], "Chipset")));
        }

        var board = found.SelectMany(chip => chip.Sensors).FirstOrDefault(sensor => sensor is { Type: SensorType.Temperature, Meaning: "System" })?.Value;
        var listed = new List<HwmonChip>();

        foreach (var (chip, name, sensors) in found)
        {
            var kept = sensors.Where(sensor => !IsColdProcessor(sensor, board)).ToArray();

            if (kept.Length == 0)
            {
                continue;
            }

            var device = hardware(chip, name);
            var interval = ReadIntervals.ForChip(device.Class, chip.Name);

            foreach (var sensor in kept)
            {
                _context.Add(ToSensor(device, chip, sensor, interval));
            }

            listed.Add(chip);
        }

        return listed;
    }

    /// <summary>The chipset's own temperature: Intel's through its thermal driver, AMD's (Promontory 21) through that of its USB controller.</summary>
    private static bool IsChipset(HwmonChip chip) => chip.Name == AmdChipset || chip.Name.StartsWith("pch_", StringComparison.Ordinal);

    private bool IsKnown(HwmonSuperIo chip)
    {
        MainboardSensorCatalog.Create(chip, _board, Number(chip), 0, new MainboardSensorNames(), out var isKnown);

        return isKnown;
    }

    // Two chips of one type are numbered in the order of their ports, as on Windows.
    private int Number(HwmonSuperIo chip) => _superIo.TakeWhile(other => other != chip).Count(other => other.Chip == chip.Chip);

    private (HwmonChip Chip, string Name, List<Candidate> Sensors) Describe(Listed listed, MainboardSensorNames names)
    {
        var superIo = listed.SuperIo;
        var sensors = new List<Candidate>();

        foreach (var definition in MainboardSensorCatalog.Create(superIo, _board, Number(superIo), listed.Position, names, out _))
        {
            if (superIo.Find(definition.Type, definition.Index) is not { } input)
            {
                continue;
            }

            // The divider of the board: the reading in front of it, as MainboardSensorDefinition.ToVoltage computes it.
            var gain = 1d;
            var offset = 0d;

            if (definition.Type == SensorType.Voltage)
            {
                if (!Corrections.TryGetValue((_board.Model, definition.Index), out var factor))
                {
                    factor = 1 + ((double)definition.Ri / definition.Rf);
                    offset = -definition.Vf * definition.Ri / definition.Rf;
                }

                if (factor is null)
                {
                    continue;
                }

                gain = factor.Value;
            }

            var meaning = SensorIdentity.WithoutNote(definition.Name)[MainboardSensorNames.Prefix.Length..];
            var value = _pass.Integer(superIo.Hwmon.File(input.Channel, "input")) * (input.Factor * gain) + offset;

            // A read that failed says nothing about the sensor; on a board the tables do not know the catalog has left it out.
            if (value is null || IsPlausible(definition.Type, meaning, value))
            {
                sensors.Add(new Candidate(definition.Type, definition.Name, meaning, input.Channel, input.Factor * gain, offset, value));
            }
        }

        // The firmware of an NCT668X decides which channel is which; the kernel reads it and labels them.
        if (SuperIoLayout.IsEsio(superIo.Chip))
        {
            sensors.InsertRange(0, FromLabels(superIo.Hwmon, names, [], type: "temp"));
        }

        return (superIo.Hwmon, ChipName.GetName(superIo.Chip), sensors);
    }

    // A chip whose driver knows what it reads, or that reads one thing only.
    private List<Candidate> FromLabels(HwmonChip chip, MainboardSensorNames names, HashSet<(SensorType Type, string Name)> taken, string? unlabelled = null, string? type = null)
    {
        var sensors = new List<(Candidate Sensor, string SortKey)>();

        foreach (var channel in chip.Channels.Where(channel => channel.Has("input") && (type is null || channel.Type == type)))
        {
            if (Kind(channel.Type) is not { } kind || Meaning(kind.Type, channel.Label ?? unlabelled) is not { } meaning
                || taken.Contains((kind.Type, MainboardSensorNames.Prefix + meaning)))
            {
                continue;
            }

            var value = _pass.Integer(chip.File(channel, "input")) * kind.Factor;

            if (value is null || IsPlausible(kind.Type, meaning, value))
            {
                sensors.Add((new Candidate(kind.Type, string.Empty, meaning, channel, kind.Factor, 0, value), MainboardSensorNames.SortKey(kind.Type, meaning, 0, channel.Number)));
            }
        }

        return [.. sensors.OrderBy(sensor => sensor.SortKey, MainboardSensorNames.SortKeyOrder)
            .Select(sensor => sensor.Sensor with { Name = names.Claim(sensor.Sensor.Type, sensor.Sensor.Meaning, false) })];
    }

    private static (SensorType Type, double Factor)? Kind(string type) => type switch
    {
        "temp" => (SensorType.Temperature, 0.001),
        "fan" => (SensorType.Fan, 1),
        "in" => (SensorType.Voltage, 0.001),
        "curr" => (SensorType.Current, 0.001),
        "power" => (SensorType.Power, 0.000_001),
        _ => null,
    };

    private static string? Meaning(SensorType type, string? label)
    {
        if (label?.Replace('_', ' ').Trim() is not { Length: > 0 } text)
        {
            return null;
        }

        if (type == SensorType.Temperature)
        {
            // The labels of an NCT668X: "PECI 0.0", "AMD TSI Addr 98h", "PCH CHIP", "Local".
            text = text switch
            {
                "PECI 0.0" or "AMD TSI Addr 98h" => "CPU",
                "PCH CHIP" => "Chipset",
                "Local" => "System",
                _ => text,
            };
        }

        // The driver counts the turns of a flow meter.
        return type == SensorType.Fan && text.Contains("Flow", StringComparison.OrdinalIgnoreCase) ? text : MainboardSensorNames.Unify(type, text);
    }

    private static bool IsPlausible(SensorType type, string meaning, double? value) => type switch
    {
        // The limits of MainboardSensorCatalog for a board it does not know.
        SensorType.Temperature => value is >= 1 and <= 110,
        SensorType.Voltage when meaning is "+12V" or "+5V" => MainboardSensorCatalog.IsSupply(meaning, (float?)value),
        _ => true,
    };

    private static bool IsColdProcessor(Candidate sensor, double? board) =>
        sensor.Type == SensorType.Temperature && sensor.Meaning.StartsWith("CPU", StringComparison.Ordinal) && sensor.Value < board - ProcessorBelowBoard;

    private static LinuxSensor ToSensor(HardwareInfo hardware, HwmonChip chip, Candidate sensor, TimeSpan interval)
    {
        var file = chip.File(sensor.Channel, "input");
        var kind = sensor.Type switch
        {
            SensorType.Temperature => SensorKind.Temperature,
            SensorType.Fan => SensorKind.Fan,
            SensorType.Current => SensorKind.Current,
            SensorType.Power => SensorKind.Power,
            _ => SensorKind.Voltage,
        };

        return LinuxSensor.Create(
            hardware,
            kind,
            sensor.Channel.Number,
            sensor.Name,
            pass => pass.Integer(file, interval) is { } raw && Math.Round((raw * sensor.Factor) + sensor.Offset, 3) is var value
                && (kind != SensorKind.Temperature || value is > Blank and < Hottest)
                    ? value
                    : null,
            wellKnown: false,
            interval: interval);
    }

    private sealed record Listed(HwmonSuperIo SuperIo, int Position, bool IsKnown);

    /// <param name="Type">What it measures.</param>
    /// <param name="Name">Its full name.</param>
    /// <param name="Meaning">The name without "Mainboard" and the note of an estimate.</param>
    /// <param name="Channel">Where the kernel shows it.</param>
    /// <param name="Factor">From the kernel's number to the unit.</param>
    /// <param name="Offset">Added after that.</param>
    /// <param name="Value">The value when the hardware was discovered.</param>
    private sealed record Candidate(SensorType Type, string Name, string Meaning, HwmonChannel Channel, double Factor, double Offset, double? Value);
}
