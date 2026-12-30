// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard;

/// <summary>
/// How the meaning of an input is known.
/// </summary>
internal enum MainboardSensorOrigin
{
    /// <summary>The tables have this board model.</summary>
    Board,

    /// <summary>The chip or its firmware tells what the input measures, on every board.</summary>
    Chip,

    /// <summary>Most known boards of the same maker and platform use the input this way. The name ends with "(est.)".</summary>
    Estimate,

    /// <summary>Nothing tells; the sensor has the name or number of the input.</summary>
    Unnamed
}

/// <summary>
/// One sensor of the mainboard, before it exists.
/// </summary>
/// <param name="Type">Temperature, fan or voltage.</param>
/// <param name="Index">The input of the chip, and the number in the sensor's identifier.</param>
/// <param name="Name">The name, unique per type on the board and starting with "Mainboard ".</param>
/// <param name="SortKey">The place in the overlay list, see <see cref="MainboardSensorNames" />.</param>
/// <param name="Origin">How the meaning is known.</param>
/// <param name="Evidence">What the origin rests on, for the log.</param>
/// <param name="Ri">Input resistance of a voltage divider.</param>
/// <param name="Rf">Reference resistance of a voltage divider.</param>
/// <param name="Vf">Reference voltage of a voltage divider.</param>
internal sealed record MainboardSensorDefinition
(
    SensorType Type,
    int Index,
    string Name,
    string SortKey,
    MainboardSensorOrigin Origin,
    string Evidence,
    float Ri = 0,
    float Rf = 1,
    float Vf = 0)
{
    /// <summary>
    /// The voltage in front of the divider.
    /// </summary>
    public float ToVoltage(float reading) => reading + ((reading - Vf) * Ri / Rf);
}
