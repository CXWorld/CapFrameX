// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;

namespace CapFrameX.Service.Monitoring.PawnIo;

/// <summary>
/// Temperature of the Intel chipset (PCH) from its own thermal sensor, through the PawnIO module
/// IntelPCHThermal. The module only reads: it knows the chipsets by their PCI IDs and returns the raw
/// register; decoding it is left to the caller.
/// </summary>
internal sealed class IntelPchThermal
{
    /// <summary>The thermal device of older chipsets: half degrees, starting at -50 °C.</summary>
    internal const int ThermalDeviceRoute = 1;

    /// <summary>The power management registers from the 500 series on: whole degrees and a valid bit.</summary>
    internal const int PowerManagementRoute = 2;

    private const uint ReadingMask = 0x1FF;
    private const uint ValidBit = 0x200;

    private readonly Action _close;
    private readonly Func<(uint Raw, int Route)?> _readSample;

    internal IntelPchThermal(Func<(uint Raw, int Route)?> readSample, Action close)
    {
        _readSample = readSample;
        _close = close;
    }

    /// <summary>
    /// Opens the sensor of the running PC; <c>null</c> when the module does not know the chipset or cannot be
    /// loaded (no administrator rights, no PawnIO driver).
    /// </summary>
    public static IntelPchThermal Open()
    {
        PawnIo pawnIO = PawnIo.LoadModuleFromResource(typeof(IntelPchThermal).Assembly, "CapFrameX.Service.Monitoring.Resources.PawnIO.IntelPCHThermal.bin");

        return pawnIO.IsLoaded ? new IntelPchThermal(() => ReadSample(pawnIO), pawnIO.Close) : null;
    }

    /// <summary>
    /// Whether the register exists: without a sensor behind it, it reads as all zeros or all ones. A reading that
    /// is only invalid for the moment counts.
    /// </summary>
    public bool IsPresent() => _readSample() is { Raw: not 0 and not uint.MaxValue };

    /// <summary>Reads the temperature in degrees Celsius.</summary>
    public bool TryRead(out float celsius)
    {
        celsius = 0;
        return _readSample() is { } sample && TryDecode(sample.Raw, sample.Route, out celsius);
    }

    /// <summary>Closes the PawnIO module.</summary>
    public void Close() => _close();

    /// <summary>Decodes the raw register as the module's documentation describes it.</summary>
    internal static bool TryDecode(uint raw, int route, out float celsius)
    {
        uint reading = raw & ReadingMask;
        celsius = 0;

        if (reading is 0 or ReadingMask)
            return false;

        switch (route)
        {
            case ThermalDeviceRoute:
                celsius = (reading * 0.5f) - 50;
                return true;

            case PowerManagementRoute when (raw & ValidBit) != 0:
                celsius = reading;
                return true;

            default:
                return false;
        }
    }

    private static (uint Raw, int Route)? ReadSample(PawnIo pawnIO)
    {
        var output = new long[2];

        return pawnIO.ExecuteHr("ioctl_read_raw", [], 0, output, (uint)output.Length, out uint count) == 0 && count == output.Length
            ? (unchecked((uint)output[0]), (int)output[1])
            : null;
    }
}
