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
/// <para>
/// The sensors are marked as estimates: the entry follows from another board and from the values another program shows,
/// nobody has compared them in CapFrameX yet.
/// </para>
/// </summary>
/// <param name="ProductName">The board as it reports itself.</param>
/// <param name="ControllerOf">A board whose embedded controller has the same registers.</param>
/// <param name="ControllerSensors">Those of its sensors that this board has, too, by their names in the tables.</param>
/// <param name="Names">Meanings of inputs of the Super I/O chip that the other boards of the platform do not agree on.</param>
internal sealed record MainboardAddition(string ProductName, Model ControllerOf, string[] ControllerSensors, IReadOnlyDictionary<(SensorType Type, int Index), string> Names);

internal static class MainboardAdditions
{
    public static IReadOnlyList<MainboardAddition> All { get; } =
    [
        // Issue 541: HWiNFO shows a VRM temperature and T_Sensor of the controller, but no water sensors, and the pump at
        // W_PUMP+. The controllers of the Z790 boards in the tables have both at the same registers.
        new("ROG MAXIMUS Z790 APEX ENCORE",
            Model.ROG_MAXIMUS_Z790_HERO,
            ["VRM", "T Sensor"],
            new Dictionary<(SensorType, int), string> { [(SensorType.Fan, 5)] = "Water Pump" })
    ];

    /// <summary>
    /// The entry of a board, or null. A board of the tables has none.
    /// </summary>
    public static MainboardAddition Find(MainboardIdentity board) => board.Model != Model.Unknown
        ? null
        : All.FirstOrDefault(addition => addition.ProductName.Equals(board.ProductName.Trim(), StringComparison.OrdinalIgnoreCase));
}
