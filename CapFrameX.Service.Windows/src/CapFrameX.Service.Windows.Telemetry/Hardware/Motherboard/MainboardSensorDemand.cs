// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using CapFrameX.Service.Monitoring.Contracts;

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard;

/// <summary>
/// Decides which sensors of a mainboard device have to be read: only those that are evaluated
/// (<see cref="ISensorConfig.GetSensorEvaluate" />, for an embedded controller <see cref="ISensorConfig.IsSensorChosen" />), and the slow ones among them at most once per interval.
/// </summary>
internal sealed class MainboardSensorDemand
{
    /// <summary>
    /// How long the values of an evaluated sensor may stay without a successful read. Another monitoring program holds the
    /// bus for moments, which must not leave gaps; longer, and an old value would look current.
    /// </summary>
    internal static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(5);

    private readonly Func<long> _clockMilliseconds;
    private readonly bool[] _due;
    private readonly string[] _identifiers;
    private readonly Func<string, bool> _isEvaluated;
    private readonly bool[] _isThrottled;
    private readonly IReadOnlyList<Sensor> _sensors;
    private readonly RefreshThrottle _throttle;
    private readonly bool[] _wasEvaluated;
    private long _lastRead;

    /// <param name="sensors">The sensors of the device.</param>
    /// <param name="sensorConfig">Knows which sensors are evaluated; without it all are.</param>
    /// <param name="throttle">Limits how often the throttled sensors are read.</param>
    /// <param name="isThrottled">Whether the throttle applies to a sensor; the others are read on every poll. By default it applies to all.</param>
    /// <param name="onlyChosen">Reads a sensor only while somebody chose it, not after the start or for those who want all sensors.</param>
    /// <param name="clockMilliseconds">Monotonic clock in milliseconds; the system's by default.</param>
    public MainboardSensorDemand(IReadOnlyList<Sensor> sensors, ISensorConfig sensorConfig, RefreshThrottle throttle, Func<Sensor, bool> isThrottled = null, bool onlyChosen = false, Func<long> clockMilliseconds = null)
    {
        _clockMilliseconds = clockMilliseconds ?? (() => Environment.TickCount64);
        _isEvaluated = sensorConfig == null ? _ => true : onlyChosen ? sensorConfig.IsSensorChosen : sensorConfig.GetSensorEvaluate;
        _lastRead = _clockMilliseconds();
        _wasEvaluated = new bool[sensors.Count];
        _sensors = sensors;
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
        bool isAnyNew = false;
        for (int i = 0; i < _due.Length; i++)
        {
            _due[i] = _isEvaluated(_identifiers[i]);
            isAnyThrottled |= _due[i] && _isThrottled[i];
            isAnyNew |= _due[i] && !_wasEvaluated[i];
            _wasEvaluated[i] = _due[i];

            if (!_due[i] && _sensors[i].Value != null)
                _sensors[i].Value = null;
        }

        // A sensor somebody just chose has no value yet, so it does not wait for the interval.
        bool mustWait = !isAnyThrottled || !(_throttle.TryBegin() || isAnyNew);
        bool isAnyDue = false;
        for (int i = 0; i < _due.Length; i++)
        {
            _due[i] &= !_isThrottled[i] || !mustWait;
            isAnyDue |= _due[i];
        }

        return isAnyDue;
    }

    /// <summary>
    /// Takes the outcome of the read that <see cref="TryBeginRead" /> asked for. Sensors that could not be read for longer
    /// than <see cref="StaleAfter" /> lose their values.
    /// </summary>
    public void EndRead(bool succeeded)
    {
        long now = _clockMilliseconds();
        if (succeeded)
        {
            _lastRead = now;
        }
        else if (now - _lastRead > (long)StaleAfter.TotalMilliseconds)
        {
            foreach (Sensor sensor in _sensors)
                sensor.Value = null;
        }
    }
}
