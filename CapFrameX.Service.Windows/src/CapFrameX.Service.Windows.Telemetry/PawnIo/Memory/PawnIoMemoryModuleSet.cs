// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using BlackSharp.Driver.Synchronization;
using Serilog;

namespace CapFrameX.Service.Monitoring.PawnIo.Memory;

/// <summary>
/// Owns the PawnIO SMBus modules the DIMM detection reads through. Loading and unloading stays here;
/// BlackSharp.Hardware.Memory only receives the transport built on them. Adapted from
/// CapFrameX.Service.Monitoring's KernelDriver/PawnIo/Memory.
/// </summary>
internal sealed class PawnIoMemoryModuleSet : IDisposable
{
    private readonly List<PawnIoMemoryModule> _modules = new();

    public PawnIoMemoryModuleSet()
    {
        Assembly assembly = typeof(PawnIoMemoryModuleSet).Assembly;

        TryLoad(assembly, PawnIoMemoryModuleKind.IntelI801, "SmbusI801.bin");
        TryLoad(assembly, PawnIoMemoryModuleKind.AmdPiix4, "SmbusPIIX4.bin", 0);
        TryLoad(assembly, PawnIoMemoryModuleKind.AmdPiix4, "SmbusPIIX4.bin", 1);
        TryLoad(assembly, PawnIoMemoryModuleKind.NuvotonNct679x, "SmbusNCT6793.bin");
        TryLoad(assembly, PawnIoMemoryModuleKind.IntelSkylakeImc, "SmbusIntelSkylakeIMC.bin");
    }

    public IReadOnlyList<PawnIoMemoryModule> Modules => _modules;

    public void Dispose()
    {
        foreach (PawnIoMemoryModule module in _modules)
            module.Dispose();

        _modules.Clear();
    }

    private void TryLoad(Assembly assembly, PawnIoMemoryModuleKind kind, string fileName, int? piix4Port = null)
    {
        PawnIo device = null;

        try
        {
            device = LoadModule(assembly, fileName);

            if (device == null)
                return;

            if (kind == PawnIoMemoryModuleKind.IntelI801)
                ReleaseFirmwareLock(assembly, device);

            if (piix4Port is int port && !TrySelectPiix4Port(device, port))
            {
                if (port != 0)
                    return;

                // The module already opens on its primary I/O base.
                piix4Port = null;
            }

            _modules.Add(new PawnIoMemoryModule(kind, device, piix4Port));
            device = null;
        }
        catch
        {
            // A module that does not match the chipset is a missing capability, not a failure of the
            // other modules.
        }
        finally
        {
            device?.Close();
        }
    }

    private static PawnIo LoadModule(Assembly assembly, string fileName)
    {
        PawnIo device = PawnIo.LoadModuleFromResource(assembly, $"CapFrameX.Service.Monitoring.Resources.PawnIO.{fileName}");
        return device.IsLoaded ? device : null;
    }

    private static void ReleaseFirmwareLock(Assembly assembly, PawnIo device)
    {
        try
        {
            switch (I801FirmwareLock.Release(device, () => LoadModule(assembly, "SmbusI801Unlock.bin"), Thread.Sleep))
            {
                case I801FirmwareLockResult.Released:
                    Log.Information("Memory: the firmware had left the Intel SMBus controller locked; it is free now");
                    break;
                case I801FirmwareLockResult.StillLocked:
                    Log.Warning("Memory: every transfer of the Intel SMBus controller times out, and unlocking it did not help");
                    break;
            }
        }
        catch (Exception ex)
        {
            // The discovery runs with the module as it is.
            Log.Warning(ex, "Memory: the lock of the Intel SMBus controller could not be checked");
        }
    }

    private static bool TrySelectPiix4Port(PawnIo device, int port)
    {
        try
        {
            // Every module instance keeps its selected I/O base. Serialize the selection with other SMBus traffic.
            using IDisposable guard = DriverHardwareAccessMutexes.AcquireSMBusAccess();

            return device.ExecuteHr("ioctl_piix4_port_sel", [port], 1, new long[1], 1, out uint returnSize) == 0 &&
                   returnSize == 1;
        }
        catch
        {
            return false;
        }
    }
}
