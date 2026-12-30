// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc;

internal class Ipmi : ISuperIO
{
    // ReSharper disable InconsistentNaming
    private const byte COMMAND_GET_SDR = 0x23;
    private const byte COMMAND_GET_SDR_REPOSITORY_INFO = 0x20;
    private const byte COMMAND_GET_SENSOR_READING = 0x2d;

    private const byte NETWORK_FUNCTION_SENSOR_EVENT = 0x04;
    private const byte NETWORK_FUNCTION_STORAGE = 0x0a;
    // ReSharper restore InconsistentNaming

    private readonly List<string> _fanNames = new();
    private readonly List<float?> _fans = new();

    private readonly Func<byte, byte, byte[], byte[]> _run;

    private readonly List<Interop.Ipmi.Sdr> _sdrs = new();
    private readonly List<string> _temperatureNames = new();
    private readonly List<float?> _temperatures = new();
    private readonly List<string> _voltageNames = new();
    private readonly List<float?> _voltages = new();

    public Ipmi() : this(ConnectToController())
    { }

    /// <param name="run">Sends a command, network function and data to the controller. Tests put a simulated one behind it.</param>
    internal Ipmi(Func<byte, byte, byte[], byte[]> run)
    {
        _run = run;
        Chip = Chip.IPMI;

        // Perform an early update to count the number of sensors and get their names
        Update((StringBuilder)null);

        Fans = new float?[_fans.Count];
        Temperatures = new float?[_temperatures.Count];
        Voltages = new float?[_voltages.Count];
    }

    public Chip Chip { get; }

    public float?[] Fans { get; }

    public float?[] Temperatures { get; }

    public float?[] Voltages { get; }

    public string GetReport()
    {
        StringBuilder sb = new();
        Update(sb);
        return sb.ToString();
    }

    /// <summary>
    /// Reads all sensors: the management controller is asked sensor by sensor, whatever the group.
    /// </summary>
    public bool Update(SuperIoReadings readings)
    {
        Update((StringBuilder)null);
        return _temperatures.Concat(_voltages).Concat(_fans).Any(value => value != null);
    }

    /// <inheritdoc />
    public SuperIoSource GetTemperatureSource(int index) => SuperIoSource.Unknown;

    /// <inheritdoc />
    public void Close()
    { }

    private unsafe void Update(StringBuilder stringBuilder)
    {
        _fans.Clear();
        _temperatures.Clear();
        _voltages.Clear();

        if (_sdrs.Count == 0 || stringBuilder != null)
        {
            byte[] sdrInfo = _run(COMMAND_GET_SDR_REPOSITORY_INFO, NETWORK_FUNCTION_STORAGE, new byte[] { });
            if (sdrInfo?[0] == 0)
            {
                int recordCount = (sdrInfo[3] * 256) + sdrInfo[2];

                byte recordLower = 0;
                byte recordUpper = 0;
                for (int i = 0; i < recordCount; ++i)
                {
                    byte[] sdrRaw = _run(COMMAND_GET_SDR, NETWORK_FUNCTION_STORAGE, new byte[] { 0, 0, recordLower, recordUpper, 0, 0xff });
                    if (sdrRaw?.Length >= 3 && sdrRaw[0] == 0)
                    {
                        recordLower = sdrRaw[1];
                        recordUpper = sdrRaw[2];

                        fixed (byte* pSdr = sdrRaw)
                        {
                            Interop.Ipmi.Sdr sdr = Marshal.PtrToStructure<Interop.Ipmi.Sdr>((IntPtr)pSdr + 3);
                            _sdrs.Add(sdr);
                            stringBuilder?.AppendLine("IPMI sensor " + i + " num: " + sdr.sens_num + " info: " + BitConverter.ToString(sdrRaw).Replace("-", ""));
                        }
                    }
                    else
                    {
                        break;
                    }
                }
            }
        }

        // The first round gives the names. A sensor that does not answer then is none; one that fails later keeps its
        // place, or the values behind it would move to other names.
        bool isFirstRound = Temperatures == null;
        var readings = _sdrs.Select(sdr => (Sdr: sdr, Value: Read(sdr))).Where(reading => !isFirstRound || reading.Value != null).ToList();
        if (isFirstRound)
        {
            _sdrs.Clear();
            _sdrs.AddRange(readings.Select(reading => reading.Sdr));
        }

        foreach ((Interop.Ipmi.Sdr sdr, float? value) in readings)
        {
            switch (sdr.sens_type)
            {
                case 1:
                    _temperatures.Add(value);
                    if (isFirstRound)
                        _temperatureNames.Add(sdr.id_string.Replace(" Temp", ""));

                    break;

                case 2:
                    _voltages.Add(value);
                    if (isFirstRound)
                        _voltageNames.Add(sdr.id_string);

                    break;

                case 4:
                    _fans.Add(value);
                    if (isFirstRound)
                        _fanNames.Add(sdr.id_string);

                    break;
            }

            stringBuilder?.AppendLine("IPMI sensor num: " + sdr.sens_num + " reading: " + value);
        }

        if (Temperatures != null)
        {
            for (int i = 0; i < Math.Min(_temperatures.Count, Temperatures.Length); ++i)
                Temperatures[i] = _temperatures[i];
        }

        if (Voltages != null)
        {
            for (int i = 0; i < Math.Min(_voltages.Count, Voltages.Length); ++i)
                Voltages[i] = _voltages[i];
        }

        if (Fans != null)
        {
            for (int i = 0; i < Math.Min(_fans.Count, Fans.Length); ++i)
                Fans[i] = _fans[i];
        }
    }

