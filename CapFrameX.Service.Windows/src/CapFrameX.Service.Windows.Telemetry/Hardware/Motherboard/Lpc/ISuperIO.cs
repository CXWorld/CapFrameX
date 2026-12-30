// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc;

/// <summary>
/// The groups of readings of a chip. Each group costs register reads of its own, so only the groups with a
/// sensor in use are read.
/// </summary>
[Flags]
internal enum SuperIoReadings
{
    None = 0,
    Voltages = 1,
    Temperatures = 2,
    Fans = 4,
    All = Voltages | Temperatures | Fans
}

/// <summary>
/// What a chip itself knows about the source of a temperature.
/// </summary>
internal enum SuperIoSourceKind
{
    /// <summary>The chip does not tell.</summary>
    Unknown,

    /// <summary>The processor's own temperature (PECI, AMD TSI).</summary>
    Processor,

    /// <summary>The chip's input for a sensor in the processor socket.</summary>
    ProcessorSocket,

    /// <summary>The chip's input for the temperature of the board.</summary>
    Board,
    Chipset,
    Memory,

    /// <summary>An input the board maker uses as he likes: only the board model tells what it measures.</summary>
    Thermistor,

    /// <summary>Calibrated, virtual or relayed values without a place on the board.</summary>
    Internal
}

/// <param name="Name">The name of the source in the chip's documentation, e.g. "AUXTIN1".</param>
/// <param name="Kind">What the source measures.</param>
internal readonly record struct SuperIoSource(string Name, SuperIoSourceKind Kind)
{
    public static SuperIoSource Unknown => default;
}

/// <summary>
/// A hardware monitoring chip. CapFrameX only reads: there is no fan control, unlike in CapFrameX.Service.Monitoring.
/// </summary>
internal interface ISuperIO
{
    Chip Chip { get; }

    float?[] Voltages { get; }

    float?[] Temperatures { get; }

    float?[] Fans { get; }

    /// <summary>
    /// The fan outputs, which CapFrameX does not read. <see cref="MainboardSensorTables" /> asks for their number.
    /// </summary>
    float?[] Controls => [];

    /// <summary>
    /// False for an input the chip is not set up to measure, which then never has a value. A reading of 0 V is one.
    /// </summary>
    bool IsVoltageMeasured(int index) => true;

    /// <summary>
    /// What the chip knows about the source of a temperature.
    /// </summary>
    SuperIoSource GetTemperatureSource(int index);

    /// <summary>
    /// Reads the given groups; the others keep their values.
    /// </summary>
    /// <returns>False if nothing was read, mostly because another program holds the bus.</returns>
    bool Update(SuperIoReadings readings);

    string GetReport();

    void Close();
}
