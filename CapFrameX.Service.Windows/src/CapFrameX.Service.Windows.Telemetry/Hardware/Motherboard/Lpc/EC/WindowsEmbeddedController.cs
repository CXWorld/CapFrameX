// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System.Collections.Generic;
using CapFrameX.Service.Monitoring.Contracts;
using CapFrameX.Service.Monitoring.KernelDriver;
using CapFrameX.Service.Monitoring.PawnIo;

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc.EC;

internal sealed class WindowsEmbeddedController : EmbeddedController
{
    // Kept open: loading the driver module again for every read would cost more than the read.
    private readonly ILpcAcpiEc _lpcAcpiEc = new LpcAcpiEc();
    private readonly bool _useBankSwitching;

    public WindowsEmbeddedController(IEnumerable<EmbeddedControllerSource> sources, MainboardSensorNames names, int chipPosition, ISettings settings, ISensorConfig sensorConfig, bool useBankSwitching, MainboardAddition addition)
        : base(sources, names, chipPosition, settings, sensorConfig, addition: addition)
    {
        _useBankSwitching = useBankSwitching;
    }

    /// <inheritdoc />
    public override void Close()
    {
        base.Close();
        _lpcAcpiEc.Close();
    }

    protected override IEmbeddedControllerIO AcquireIOInterface()
    {
        return new WindowsEmbeddedControllerIO(_lpcAcpiEc, _useBankSwitching);
    }
}
