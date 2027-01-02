// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc;

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard;

/// <summary>
/// Decides which sensors a Super I/O chip gets on a board, and their names.
/// <para>
/// A board in <see cref="MainboardSensorTables" /> gets its own names. Any other board gets, input by input, the first
/// of these that applies: what the chip itself tells, what most known boards of its group use the input for (an
/// estimate, marked as one), the plain name of the input. The group is the maker together with the chipset, the socket
/// or, last, nothing else: a maker keeps the wiring within a platform and changes it with the next one.
/// </para>
/// </summary>
internal static class MainboardSensorCatalog
{
    // An estimate needs this many boards that use the input, and this share of them that agree. All boards of a maker
    // together have to agree almost completely: ASRock's VRM input of the AM4 boards has another use on the later ones.
    // MainboardSensorEstimateTest measures how often the estimates are right.
    internal const int MinimumBoardsOfPlatform = 3;
    internal const int MinimumBoardsOfMaker = 10;
    internal const double MinimumShareOfPlatform = 0.8;
    internal const double MinimumShareOfMaker = 0.9;

    // Only these two show by themselves whether the divider is right: the power supply keeps them within 5 %. Two dividers
    // that differ by less than 1 % are the same, the tables have 12 and 11.98 for the same rail.
    private static readonly IReadOnlyDictionary<string, float> SupplyVoltages = new Dictionary<string, float> { ["+12V"] = 12, ["+5V"] = 5 };
    private const float SupplyTolerance = 0.1f;
    private const float DividerTolerance = 0.01f;

    // An input without a sensor reads far off or at a limit of the register.
    private const float LowestPlausibleTemperature = 1;
    private const float HighestPlausibleTemperature = 110;

    // The inputs 0 to 7 (PECI, CPUTIN, SYSTIN, AUXTIN0 to 4) are the same on all these chips, the later ones are not.
    private const int NuvotonCommonTemperatures = 8;

