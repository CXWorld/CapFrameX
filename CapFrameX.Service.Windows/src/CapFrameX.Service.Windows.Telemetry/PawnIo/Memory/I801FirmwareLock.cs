// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using BlackSharp.Driver.Synchronization;
using BlackSharp.Hardware.Memory.Enums;

namespace CapFrameX.Service.Monitoring.PawnIo.Memory;

internal enum I801FirmwareLockResult
{
    /// <summary>The controller answers; nothing was done.</summary>
    NotLocked,

    /// <summary>The controller was locked and answers now.</summary>
    Released,

    /// <summary>The controller still lets every transfer time out.</summary>
    StillLocked
}

/// <summary>
/// Frees an Intel SMBus controller that the firmware left reserved. Some boards (ASUS with Arrow Lake)
/// start with the controller's semaphore (INUSE_STS) set and never clear it. Every transfer of the i801
/// module then times out, also to addresses without a device, and no DIMM is found.
/// </summary>
/// <remarks>
/// Until release 0.2.9 the module cleared the semaphore after such a timeout; since 0.2.10 it does so
/// only when it took the semaphore itself. One transfer of the older, signed module therefore frees the
/// controller until the next start of the PC. The semaphore protects transfers of the firmware, so it is
/// only cleared when it stays set over several attempts; a transfer takes a few milliseconds.
/// </remarks>
internal static class I801FirmwareLock
{
    internal const int ProbeCount = 3;

    internal static readonly TimeSpan ProbeInterval = TimeSpan.FromMilliseconds(100);

    /// <param name="module">The i801 module the DIMMs are read through.</param>
    /// <param name="loadUnlockModule">Loads the older module; null when it cannot be loaded.</param>
    /// <param name="wait">Waits between two attempts.</param>
    public static I801FirmwareLockResult Release(IPawnIoModuleDevice module, Func<IPawnIoModuleDevice> loadUnlockModule, Action<TimeSpan> wait)
    {
        for (int probe = 0; probe < ProbeCount; ++probe)
        {
            if (probe > 0)
                wait(ProbeInterval);

            if (!TransferTimesOut(module))
                return I801FirmwareLockResult.NotLocked;
        }

        IPawnIoModuleDevice unlockModule = loadUnlockModule();
        if (unlockModule == null)
            return I801FirmwareLockResult.StillLocked;

        try
        {
            // This transfer times out as well; clearing the semaphore is what the module does afterwards.
            TransferTimesOut(unlockModule);
        }
        finally
        {
            unlockModule.Close();
        }

        return TransferTimesOut(module) ? I801FirmwareLockResult.StillLocked : I801FirmwareLockResult.Released;
    }

    /// <summary>
    /// Reads one byte at the first SPD address. An address without a device is refused at once, so only a
    /// timeout says something about the controller.
    /// </summary>
    private static bool TransferTimesOut(IPawnIoModuleDevice device)
    {
        // Address, read, command, byte data; the module takes nine cells and returns five.
        long[] input = [0x50, 1, 0, 2, 0, 0, 0, 0, 0];
        var output = new long[5];

        using IDisposable guard = DriverHardwareAccessMutexes.AcquireSMBusAccess();

        int result = device.ExecuteHr("ioctl_smbus_xfer", input, (uint)input.Length, output, (uint)output.Length, out _);

        return result != 0 && PawnIoMemorySMBusTransport.NormalizeError(result).Kind == MemoryAccessErrorKind.Timeout;
    }
}
