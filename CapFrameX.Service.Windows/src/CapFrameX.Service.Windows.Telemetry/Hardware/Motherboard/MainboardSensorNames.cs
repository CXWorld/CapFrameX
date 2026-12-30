// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard;

/// <summary>
/// Names and sort keys of the mainboard's sensors.
/// <para>
/// Every name starts with <see cref="Prefix" />: the tile designer takes a sensor whose name starts with "CPU" or
/// "GPU" for one of the processor or the graphics card. The tables spell the same thing in many ways ("VRM MOS",
/// "MOS", "VREG"), so the names are unified. Numbers printed on the board ("System Fan #3") stay.
/// </para>
/// <para>
/// The sort key is "kind_rank_number_chip_input": temperatures, fans, flow, voltages, currents, powers; in each kind
/// what matters most first. It does not depend on how a name is known, so a sensor whose estimate becomes a table
/// entry keeps its place and the settings of the user.
/// </para>
/// One instance serves all chips of a board and keeps the names unique per sensor type.
/// </summary>
internal sealed class MainboardSensorNames
{
    public const string Prefix = "Mainboard ";
    public const string EstimateSuffix = " (est.)";

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // Names the tables give to inputs whose meaning is unknown: "Temperature #4", "Voltage #7", "Fan #", "Unknown_4", "#Unused #0".
    private static readonly Regex Unnamed = new(@"^(?:Temperature|Voltage|Fan|Sensor|Unknown Temperature)\s*#?\s*\d*$|^#?Unused|^Unknown|^Reserved", Options);

    // Values the chip relays or calculates. They have a name, but often no value and no place on the board.
    private static readonly Regex Relayed = new(@"^(?:Virtual|VIRTUAL_TEMP|SMBus|Device|Agent|PECI|PCH (?:CPU|MCH|Chip CPU Max)|CPU Calibrated|Auxiliary|AUX) ?.*$", Options);

    private static readonly Regex Number = new(@"(?:#| )(\d+)[A-Z]?(?:/[A-Z])?(?: / Pump)?$", Options);

    // First match wins. The rank orders the temperatures.
    private static readonly (Regex Pattern, string Name, int Rank)[] Temperatures =
    [
        (new Regex(@"^(?:VSoC MOS|Core SoC|VRM SoC)$", Options), "VRM SoC", 1),
        (new Regex(@"^(?:VRM MOS|VRM|MOS|MOS CPU|VREG|CPU PWM|Core VRM)(?<n> #\d+)?$", Options), "VRM", 1),
        (new Regex(@"^(?:Motherboard|Mainboard|System)(?:(?<n> #\d+)| ?(?<d>\d))?$", Options), "System", 0),
        (new Regex(@"^(?:PCH|Chipset|PCH Chip)(?<n> #\d+)?$", Options), "Chipset", 2),
        (new Regex(@"^(?:Chipset B)$", Options), "Chipset #2", 2),
        (new Regex(@"^(?:PCH .*|Northbridge|Southbridge)$", Options), null, 2),
        (new Regex(@"^(?:CPU Core|CPU|CPU \(PECI\)|PECI 0)$", Options), "CPU", 3),
        (new Regex(@"^CPUTIN$", Options), "CPU Socket", 3),
        (new Regex(@"^(?:CPU|PECI).*$", Options), null, 3),
        (new Regex(@"^DIMM Thermistor$", Options), "DIMM", 4),
        (new Regex(@"^(?:DIMM|Agent).*$", Options), null, 4),
        (new Regex(@"^PCI-?E(?<r>.*)$", Options), "PCIe", 5),
        (new Regex(@"^M\.?2(?<n> #\d+)?$", Options), "M.2", 6),
        (new Regex(@"^(?:T[_ -]?Sensor)(?<n> #?\d+)?$", Options), "T Sensor", 7),
        (new Regex(@"^(?:Thermistor Sensor)(?:(?<n> #\d+)| (?<d>\d))?$", Options), "Thermistor", 7),
        (new Regex(@"^(?:External|Probe).*$", Options), null, 7),
        (new Regex(@"^Water.*$", Options), null, 8)
    ];

    private static readonly (Regex Pattern, int Rank)[] Fans =
    [
        (new Regex(@"^CPU1?(?: Fan)?(?: #?\d+)?(?: / Pump)?$", Options), 0),
        (new Regex(@"^CPU Optional", Options), 1),
        (new Regex(@"^(?!System|Chassis).*Pump", Options), 2),
        (new Regex(@"^(?:System|Chassis)", Options), 3)
    ];

    // The same header in other words: "Chassis Fan 1", "CPU_OPT", "Waterpump", "HAMP".
    private static readonly (Regex Pattern, string Unified)[] FanSpellings =
    [
        (new Regex(@"^CPU(?:[ _]OPT(?:IONAL)?(?: Fan)?| Fan Optional)$", Options), "CPU Optional Fan"),
        (new Regex(@"^HAMP(?: Fan)?$", Options), "High Amp Fan"),
        (new Regex(@"^Water ?pump", Options), "Water Pump"),
        (new Regex(@"\bfan\b", Options), "Fan"),
        (new Regex(@"(?<=Fan|Pump) (?=\d+$)", Options), " #")
    ];