    // "B650", "X870", "Z790", "TRX50" in the name of a board or of a model of the tables.
    private static readonly Regex ChipsetName = new(@"(?<![A-Z0-9])(TRX\d{2}|WRX\d{2}|[ABHQWXZC]\d{2,3})(?=[^0-9]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// The sensors of a chip.
    /// </summary>
    /// <param name="superIO">The chip, read once: an input without a known meaning is only listed with a plausible value.</param>
    /// <param name="board">The mainboard.</param>
    /// <param name="chipIndex">The position among the chips of the same type, for the tables.</param>
    /// <param name="chipPosition">The position among all chips of the board, for the sort keys.</param>
    /// <param name="names">The names taken on this board so far.</param>
    /// <param name="isKnownBoard">Whether the tables have this board.</param>
    public static IReadOnlyList<MainboardSensorDefinition> Create(ISuperIO superIO, MainboardIdentity board, int chipIndex, int chipPosition, MainboardSensorNames names, out bool isKnownBoard)
    {
        IReadOnlyList<Input> own = GetInputs(superIO, board.Manufacturer, board.Model, chipIndex);
        IReadOnlyList<Input> standard = GetInputs(superIO, board.Manufacturer, Model.Unknown, chipIndex);
        isKnownBoard = board.Model != Model.Unknown && !own.SequenceEqual(standard);

        var resolved = new List<(Input Input, string Name, MainboardSensorOrigin Origin, string Evidence)>();
        if (isKnownBoard || superIO.Chip == Chip.IPMI)
        {
            foreach (Input input in own)
            {
                if (TryResolveOnKnownBoard(superIO, input, out string name, out MainboardSensorOrigin origin))
                    resolved.Add((input, name, origin, origin == MainboardSensorOrigin.Board ? "table" : "input"));
            }

            // The tables list the processor twice on some AM5 boards of ASUS, since the version of the BIOS decides which of the two
            // inputs has it. The other one reads nothing.
            bool IsProcessor(Input input, string name) => input.Type == SensorType.Temperature && name == "CPU";
            if (resolved.Any(sensor => IsProcessor(sensor.Input, sensor.Name) && IsPlausible(superIO.Temperatures[sensor.Input.Index])))
                resolved.RemoveAll(sensor => IsProcessor(sensor.Input, sensor.Name) && !IsPlausible(superIO.Temperatures[sensor.Input.Index]));
        }
        else
        {
            IReadOnlyList<BoardInputs> others = GetOtherBoards(superIO, board, chipIndex, standard);
            MainboardAddition addition = MainboardAdditions.Find(board);
            foreach (Input input in GetAllInputs(superIO, board, standard))
            {
                if (addition?.GetInput(input.Type, input.Index) is { } reported)
                {
                    if (IsConnected(superIO, input))
                    {
                        resolved.Add((new Input(input.Type, input.Index, reported.Name, false, reported.Ri, reported.Rf, 0),
                                      MainboardSensorNames.Unify(input.Type, reported.Name),
                                      addition.IsConfirmed ? MainboardSensorOrigin.Board : MainboardSensorOrigin.Estimate,
                                      "report of a user"));
                    }

                    continue;
                }

                if (TryResolveOnUnknownBoard(superIO, board, input, others, out string name, out MainboardSensorOrigin origin, out string evidence))
                    resolved.Add((input, name, origin, evidence));
                else if (TryEstimateSupply(superIO, input, others, out Input supply, out evidence))
                    resolved.Add((supply, supply.Name, MainboardSensorOrigin.Estimate, evidence));
            }
        }

        // Names are given in the order of the list, so of two sensors with the same meaning the first is the unnumbered one.
        return resolved
            .Select(sensor => (Sensor: sensor, SortKey: MainboardSensorNames.SortKey(sensor.Input.Type, sensor.Name, chipPosition, sensor.Input.Index)))
            .OrderBy(entry => entry.SortKey, MainboardSensorNames.SortKeyOrder)
            .Select(entry => new MainboardSensorDefinition(entry.Sensor.Input.Type,
                                                           entry.Sensor.Input.Index,
                                                           names.Claim(entry.Sensor.Input.Type, entry.Sensor.Name, entry.Sensor.Origin == MainboardSensorOrigin.Estimate),
                                                           entry.SortKey,
                                                           entry.Sensor.Origin,
                                                           entry.Sensor.Evidence,
                                                           entry.Sensor.Input.Ri,
                                                           entry.Sensor.Input.Rf,
                                                           entry.Sensor.Input.Vf))
            .ToArray();
    }

    /// <summary>
    /// The chipset in the name of a board or model, or null.
    /// </summary>
    internal static string GetChipset(string name)
    {
        Match match = ChipsetName.Match((name ?? string.Empty).Replace('_', ' '));
        return match.Success ? match.Groups[1].Value.ToUpperInvariant() : null;
    }

    /// <summary>
    /// The socket of a chipset, or null.
    /// </summary>
    internal static string GetSocket(string chipset) => chipset switch
    {
        "A320" or "B350" or "X370" or "B450" or "X470" or "A520" or "B550" or "X570" => "AM4",
        "A620" or "B650" or "X670" or "B840" or "B850" or "X870" => "AM5",
        "H110" or "B150" or "H170" or "Z170" or "B250" or "H270" or "Z270" or "H310" or "B360" or "B365" or "H370" or "Z370" or "Z390" => "LGA1151",
        "H410" or "B460" or "H470" or "Z490" or "H510" or "B560" or "H570" or "Z590" => "LGA1200",
        "H610" or "B660" or "H670" or "Z690" or "B760" or "H770" or "Z790" => "LGA1700",
        "H810" or "B860" or "Z890" => "LGA1851",
        _ => null
    };

    /// <summary>
    /// What most boards of a group use an input for, or null without a clear answer. A few boards with the same chipset
    /// that do not agree leave it to the socket, which counts them too. If the boards with the socket do not agree,
    /// the other platforms of the maker would only hide that.
    /// </summary>
    internal static string Estimate(IReadOnlyList<BoardInputs> boards, SensorType type, int index, string chipset, out string evidence)
    {
        string socket = GetSocket(chipset);
        (IEnumerable<BoardInputs> Boards, int Minimum, double Share, string Name)[] groups =
        [
            (chipset == null ? [] : boards.Where(board => board.Chipset == chipset), MinimumBoardsOfPlatform, MinimumShareOfPlatform, chipset),
            (socket == null ? [] : boards.Where(board => GetSocket(board.Chipset) == socket), MinimumBoardsOfPlatform, MinimumShareOfPlatform, socket),
            (boards, MinimumBoardsOfMaker, MinimumShareOfMaker, "all")
        ];

        evidence = null;
        foreach ((IEnumerable<BoardInputs> group, int minimum, double share, string groupName) in groups)
        {
            string[] names = GetNames(group, type, index);
            if (names.Length < minimum)
                continue;

            string name = Vote(names, share, groupName, out evidence);
            if (name != null || groupName == socket)
                return name;
        }

        return null;
    }

    /// <summary>
    /// The input as +12 V or +5 V of the power supply, with the divider the boards of the maker have there, or null if they
    /// do not agree on both. ASUS has the same ones on every platform, ASRock another one with almost every chipset.
    /// </summary>
    internal static Input EstimateSupply(IReadOnlyList<BoardInputs> boards, int index, out string evidence)
    {
        evidence = null;
        Input[] inputs = GetNamedInputs(boards, SensorType.Voltage, index).Where(input => input.Vf == 0).ToArray();
        if (inputs.Length < MinimumBoardsOfMaker)
            return null;

        Input divider = inputs.GroupBy(input => (Name: MainboardSensorNames.Unify(input.Type, input.Name), input.Ri, input.Rf))
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key.Name, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Ri)
            .Select(group => new Input(SensorType.Voltage, index, group.Key.Name, false, group.Key.Ri, group.Key.Rf, 0))
            .First();

        if (!SupplyVoltages.ContainsKey(divider.Name))
            return null;

        int agreeing = inputs.Count(input => MainboardSensorNames.Unify(input.Type, input.Name) == divider.Name && Math.Abs((GetFactor(input) / GetFactor(divider)) - 1) < DividerTolerance);
        evidence = $"{agreeing} of {inputs.Length} all boards";
        return agreeing >= MinimumShareOfMaker * inputs.Length ? divider : null;
    }

