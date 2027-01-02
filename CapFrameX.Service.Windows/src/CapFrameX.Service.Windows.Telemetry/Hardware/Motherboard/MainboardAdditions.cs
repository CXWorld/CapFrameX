// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Linq;

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard;

/// <summary>
/// What users of CapFrameX reported about boards the tables of CapFrameX.Service.Monitoring do not have. It stands apart because
/// scripts/Update-MainboardTables.ps1 replaces the tables; once they have a board, its entry here goes
/// (MainboardAdditionsTest says so).
/// </summary>
/// <param name="ProductName">The board as it reports itself.</param>
/// <param name="IsConfirmed">Whether somebody compared the sensors of the entry in CapFrameX with another program on this board. Until then they are marked as estimates.</param>
/// <param name="ControllerOf">A board whose embedded controller has the same registers; <see cref="Model.Unknown" /> leaves the controller alone.</param>
/// <param name="ControllerSensors">Those of its sensors that this board has, too, by their names in the tables. Their order numbers them in their identifiers, so a new one goes to the end: otherwise it is selected for captures instead of the one that had its number.</param>
/// <param name="ControllerEstimates">Those of <paramref name="ControllerSensors" /> nobody could compare yet. They stay marked as estimates on a confirmed board, too.</param>
/// <param name="Inputs">Inputs of the Super I/O chip whose meaning or divider is known on this board.</param>
internal sealed record MainboardAddition(string ProductName, bool IsConfirmed, Model ControllerOf, string[] ControllerSensors, string[] ControllerEstimates, IReadOnlyList<MainboardAddition.Input> Inputs)
{
    /// <summary>
    /// One input of the Super I/O chip.
    /// </summary>
    /// <param name="Type">Temperature, fan or voltage.</param>
    /// <param name="Index">The number of the input.</param>
    /// <param name="Name">Its name, spelled as in the tables.</param>
    /// <param name="Ri">Input resistance of a voltage divider.</param>
    /// <param name="Rf">Reference resistance of a voltage divider.</param>
    internal sealed record Input(SensorType Type, int Index, string Name, float Ri = 0, float Rf = 1);

    public Input GetInput(SensorType type, int index) => Inputs.FirstOrDefault(input => input.Type == type && input.Index == index);

    /// <summary>
    /// Whether a sensor of the embedded controller is marked as an estimate.
    /// </summary>
    public bool IsEstimate(string controllerSensor) => !IsConfirmed || ControllerEstimates.Contains(controllerSensor);
}

internal static class MainboardAdditions
{
    public static IReadOnlyList<MainboardAddition> All { get; } =
    [
        // Issue 541, compared with HWiNFO on 2026-12-30. The dividers follow from the inputs in his log and all values HWiNFO
        // shows for them, which are steps of 8 mV times one factor each; no other factor fits. The board has headers for
        // water sensors and an optional fan of the processor (specification of ASUS). HWiNFO shows none of them, as nothing
        // is connected, so they stay estimates like "AIO Pump" and "CPU Fan" of the chip.
        new("ROG MAXIMUS Z790 APEX ENCORE",
            true,
            Model.ROG_MAXIMUS_Z790_HERO,
            ["VRM", "T Sensor", "Water In", "Water Out", "Water Flow", "CPU Optional Fan"],
            ["Water In", "Water Out", "Water Flow", "CPU Optional Fan"],
            [
                new(SensorType.Temperature, 2, "Motherboard"),
                new(SensorType.Fan, 0, "Chassis Fan #1"),
                new(SensorType.Fan, 2, "Chassis Fan #2"),
                new(SensorType.Fan, 3, "Extra Flow Fan"),
                new(SensorType.Fan, 5, "Water Pump"),
                new(SensorType.Voltage, 0, "Vcore", 11, 100),
                new(SensorType.Voltage, 1, "+5V", 4),
                new(SensorType.Voltage, 4, "+12V", 11),
                new(SensorType.Voltage, 5, "IVR Atom L2 Cluster #1"),
                new(SensorType.Voltage, 9, "CPU Termination", 1),
                new(SensorType.Voltage, 10, "IMC VDD", 122, 100),
                new(SensorType.Voltage, 11, "CPU L2", 1),
                new(SensorType.Voltage, 12, "PCH"),
                new(SensorType.Voltage, 13, "CPU System Agent", 1),
                new(SensorType.Voltage, 14, "CPU Input Auxiliary", 1)
            ]),

        // Compared in CapFrameX with HWiNFO on 2026-12-31. HWiNFO has no meaning for the inputs 5, 6, 12 and 15. The
        // registers of its embedded controller are not known, so it is not read.
        new("ROG STRIX Z790-A GAMING WIFI D4",
            true,
            Model.Unknown,
            [],
            [],
            [
                new(SensorType.Temperature, 2, "Motherboard"),
                new(SensorType.Fan, 1, "CPU Fan"),
                new(SensorType.Fan, 2, "Chassis Fan #2"),
                new(SensorType.Fan, 4, "Chassis Fan #4"),
                new(SensorType.Voltage, 0, "Vcore", 11, 100),
                new(SensorType.Voltage, 1, "+5V", 4),
                new(SensorType.Voltage, 4, "+12V", 11),
                new(SensorType.Voltage, 9, "CPU Termination", 1),
                new(SensorType.Voltage, 10, "DRAM", 122, 100),
                new(SensorType.Voltage, 11, "CPU L2", 1),
                new(SensorType.Voltage, 13, "CPU System Agent", 1),
                new(SensorType.Voltage, 14, "CPU Input Auxiliary", 1)
            ]),

        // Issue 541, a board of MAXSUN. VDD2 is what he asked for, and only AIDA64 showed it. The inputs follow from his log of
        // 2027-01-01 beside AIDA64: each is the only one that gives its value without a divider. The two fans follow from
        // their speeds. On 2027-01-02 he wrote that all works and showed VDD2 in CapFrameX: 1.408 V at idle, as in AIDA64,
        // and 1.432 V under load. The core voltage (input 0) is left out, as its divider is not known.
        new("MS Terminator B760M GKD5",
            true,
            Model.Unknown,
            [],
            [],
            [
                new(SensorType.Fan, 0, "Chassis Fan #1"),
                new(SensorType.Fan, 1, "CPU Fan"),
                new(SensorType.Voltage, 1, "CPU Input Auxiliary"),
                new(SensorType.Voltage, 4, "CPU VDD2"),
                new(SensorType.Voltage, 12, "PCH")
            ])
    ];

    /// <summary>
    /// The entry of a board, or null. A board of the tables has none.
    /// </summary>
    public static MainboardAddition Find(MainboardIdentity board) => board.Model != Model.Unknown
        ? null
        : All.FirstOrDefault(addition => addition.ProductName.Equals(board.ProductName.Trim(), StringComparison.OrdinalIgnoreCase));
}
