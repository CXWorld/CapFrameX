// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

namespace CapFrameX.Service.Monitoring.PawnIo.Memory;

/// <summary>
/// The calls the DIMM transport makes into a loaded PawnIO SMBus module. <see cref="PawnIo"/> implements it;
/// tests put a simulated SMBus behind it.
/// </summary>
internal interface IPawnIoModuleDevice
{
    /// <summary>
    /// Runs a module function; 0 on success, otherwise the HRESULT of the failed call
    /// (HRESULT_FROM_WIN32 of the driver's NTSTATUS).
    /// </summary>
    int ExecuteHr(string name, long[] inBuffer, uint inSize, long[] outBuffer, uint outSize, out uint returnSize);

    void Close();
}