    /// <summary>
    /// The boards of the tables that have the chip family and their own names, without the given board.
    /// </summary>
    internal static IReadOnlyList<BoardInputs> GetOtherBoards(ISuperIO superIO, MainboardIdentity board, int chipIndex, IReadOnlyList<Input> standard)
    {
        if (!SupportsEstimates(superIO.Chip))
            return [];

        var boards = new List<BoardInputs>();
        foreach (Model model in Enum.GetValues<Model>())
        {
            if (model == Model.Unknown || model == board.Model)
                continue;

            IReadOnlyList<Input> inputs = GetInputs(superIO, board.Manufacturer, model, chipIndex);
            if (!inputs.SequenceEqual(standard))
                boards.Add(new BoardInputs(model, GetChipset(model.ToString()), inputs));
        }

        return boards;
    }

    /// <summary>
    /// The inputs the tables list for a model, each once.
    /// </summary>
    internal static IReadOnlyList<Input> GetInputs(ISuperIO superIO, Manufacturer manufacturer, Model model, int chipIndex)
    {
        MainboardSensorTables.GetBoardSpecificConfiguration(superIO,
                                                            manufacturer,
                                                            model,
                                                            chipIndex,
                                                            out IList<Voltage> voltages,
                                                            out IList<Temperature> temperatures,
                                                            out IList<Fan> fans,
                                                            out _);

        return temperatures.Where(temperature => temperature.Index < superIO.Temperatures.Length)
            .Select(temperature => new Input(SensorType.Temperature, temperature.Index, temperature.Name, false, 0, 1, 0))
            .Concat(fans.Where(fan => fan.Index < superIO.Fans.Length)
                .Select(fan => new Input(SensorType.Fan, fan.Index, fan.Name, false, 0, 1, 0)))
            .Concat(voltages.Where(voltage => voltage.Index < superIO.Voltages.Length)
                .Select(voltage => new Input(SensorType.Voltage, voltage.Index, voltage.Name, voltage.Hidden, voltage.Ri, voltage.Rf, voltage.Vf)))
            .GroupBy(input => (input.Type, input.Index))
            .Select(group => group.First())
            .ToArray();
    }

    private static bool TryResolveOnKnownBoard(ISuperIO superIO, Input input, out string name, out MainboardSensorOrigin origin)
    {
        origin = MainboardSensorOrigin.Board;
        name = null;

        if (input.Hidden || MainboardSensorNames.IsUnused(input.Name) || IsNotMeasured(superIO, input))
            return false;

        if (!MainboardSensorNames.IsUnnamed(input.Name))
        {
            // The names of relayed values are lists of what the chip could deliver; only some of them exist on a board.
            if (input.Type == SensorType.Temperature && MainboardSensorNames.IsRelayed(input.Name) && !IsPlausible(superIO.Temperatures[input.Index]))
                return false;

            name = MainboardSensorNames.Unify(input.Type, input.Name);
            return true;
        }

        // The table knows the board but not this input. A voltage without a name has no known divider either.
        origin = MainboardSensorOrigin.Unnamed;
        return input.Type switch
        {
            SensorType.Temperature => IsPlausible(superIO.Temperatures[input.Index]) && TryNameByInput(superIO, input, out name),
            SensorType.Fan => TryNameByInput(superIO, input, out name),
            _ => false
        };
    }

