// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System.Collections.Generic;
using System.Linq;
using LibreHardwareMonitor.Hardware.Motherboard.Lpc;

namespace LibreHardwareMonitor.Hardware.Motherboard;

/// <summary>
/// A voltage the tables of LibreHardwareMonitor have wrong. It stands apart because scripts/Update-MainboardTables.ps1
/// replaces the tables; once they are right, the entry here goes (MainboardCorrectionsTest says so).
/// </summary>
/// <param name="Model">The board.</param>
/// <param name="Chip">Its Super I/O chip: the input number means another pin on another one.</param>
/// <param name="Index">The number of the input. The tables have to list it, a correction adds none.</param>
/// <param name="Name">Its name, spelled as in the tables.</param>
/// <param name="Ri">Input resistance of the voltage divider.</param>
/// <param name="Rf">Reference resistance of the voltage divider.</param>
internal sealed record MainboardCorrection(Model Model, Chip Chip, int Index, string Name, float Ri, float Rf = 1);

internal static class MainboardCorrections
{
    // ASUS has a divider of 1.11 in front of the core voltage on these boards. Their BIOS says so, and LibreHardwareMonitor took
    // it over on 2026-12-31 (pull request 2746). The tables of this revision double the input on the three ROG STRIX, or have no
    // divider, both with the comment "This is wrong".
    //  - X670E-E, with a Ryzen 7 9800X3D on 2027-01-02: 0.36 V at the input is the 0.40 V the processor asks for at idle. Under
    //    load the board is above that by 0.02 V at 14 A and 0.08 V at 93 A, as a resistance between the two makes it.
    //  - X670E-F (issue 1720 there): AIDA64 shows 1.110 V, which is no step of the chip (8 mV) but 125 of them times 1.11.
    //  - X670E-A and ProArt: the BIOS alone.
    // Input 9 is halved inside the chip, as in Linux' nct6775, and is the 3.3 V of the input beside it, not the termination of
    // the processor.
    public static IReadOnlyList<MainboardCorrection> All { get; } =
    [
        new(Model.ROG_STRIX_X670E_A_GAMING_WIFI, Chip.NCT6799D, 0, "Vcore", 0.11f),
        new(Model.ROG_STRIX_X670E_A_GAMING_WIFI, Chip.NCT6799D, 9, "Voltage Termination", 1),
        new(Model.ROG_STRIX_X670E_E_GAMING_WIFI, Chip.NCT6799D, 0, "Vcore", 0.11f),
        new(Model.ROG_STRIX_X670E_E_GAMING_WIFI, Chip.NCT6799D, 9, "Voltage Termination", 1),
        new(Model.ROG_STRIX_X670E_F_GAMING_WIFI, Chip.NCT6799D, 0, "Vcore", 0.11f),
        new(Model.ROG_STRIX_X670E_F_GAMING_WIFI, Chip.NCT6799D, 9, "Voltage Termination", 1),
        new(Model.PROART_X670E_CREATOR_WIFI, Chip.NCT6799D, 0, "Vcore", 0.11f)
    ];

    /// <summary>
    /// The correction of an input, or null.
    /// </summary>
    public static MainboardCorrection Find(Model model, Chip chip, int voltageIndex)
        => All.FirstOrDefault(correction => correction.Model == model && correction.Chip == chip && correction.Index == voltageIndex);
}