    private static readonly (Regex Pattern, int Rank)[] Voltages =
    [
        (new Regex(@"^\+12V$", Options), 0),
        (new Regex(@"^\+5V$", Options), 1),
        (new Regex(@"^\+3\.3V$", Options), 2),
        (new Regex(@"^Vcore$", Options), 3),
        (new Regex(@"^(?:Vcore|CPU|VDDCR|VCC|IVR|iGPU)", Options), 4),
        (new Regex(@"DIMM|DRAM|DDR|Memory", Options), 5),
        (new Regex(@"PCH|Chipset|^PM ", Options), 6),
        (new Regex(@"Standby|VSB|Battery|VBat", Options), 8)
    ];

    private const int OtherRank = 7;

    /// <summary>
    /// The order of the sort keys: number by number, as the overlay lists compare them.
    /// </summary>
    public static readonly IComparer<string> SortKeyOrder = Comparer<string>.Create((x, y) =>
    {
        int[] left = Array.ConvertAll(x.Split('_'), int.Parse);
        int[] right = Array.ConvertAll(y.Split('_'), int.Parse);
        return ((IStructuralComparable)left).CompareTo(right, Comparer<int>.Default);
    });

    private readonly HashSet<(SensorType Type, string Name)> _taken = [];

    /// <summary>
    /// Whether a name from the tables says nothing about the input.
    /// </summary>
    public static bool IsUnnamed(string name) => string.IsNullOrWhiteSpace(name) || Unnamed.IsMatch(name.Trim());

    /// <summary>
    /// Whether the tables say that a board does not use the input.
    /// </summary>
    public static bool IsUnused(string name) => name.Trim().TrimStart('#').StartsWith("Unused", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a name from the tables stands for a value the chip relays or calculates.
    /// </summary>
    public static bool IsRelayed(string name) => Relayed.IsMatch(name.Trim());

    /// <summary>
    /// The unified name without prefix.
    /// </summary>
    public static string Unify(SensorType type, string name)
    {
        name = name.Trim();

        switch (type)
        {
            case SensorType.Temperature:
                foreach ((Regex pattern, string unified, int _) in Temperatures)
                {
                    Match match = pattern.Match(name);
                    if (!match.Success)
                        continue;

                    if (unified == null)
                        return name;

                    string number = match.Groups["n"].Value.Trim().TrimStart('#');
                    if (number.Length == 0)
                        number = match.Groups["d"].Value;

                    return unified + match.Groups["r"].Value + (number.Length > 0 ? " #" + number : string.Empty);
                }

                return name;

            case SensorType.Fan:
                foreach ((Regex pattern, string unified) in FanSpellings)
                    name = pattern.Replace(name, unified);

                if (Regex.IsMatch(name, "Fan|Pump", Options))
                    return name;

                // "Chassis #1", "CPU1", "MOS": the tables of some boards leave out what every other one adds.
                Match numbered = Regex.Match(name, @"^(?<name>\D+?) ?#?(?<n>\d+)$", Options);
                return numbered.Success ? $"{numbered.Groups["name"].Value} Fan #{numbered.Groups["n"].Value}" : name + " Fan";

            case SensorType.Voltage:
                return Regex.IsMatch(name, "^VCore$", Options) ? "Vcore" : name;

            default:
                return name;
        }
    }

    /// <summary>
    /// The full name of a sensor, with a number if another sensor of the type has it already.
    /// </summary>
    public string Claim(SensorType type, string unified, bool estimated)
    {
        string suffix = estimated ? EstimateSuffix : string.Empty;
        string stem = Regex.Replace(unified, @" #\d+$", string.Empty);
        string name = unified;

        for (int number = 2; !_taken.Add((type, name)); number++)
            name = $"{stem} #{number}";

        return Prefix + name + suffix;
    }

    /// <summary>
    /// The place in the list, independent of the prefix and of how the name is known.
    /// </summary>
    /// <param name="type">The sensor type.</param>
    /// <param name="unified">The name as <see cref="Unify" /> returns it.</param>
    /// <param name="chip">The position of the chip on the board.</param>
    /// <param name="index">The input of the chip.</param>
    public static string SortKey(SensorType type, string unified, int chip, int index)
    {
        int kind = type switch
        {
            SensorType.Temperature => 0,
            SensorType.Fan => 1,
            SensorType.Flow => 2,
            SensorType.Voltage => 3,
            SensorType.Current => 4,
            SensorType.Power => 5,
            _ => 6
        };

        Match number = type == SensorType.Voltage ? Match.Empty : Number.Match(unified);
        int position = number.Success ? int.Parse(number.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        return FormattableString.Invariant($"{kind}_{Rank(type, unified)}_{position}_{chip}_{index}");
    }

    private static int Rank(SensorType type, string name)
    {
        // Inputs without a meaning come last, whatever their number.
        if (IsUnnamed(name))
            return OtherRank + 3;

        switch (type)
        {
            case SensorType.Temperature:
                foreach ((Regex pattern, string unified, int rank) in Temperatures)
                {
                    if (pattern.IsMatch(name) || (unified != null && name.StartsWith(unified, StringComparison.OrdinalIgnoreCase)))
                        return rank;
                }

                return OtherRank + 2;

            case SensorType.Fan:
                foreach ((Regex pattern, int rank) in Fans)
                {
                    if (pattern.IsMatch(name))
                        return rank;
                }

                return OtherRank;

            case SensorType.Voltage:
                foreach ((Regex pattern, int rank) in Voltages)
                {
                    if (pattern.IsMatch(name))
                        return rank;
                }

                return OtherRank;

            default:
                return 0;
        }
    }
}
