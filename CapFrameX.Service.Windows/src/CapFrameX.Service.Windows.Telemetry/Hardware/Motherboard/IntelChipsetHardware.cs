// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using CapFrameX.Service.Monitoring.Contracts;
using CapFrameX.Service.Monitoring.PawnIo;

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard;

/// <summary>
/// The temperature an Intel chipset measures itself, beside what a monitoring chip of the board may know about it.
/// It is only read while it is evaluated, at most once per <see cref="SuperIOHardware.RefreshInterval" />.
/// </summary>
internal sealed class IntelChipsetHardware : Hardware
{
    private readonly MainboardSensorDemand _demand;
    private readonly Motherboard _motherboard;
    private readonly Sensor _temperature;
    private readonly IntelPchThermal _thermal;

    public IntelChipsetHardware(Motherboard motherboard, IntelPchThermal thermal, MainboardSensorNames names, int chipPosition, ISettings settings, ISensorConfig sensorConfig, Func<long> clockMilliseconds = null)
        : base("Intel Chipset", new Identifier("lpc", "intel-pch"), settings)
    {
        const string name = "Chipset";

        _motherboard = motherboard;
        _thermal = thermal;
        _temperature = new Sensor(names.Claim(SensorType.Temperature, name, false), 0, SensorType.Temperature, this, settings)
        {
            PresentationSortKey = MainboardSensorNames.SortKey(SensorType.Temperature, name, chipPosition, 0)
        };
        ActivateSensor(_temperature);

        _demand = new MainboardSensorDemand([_temperature],
                                            sensorConfig,
                                            new RefreshThrottle(SuperIOHardware.RefreshInterval, clockMilliseconds: clockMilliseconds),
                                            clockMilliseconds: clockMilliseconds);
    }

    /// <inheritdoc />
    public override HardwareType HardwareType => HardwareType.Motherboard;

    /// <inheritdoc />
    public override IHardware Parent => _motherboard;

    /// <inheritdoc />
    public override void Update()
    {
        if (!_demand.TryBeginRead())
            return;

        bool succeeded = _thermal.TryRead(out float celsius);
        _demand.EndRead(succeeded);

        if (succeeded)
            _temperature.Value = celsius;
    }

    /// <inheritdoc />
    public override void Close()
    {
        _thermal.Close();
        base.Close();
    }
}