    public IEnumerable<Temperature> GetTemperatures()
    {
        for (int i = 0; i < _temperatureNames.Count; i++)
            yield return new Temperature(_temperatureNames[i], i);
    }

    public IEnumerable<Fan> GetFans()
    {
        for (int i = 0; i < _fanNames.Count; i++)
            yield return new Fan(_fanNames[i], i);
    }

    public IEnumerable<Voltage> GetVoltages()
    {
        for (int i = 0; i < _voltageNames.Count; i++)
            yield return new Voltage(_voltageNames[i], i);
    }

    public static bool IsBmcPresent()
    {
        try
        {
            using ManagementObjectSearcher searcher = new("root\\WMI", "SELECT * FROM Microsoft_IPMI WHERE Active='True'");
            return searcher.Get().Count > 0;
        }
        catch
        {
            return false;
        }
    }

    private static Func<byte, byte, byte[], byte[]> ConnectToController()
    {
        using ManagementClass ipmiClass = new("root\\WMI", "Microsoft_IPMI", null);
        ManagementObject controller = ipmiClass.GetInstances().OfType<ManagementObject>().LastOrDefault();

        return (command, networkFunction, requestData) =>
        {
            using ManagementBaseObject inParams = controller.GetMethodParameters("RequestResponse");

            inParams["NetworkFunction"] = networkFunction;
            inParams["Lun"] = 0;
            inParams["ResponderAddress"] = 0x20;
            inParams["Command"] = command;
            inParams["RequestDataSize"] = requestData.Length;
            inParams["RequestData"] = requestData;

            using ManagementBaseObject outParams = controller.InvokeMethod("RequestResponse", inParams, null);
            return (byte[])outParams["ResponseData"];
        };
    }

    private float? Read(Interop.Ipmi.Sdr sdr)
    {
        if (sdr.rectype != 1)
            return null;

        try
        {
            byte[] reading = _run(COMMAND_GET_SENSOR_READING, NETWORK_FUNCTION_SENSOR_EVENT, new[] { sdr.sens_num });
            return reading?.Length > 1 && reading[0] == 0 ? RawToFloat(reading[1], sdr) : null;
        }
        catch (Exception exception) when (exception is ManagementException or COMException)
        {
            return null;
        }
    }

    // Ported from ipmiutil
    // Bare minimum to read Supermicro X13 IPMI sensors, may need expanding for other boards
    /// <returns>Null for a sensor with a formula of its own, which must not stop the others.</returns>
    private static float? RawToFloat(byte sensorReading, Interop.Ipmi.Sdr sdr)
    {
        double reading = sensorReading;

        int m = sdr.m + ((sdr.m_t & 0xc0) << 2);
        if (Convert.ToBoolean(m & 0x0200))
            m -= 0x0400;

        int b = sdr.b + ((sdr.b_a & 0xc0) << 2);
        if (Convert.ToBoolean(b & 0x0200))
            b -= 0x0400;

        int rx = (sdr.rx_bx & 0xf0) >> 4;
        if (Convert.ToBoolean(rx & 0x08))
            rx -= 0x10;

        int bExp = sdr.rx_bx & 0x0f;
        if (Convert.ToBoolean(bExp & 0x08))
            bExp -= 0x10;

        if ((sdr.sens_units & 0xc0) != 0)
            reading = Convert.ToBoolean(sensorReading & 0x80) ? sensorReading - 0x100 : sensorReading;

        reading *= m;
        reading += b * Math.Pow(10, bExp);
        reading *= Math.Pow(10, rx);

        return sdr.linear == 0 ? (float)reading : null;
    }
}
