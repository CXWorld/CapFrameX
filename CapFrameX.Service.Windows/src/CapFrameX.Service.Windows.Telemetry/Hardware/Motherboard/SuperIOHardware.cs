// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using CapFrameX.Service.Monitoring.Contracts;
using CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc;

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard;

/// <summary>
/// The sensors of a Super I/O chip. It is read only while one of them is evaluated, only the groups of readings that
/// need it. Voltages are read on every poll, because they change with the load; temperatures and fans, which change
/// slowly and cost most of the register reads, at most once per <see cref="RefreshInterval" />.
/// </summary>
internal sealed class SuperIOHardware : Hardware
{
    /// <summary>
    /// Minimum time between two reads of the temperatures and fans.
    /// </summary>
    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

    // The management controller of a server board is asked sensor by sensor through WMI, always for all of them. This
    // interval applies to its voltages too.
    private static readonly TimeSpan IpmiRefreshInterval = TimeSpan.FromSeconds(5);

    private readonly Motherboard _motherboard;
    private readonly MainboardSensorDefinition[] _definitions;
    private readonly MainboardSensorDemand _demand;
    private readonly Sensor[] _sensors;
    private readonly ISuperIO _superIO;
    private readonly Dictionary<int, int> _thermistorVoltages;

    public SuperIOHardware
    (
        Motherboard motherboard,
        ISuperIO superIO,
        IEnumerable<MainboardSensorDefinition> definitions,
        Model model,
        ISettings settings,
        ISensorConfig sensorConfig,
        int index,
        Func<long> clockMilliseconds = null)
        : base(ChipName.GetName(superIO.Chip), new Identifier("lpc", superIO.Chip.ToString().ToLowerInvariant(), index.ToString()), settings)
    {
        _motherboard = motherboard;
        _superIO = superIO;
        _definitions = definitions.ToArray();

        // MSI X570-A PRO: two thermistors hang on voltage inputs.
        _thermistorVoltages = model == Model.X570_MS7C35 ? new Dictionary<int, int> { { 24, 6 }, { 25, 11 } } : [];

        _sensors = _definitions
            .Select(definition => new Sensor(definition.Name, definition.Index, definition.Type, this, settings) { PresentationSortKey = definition.SortKey })
            .ToArray();

        foreach (Sensor sensor in _sensors)
            ActivateSensor(sensor);

        bool isIpmi = superIO.Chip == Chip.IPMI;
        _demand = new MainboardSensorDemand(_sensors,
                                            sensorConfig,
                                            new RefreshThrottle(isIpmi ? IpmiRefreshInterval : RefreshInterval, clockMilliseconds: clockMilliseconds),
                                            sensor => isIpmi || sensor.SensorType != SensorType.Voltage,
                                            clockMilliseconds: clockMilliseconds);
    }

    /// <inheritdoc />
    public override HardwareType HardwareType => HardwareType.SuperIO;

    /// <inheritdoc />
    public override IHardware Parent => _motherboard;

    /// <inheritdoc />
    public override string GetReport() => _superIO.GetReport();

    /// <inheritdoc />
    public override void Update()
    {
        if (!_demand.TryBeginRead())
            return;

        SuperIoReadings readings = SuperIoReadings.None;
        for (int i = 0; i < _sensors.Length; i++)
        {
            if (_demand.IsDue(i))
                readings |= GetReadings(_definitions[i]);
        }

        bool succeeded = _superIO.Update(readings);
        _demand.EndRead(succeeded);
        if (!succeeded)
            return;

        for (int i = 0; i < _sensors.Length; i++)
        {
            if (_demand.IsDue(i))
                _sensors[i].Value = GetValue(_definitions[i]);
        }
    }

    private SuperIoReadings GetReadings(MainboardSensorDefinition definition) => definition.Type switch
    {
        SensorType.Voltage => SuperIoReadings.Voltages,
        SensorType.Fan => SuperIoReadings.Fans,
        _ => _thermistorVoltages.ContainsKey(definition.Index) ? SuperIoReadings.Temperatures | SuperIoReadings.Voltages : SuperIoReadings.Temperatures
    };

    private float? GetValue(MainboardSensorDefinition definition)
    {
        switch (definition.Type)
        {
            case SensorType.Voltage:
                return _superIO.Voltages[definition.Index] is float reading ? definition.ToVoltage(reading) : null;

            case SensorType.Fan:
                return _superIO.Fans[definition.Index];

            default:
                return _superIO.Temperatures[definition.Index]
                    ?? (_thermistorVoltages.TryGetValue(definition.Index, out int voltage) ? ToTemperature(_superIO.Voltages[voltage]) : null);
        }
    }

    // The voltage of a 10 kOhm thermistor with a beta of 3435 K behind a 10 kOhm resistor at 2.048 V.
    private static float? ToTemperature(float? voltage)
    {
        if (voltage is not > 0)
            return null;

        double resistance = 10000.0 * voltage.Value / (2.048 - 1.0);
        double kelvin = 298.15 * 3435.0 / ((298.15 * Math.Log(resistance / 10000.0)) + 3435.0);
        return (float)(kelvin - 273.15);
    }
}
