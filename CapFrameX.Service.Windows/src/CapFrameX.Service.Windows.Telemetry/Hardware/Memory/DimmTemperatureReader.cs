// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Threading;
using BlackSharp.Hardware.Memory.Access;
using BlackSharp.Hardware.Memory.Enums;
using BlackSharp.Hardware.Memory.Models;
using BlackSharpMemoryType = BlackSharp.Hardware.Memory.Enums.MemoryType;

namespace CapFrameX.Service.Monitoring.Hardware.Memory;

/// <summary>
/// Reads the temperature of one DIMM with a single SMBus word read: the SPD5118 hub's MR49/MR50 on DDR5,
/// the thermal sensor's temperature register on DDR3 and DDR4. BlackSharp.Hardware.Memory's own refresh
/// first writes the hub's page register MR11 on DDR5, a second transaction of about 0.5 ms, although the
/// page only applies to the NVM and the hub registers do not depend on it; its SPD reads leave page 0
/// selected anyway. The conversion is the library's (1/16 °C per bit, bit 12 the sign).
/// </summary>
internal sealed class DimmTemperatureReader
{
    /// <summary>SPD5118 hub registers MR49/MR50: the current temperature, read as one word.</summary>
    internal const byte Ddr5TemperatureRegister = 0x31;

    /// <summary>JC-42.4 thermal sensor of DDR3 and DDR4 modules: the temperature register, big-endian.</summary>
    internal const byte TsodTemperatureRegister = 0x05;

    /// <summary>Retries while the bus is busy or the SMBus mutex is held, as the library's temperature reads.</summary>
    internal const int BusBusyRetries = 12;

    private readonly IMemorySMBusTransport _transport;
    private readonly uint _controllerIndex;
    private readonly ushort _address;
    private readonly byte _register;
    private readonly MemorySMBusTransferFlags _flags;
    private readonly ushort _valueMask;
    private readonly Action<int> _sleep;

    private DimmTemperatureReader(IMemorySMBusTransport transport, uint controllerIndex, ushort address, byte register, MemorySMBusTransferFlags flags, ushort valueMask, Action<int> sleep)
    {
        _transport = transport;
        _controllerIndex = controllerIndex;
        _address = address;
        _register = register;
        _flags = flags;
        _valueMask = valueMask;
        _sleep = sleep ?? Thread.Sleep;
    }

    /// <summary>
    /// The number of SMBus transfers so far, for tests and diagnostics.
    /// </summary>
    internal int Transfers { get; private set; }

    /// <summary>
    /// Returns a reader for a module whose thermal sensor discovery found and enabled, null otherwise.
    /// </summary>
    public static DimmTemperatureReader Create(IMemorySMBusTransport transport, MemoryModuleSnapshot snapshot, Action<int> sleep = null)
    {
        MemoryModuleLocation location = snapshot?.Location;

        if (transport == null || location == null || location.HasThermalSensor != true || location.ThermalSensorEnabled == false)
            return null;

        return snapshot.MemoryType switch
        {
            BlackSharpMemoryType.DDR5 when location.SPDHubAddress is ushort hub =>
                new DimmTemperatureReader(transport, location.SMBusControllerIndex, hub, Ddr5TemperatureRegister, MemorySMBusTransferFlags.None, 0xFFFF, sleep),
            // The sensor's low bits (DDR3: bit 0) and top three bits are status flags, not temperature.
            BlackSharpMemoryType.DDR4 when location.ThermalSensorAddress is ushort sensor =>
                new DimmTemperatureReader(transport, location.SMBusControllerIndex, sensor, TsodTemperatureRegister, MemorySMBusTransferFlags.WordSwap, 0x1FFF, sleep),
            BlackSharpMemoryType.DDR3 when location.ThermalSensorAddress is ushort sensor =>
                new DimmTemperatureReader(transport, location.SMBusControllerIndex, sensor, TsodTemperatureRegister, MemorySMBusTransferFlags.WordSwap, 0x1FFE, sleep),
            _ => null
        };
    }

    /// <summary>
    /// Reads the temperature in °C, or null when the read failed.
    /// </summary>
    public float? Read()
    {
        for (int attempt = 0; ; attempt++)
        {
            bool succeeded;
            byte[] data;
            MemoryAccessError error;

            try
            {
                // The mutex per attempt, so a retry does not keep other SMBus users waiting.
                using (_transport.AcquireExclusiveAccess())
                    succeeded = _transport.TryRead(_controllerIndex, _address, _register, sizeof(ushort), _flags, out data, out error);
            }
            catch (TimeoutException)
            {
                // Another program held the SMBus mutex past its timeout.
                succeeded = false;
                data = null;
                error = new MemoryAccessError(MemoryAccessErrorKind.Timeout);
            }

            Transfers++;

            if (succeeded && data is { Length: sizeof(ushort) })
                return ConvertTemperature((ushort)((data[0] | (data[1] << 8)) & _valueMask));

            if (attempt >= BusBusyRetries || !IsBusBusy(error))
                return null;

            _sleep(1);
        }
    }

    // The conversion of the library's internal SPDTemperatureConverter: 1/16 °C per bit, bit 12 is the sign.
    internal static float ConvertTemperature(ushort raw)
    {
        return (raw & 0x1000) != 0
            ? (raw & ~0x1000) * 0.0625f - 256f
            : raw * 0.0625f;
    }

    private static bool IsBusBusy(MemoryAccessError error)
    {
        return error.Kind is MemoryAccessErrorKind.Busy or MemoryAccessErrorKind.Timeout;
    }
}
