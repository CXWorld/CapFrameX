// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;

namespace CapFrameX.Service.Monitoring.PawnIo.Memory;

internal enum PawnIoMemoryModuleKind
{
    IntelI801,
    AmdPiix4,
    NuvotonNct679x,
    IntelSkylakeImc
}

/// <summary>
/// One loaded PawnIO SMBus module. Adapted from CapFrameX.Service.Monitoring's KernelDriver/PawnIo/Memory.
/// </summary>
internal sealed class PawnIoMemoryModule : IDisposable
{
    public PawnIoMemoryModule(PawnIoMemoryModuleKind kind, IPawnIoModuleDevice device, int? piix4Port = null)
    {
        Kind = kind;
        Device = device ?? throw new ArgumentNullException(nameof(device));
        Piix4Port = piix4Port;
    }

    public PawnIoMemoryModuleKind Kind { get; }

    /// <summary>
    /// The PIIX4 port this module instance selected, null for every other module and for a PIIX4 module
    /// that keeps its primary port.
    /// </summary>
    public int? Piix4Port { get; }

    public IPawnIoModuleDevice Device { get; private set; }

    public void Dispose()
    {
        Device?.Close();
        Device = null;
    }
}