    private static bool TryResolveOnUnknownBoard(ISuperIO superIO, MainboardIdentity board, Input input, IReadOnlyList<BoardInputs> others, out string name, out MainboardSensorOrigin origin, out string evidence)
    {
        name = null;
        origin = MainboardSensorOrigin.Chip;
        evidence = "chip";

        if (IsNotMeasured(superIO, input))
            return false;

        switch (input.Type)
        {
            // The dividers differ from board to board. Only the supplies inside the chip have the same one everywhere.
            case SensorType.Voltage:
                if (input.Hidden || MainboardSensorNames.IsUnnamed(input.Name) || HasDividerOfTheBoard(superIO.Chip, input))
                    return false;

                name = MainboardSensorNames.Unify(input.Type, input.Name);
                return true;

            case SensorType.Fan:
                if (superIO.Fans[input.Index] == null)
                    return false;

                break;

            default:
                if (!IsPlausible(superIO.Temperatures[input.Index]))
                    return false;

                SuperIoSource source = superIO.GetTemperatureSource(input.Index);
                name = source.Kind switch
                {
                    SuperIoSourceKind.Processor => "CPU",
                    SuperIoSourceKind.Chipset => "Chipset",
                    SuperIoSourceKind.Memory => "DIMM",
                    _ => null
                };

                if (name != null)
                {
                    evidence = source.Name;
                    return true;
                }

                if (source.Kind == SuperIoSourceKind.Internal)
                    return false;

                break;
        }

        if (!MainboardSensorNames.IsUnnamed(input.Name))
        {
            name = MainboardSensorNames.Unify(input.Type, input.Name);
            return true;
        }

        if (input.Type != SensorType.Temperature || !IsNuvoton(superIO.Chip) || input.Index < NuvotonCommonTemperatures)
        {
            name = Estimate(others, input.Type, input.Index, GetChipset(board.ProductName), out evidence);
            if (name != null)
            {
                origin = MainboardSensorOrigin.Estimate;
                return true;
            }
        }

        // The makers mostly, but not always, follow the names of these two inputs: on ASUS' AM5 boards CPUTIN is the VRM.
        SuperIoSource intended = input.Type == SensorType.Temperature ? superIO.GetTemperatureSource(input.Index) : SuperIoSource.Unknown;
        if (intended.Kind is SuperIoSourceKind.ProcessorSocket or SuperIoSourceKind.Board)
        {
            name = intended.Kind == SuperIoSourceKind.Board ? "System" : "CPU Socket";
            origin = MainboardSensorOrigin.Estimate;
            evidence = intended.Name;
            return true;
        }

        origin = MainboardSensorOrigin.Unnamed;
        evidence ??= "input";
        return TryNameByInput(superIO, input, out name);
    }

    // An unknown board can still have another divider. Then the value is far from what the power supply delivers.
    private static bool TryEstimateSupply(ISuperIO superIO, Input input, IReadOnlyList<BoardInputs> others, out Input supply, out string evidence)
    {
        supply = null;
        evidence = null;
        if (input.Type != SensorType.Voltage || !IsNuvoton(superIO.Chip) || IsNotMeasured(superIO, input))
            return false;

        supply = EstimateSupply(others, input.Index, out evidence);
        return supply != null && IsSupply(supply.Name, superIO.Voltages[input.Index] * GetFactor(supply));
    }

    internal static bool IsSupply(string name, float? voltage)
        => voltage != null && SupplyVoltages.TryGetValue(name, out float nominal) && Math.Abs((voltage.Value / nominal) - 1) <= SupplyTolerance;

    private static float GetFactor(Input input) => 1 + (input.Ri / input.Rf);

    // The name of an input nobody knows the meaning of: that of the chip's documentation, else its number.
    private static bool TryNameByInput(ISuperIO superIO, Input input, out string name)
    {
        if (input.Type == SensorType.Fan)
        {
            name = $"Fan #{input.Index + 1}";
            return true;
        }

        SuperIoSource source = superIO.GetTemperatureSource(input.Index);
        name = source.Kind == SuperIoSourceKind.Unknown ? $"Temperature #{input.Index + 1}" : source.Name;

        // Not the header T_SENSOR of ASUS' boards, which their embedded controller reads: the pin of the chip is mostly
        // open there and shows some other value (issue 541). The tables call it a thermistor, too.
        if (name == "TSENSOR")
            name = "Thermistor";

        return source.Kind != SuperIoSourceKind.Internal;
    }

