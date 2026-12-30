// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Linq;

namespace LibreHardwareMonitor.Hardware.Motherboard;

/// <summary>
/// What users of CapFrameX reported about boards the tables of LibreHardwareMonitor do not have. It stands apart because
/// scripts/Update-MainboardTables.ps1 replaces the tables; once they have a board, its entry here goes
/// (MainboardAdditionsTest says so).
/// </summary>
/// <param name="ProductName">The board as it reports itself.</param>
/// <param name="IsConfirmed">Whether somebody compared the sensors of the entry in CapFrameX with another program on this board. Until then they are marked as estimates.</param>
/// <param name="ControllerOf">A board whose embedded controller has the same registers.</param>
/// <param name="ControllerSensors">Those of its sensors that this board has, too, by their names in the tables.</param>
/// <param name="Inputs">Inputs of the Super I/O chip whose meaning or divider is known on this board.</param>
internal sealed record MainboardAddition(string ProductName, bool IsConfirmed, Model ControllerOf, string[] ControllerSensors, IReadOnlyList<MainboardAddition.Input> Inputs)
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
}

internal static class MainboardAdditions
{
    public static IReadOnlyList<MainboardAddition> All { get; } =
    [
        // Issue 541, compared with HWiNFO on 2026-12-30. All values HWiNFO shows for Vcore are steps of 8 mV times 1.11,
        // and so is the voltage its VRM reports. HWiNFO shows no water sensors of the controller. "AIO Pump" and "CPU Fan"
        // stay estimates: nothing is connected there.
        new("ROG MAXIMUS Z790 APEX ENCORE",
            true,
            Model.ROG_MAXIMUS_Z790_HERO,
            ["VRM", "T Sensor"],
            [
                new(SensorType.Temperature, 2, "Motherboard"),
                new(SensorType.Fan, 0, "Chassis Fan #1"),
                new(SensorType.Fan, 2, "Chassis Fan #2"),
                new(SensorType.Fan, 3, "Extra Flow Fan"),
                new(SensorType.Fan, 5, "Water Pump"),
                new(SensorType.Voltage, 0, "Vcore", 11, 100)
            ])
    ];

    /// <summary>
    /// The entry of a board, or null. A board of the tables has none.
    /// </summary>
    public static MainboardAddition Find(MainboardIdentity board) => board.Model != Model.Unknown
        ? null
        : All.FirstOrDefault(addition => addition.ProductName.Equals(board.ProductName.Trim(), StringComparison.OrdinalIgnoreCase));
}
