// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using CapFrameX.Monitoring.Contracts;

namespace LibreHardwareMonitor.Hardware.Motherboard;

/// <summary>
/// Decides which sensors of a mainboard device have to be read: only those that are evaluated
/// (<see cref="ISensorConfig.GetSensorEvaluate" />), and the slow ones among them at most once per interval.
/// </summary>
internal sealed class MainboardSensorDemand
{
    private readonly bool[] _due;
    private readonly string[] _identifiers;
    private readonly bool[] _isThrottled;
    private readonly ISensorConfig _sensorConfig;
    private readonly IReadOnlyList<Sensor> _sensors;
    private readonly RefreshThrottle _throttle;

    /// <param name="sensors">The sensors of the device.</param>
    /// <param name="sensorConfig">Knows which sensors are evaluated; without it all are.</param>
    /// <param name="throttle">Limits how often the throttled sensors are read.</param>
    /// <param name="isThrottled">Whether the throttle applies to a sensor; the others are read on every poll. By default it applies to all.</param>
    public MainboardSensorDemand(IReadOnlyList<Sensor> sensors, ISensorConfig sensorConfig, RefreshThrottle throttle, Func<Sensor, bool> isThrottled = null)
    {
        _sensors = sensors;
        _sensorConfig = sensorConfig;
        _throttle = throttle;
        _due = new bool[sensors.Count];
        _isThrottled = sensors.Select(sensor => isThrottled?.Invoke(sensor) ?? true).ToArray();

        // Sensor.Identifier builds a new string every time, and this is asked on every poll.
        _identifiers = sensors.Select(sensor => sensor.Identifier.ToString()).ToArray();
    }

    /// <summary>
    /// Whether the sensor has to be read now, as of the last <see cref="TryBeginRead" />.
    /// </summary>
    public bool IsDue(int sensor) => _due[sensor];

    /// <summary>
    /// Looks up which sensors have to be read now. A sensor that is not evaluated loses its value, so nobody takes an
    /// old one for current; an evaluated one that has to wait keeps it.
    /// </summary>
    /// <returns>True if there is one.</returns>
    public bool TryBeginRead()
    {
        bool isAnyThrottled = false;
        for (int i = 0; i < _due.Length; i++)
        {
            _due[i] = _sensorConfig == null || _sensorConfig.GetSensorEvaluate(_identifiers[i]);
            isAnyThrottled |= _due[i] && _isThrottled[i];

            if (!_due[i] && _sensors[i].Value != null)
                _sensors[i].Value = null;
        }

        bool mustWait = !isAnyThrottled || !_throttle.TryBegin();
        bool isAnyDue = false;
        for (int i = 0; i < _due.Length; i++)
        {
            _due[i] &= !_isThrottled[i] || !mustWait;
            isAnyDue |= _due[i];
        }

        return isAnyDue;
    }
}