    // All inputs of the chip on a board without a table entry: the tables' defaults list some of them, by chip and maker.
    private static IEnumerable<Input> GetAllInputs(ISuperIO superIO, MainboardIdentity board, IReadOnlyList<Input> standard)
    {
        // The defaults of the NCT668X are the layout of MSI's firmware. Other makers use the chip with their own; there
        // its channels tell their source, but not the divider in front of a voltage. For the NCT6683D the tables have the
        // layout of the NCT67xx, whose first input is the core voltage and not +12 V.
        bool isForeignFirmware = IsNct668X(superIO.Chip) && (board.Manufacturer != Manufacturer.MSI || superIO.Chip == Chip.NCT6683D);

        Input Get(SensorType type, int index)
        {
            Input input = isForeignFirmware ? null : standard.FirstOrDefault(candidate => candidate.Type == type && candidate.Index == index);
            return input ?? new Input(type, index, string.Empty, true, 0, 1, 0);
        }

        return Enumerable.Range(0, superIO.Temperatures.Length).Select(index => Get(SensorType.Temperature, index))
            .Concat(Enumerable.Range(0, superIO.Fans.Length).Select(index => Get(SensorType.Fan, index)))
            .Concat(Enumerable.Range(0, superIO.Voltages.Length).Select(index => Get(SensorType.Voltage, index)));
    }

    private static string[] GetNames(IEnumerable<BoardInputs> boards, SensorType type, int index)
        => GetNamedInputs(boards, type, index).Select(input => MainboardSensorNames.Unify(type, input.Name)).ToArray();

    private static IEnumerable<Input> GetNamedInputs(IEnumerable<BoardInputs> boards, SensorType type, int index) => boards
        .Select(board => board.Inputs.FirstOrDefault(input => input.Type == type && input.Index == index))
        .Where(input => input != null && !input.Hidden && !MainboardSensorNames.IsUnnamed(input.Name) && !MainboardSensorNames.IsRelayed(input.Name));

    private static string Vote(string[] names, double minimumShare, string group, out string evidence)
    {
        // "System" and "System #1" are the same meaning; the more frequent spelling wins.
        var meaning = names.GroupBy(name => Regex.Replace(name, @" #1$", string.Empty))
            .OrderByDescending(spellings => spellings.Count())
            .ThenBy(spellings => spellings.Key, StringComparer.Ordinal)
            .First();

        evidence = $"{meaning.Count()} of {names.Length} {group} boards";
        if (meaning.Count() < minimumShare * names.Length)
            return null;

        return meaning.GroupBy(name => name).OrderByDescending(spelling => spelling.Count()).ThenBy(spelling => spelling.Key, StringComparer.Ordinal).First().Key;
    }

    // It would be listed forever without a value. An input that only reads nothing at the start, as the voltage of a
    // graphics unit at rest, stays: the choice of the user must not depend on it.
    private static bool IsNotMeasured(ISuperIO superIO, Input input) => input.Type == SensorType.Voltage && !superIO.IsVoltageMeasured(input.Index);

    // Boards put a divider in front of these inputs or not; the tables have both. Of the 105 boards with these chips and a
    // name for the core voltage 43 have one, with the factor 1.11 or 2, also boards with the same chip and socket as others
    // without. The processor usually reports its core voltage itself.
    private static bool HasDividerOfTheBoard(Chip chip, Input input) => IsNuvoton(chip) && !IsNct668X(chip) && MainboardSensorNames.Unify(input.Type, input.Name) is "CPU Termination" or "Vcore";

    private static bool IsConnected(ISuperIO superIO, Input input) => input.Type switch
    {
        SensorType.Temperature => IsPlausible(superIO.Temperatures[input.Index]),
        SensorType.Fan => superIO.Fans[input.Index] != null,
        _ => !IsNotMeasured(superIO, input)
    };

    private static bool IsPlausible(float? temperature) => temperature is >= LowestPlausibleTemperature and <= HighestPlausibleTemperature;

    private static bool IsNuvoton(Chip chip) => chip.ToString().StartsWith("NCT", StringComparison.Ordinal);

    private static bool IsNct668X(Chip chip) => chip is Chip.NCT6683D or Chip.NCT6686D or Chip.NCT6687D or Chip.NCT6687DR;

    // On these chips the firmware or the model decides what an input number means, so other boards tell nothing.
    private static bool SupportsEstimates(Chip chip) => !IsNct668X(chip) && chip is not (Chip.NCT6796DS or Chip.NCT5585D or Chip.IPMI);

    /// <summary>
    /// One input of a chip, as the tables describe it.
    /// </summary>
    internal sealed record Input(SensorType Type, int Index, string Name, bool Hidden, float Ri, float Rf, float Vf);

    /// <summary>
    /// The inputs of one board of the tables.
    /// </summary>
    internal sealed record BoardInputs(Model Model, string Chipset, IReadOnlyList<Input> Inputs);
}
