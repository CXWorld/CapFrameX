// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CapFrameX.Service.Monitoring.Contracts;
using CapFrameX.Service.Monitoring.Hardware.Battery;
using CapFrameX.Service.Monitoring.Hardware.Controller.AeroCool;
using CapFrameX.Service.Monitoring.Hardware.Controller.AquaComputer;
using CapFrameX.Service.Monitoring.Hardware.Controller.Heatmaster;
using CapFrameX.Service.Monitoring.Hardware.Controller.Nzxt;
using CapFrameX.Service.Monitoring.Hardware.Controller.Razer;
using CapFrameX.Service.Monitoring.Hardware.Controller.TBalancer;
using CapFrameX.Service.Monitoring.Hardware.Cpu;
using CapFrameX.Service.Monitoring.Hardware.Gpu;
using CapFrameX.Service.Monitoring.Hardware.Memory;
using CapFrameX.Service.Monitoring.Hardware.Motherboard;
using CapFrameX.Service.Monitoring.Hardware.Network;
using CapFrameX.Service.Monitoring.Hardware.Psu.Corsair;
using CapFrameX.Service.Monitoring.Hardware.Psu.Msi;
using CapFrameX.Service.Monitoring.Hardware.Simulation;
using CapFrameX.Service.Monitoring.Hardware.Storage;
using Serilog;

namespace CapFrameX.Service.Monitoring.Hardware;

/// <summary>
/// Stores all hardware groups and decides which devices should be enabled and updated.
/// </summary>
public class Computer : IComputer
{
    private readonly List<IGroup> _groups = new();
    private readonly object _lock = new();
    private readonly ISettings _settings;
    private readonly SimulationConfiguration _simulationConfiguration;
    private readonly ISensorConfig _sensorConfig;

    private bool _batteryEnabled;
    private bool _controllerEnabled;
    private bool _cpuEnabled;
    private bool _gpuEnabled;
    private bool _memoryEnabled;
    private bool _motherboardEnabled;
    private bool _networkEnabled;
    private bool _open;
    private bool _psuEnabled;
    private SMBios _smbios;
    private bool _storageEnabled;
    private bool IsSimulationEnabled => _simulationConfiguration?.Mode == SimulationMode.Enabled;

    /// <summary>
    /// Creates a new <see cref="IComputer" /> instance with basic initial <see cref="Settings" />.
    /// </summary>
    public Computer()
        : this(new Settings(), null, null)
    { }

    /// <summary>
    /// Creates a new <see cref="IComputer" /> instance with additional <see cref="ISettings" />.
    /// </summary>
    /// <param name="settings">Computer settings that will be transferred to each <see cref="IHardware" />.</param>
    public Computer(ISettings settings)
        : this(settings, null, null)
    { }

    /// <summary>
    /// Creates a new <see cref="IComputer" /> instance with simulation configuration.
    /// </summary>
    /// <param name="simulationConfiguration">Simulation settings for CPU/GPU hardware.</param>
    public Computer(SimulationConfiguration simulationConfiguration)
        : this(new Settings(), simulationConfiguration, null)
    { }

    /// <summary>
    /// Creates a new <see cref="IComputer" /> instance with simulation configuration and sensor config.
    /// </summary>
    /// <param name="simulationConfiguration">Simulation settings for CPU/GPU hardware.</param>
    /// <param name="sensorConfig">Application sensor configuration.</param>
    public Computer(SimulationConfiguration simulationConfiguration, ISensorConfig sensorConfig)
        : this(new Settings(), simulationConfiguration, sensorConfig)
    { }

    /// <summary>
    /// Creates a new <see cref="IComputer" /> instance with sensor config.
    /// </summary>
    /// <param name="sensorConfig">Application sensor configuration.</param>
    public Computer(ISensorConfig sensorConfig)
        : this(new Settings(), null, sensorConfig)
    { }

    /// <summary>
    /// Creates a new <see cref="IComputer" /> instance with additional <see cref="ISettings" /> and simulation configuration.
    /// </summary>
    /// <param name="settings">Computer settings that will be transferred to each <see cref="IHardware" />.</param>
    /// <param name="simulationConfiguration">Simulation settings for CPU/GPU hardware.</param>
    public Computer(ISettings settings, SimulationConfiguration simulationConfiguration)
        : this(settings, simulationConfiguration, null)
    { }

    /// <summary>
    /// Creates a new <see cref="IComputer" /> instance with additional <see cref="ISettings" />, simulation configuration and sensor config.
    /// </summary>
    /// <param name="settings">Computer settings that will be transferred to each <see cref="IHardware" />.</param>
    /// <param name="simulationConfiguration">Simulation settings for CPU/GPU hardware.</param>
    /// <param name="sensorConfig">Application sensor configuration.</param>
    public Computer(ISettings settings, SimulationConfiguration simulationConfiguration, ISensorConfig sensorConfig)
    {
        _settings = settings ?? new Settings();
        _simulationConfiguration = simulationConfiguration;
        _sensorConfig = sensorConfig;
    }

    /// <inheritdoc />
    public event HardwareEventHandler HardwareAdded;

    /// <inheritdoc />
    public event HardwareEventHandler HardwareRemoved;

    /// <inheritdoc />
    public IList<IHardware> Hardware
    {
        get
        {
            lock (_lock)
            {
                List<IHardware> list = new();

                foreach (IGroup group in _groups)
                    list.AddRange(group.Hardware);

                return list;
            }
        }
    }

    /// <inheritdoc />
    public bool IsBatteryEnabled
    {
        get { return _batteryEnabled; }
        set
        {
            if (_open && value != _batteryEnabled)
            {
                if (value)
                {
                    Add(Detect("Battery", () => new BatteryGroup(_settings)));
                }
                else
                {
                    RemoveType<BatteryGroup>();
                }
            }

            _batteryEnabled = value;
        }
    }

    /// <inheritdoc />
    public bool IsControllerEnabled
    {
        get { return _controllerEnabled; }
        set
        {
            if (_open && value != _controllerEnabled)
            {
                if (value)
                {
                    Add(Detect("T-Balancer controllers", () => new TBalancerGroup(_settings)));
                    Add(Detect("Heatmaster controllers", () => new HeatmasterGroup(_settings)));
                    Add(Detect("Aqua Computer controllers", () => new AquaComputerGroup(_settings)));
                    Add(Detect("AeroCool controllers", () => new AeroCoolGroup(_settings)));
                    Add(Detect("NZXT controllers", () => new NzxtGroup(_settings)));
                    Add(Detect("Razer controllers", () => new RazerGroup(_settings)));
                }
                else
                {
                    RemoveType<TBalancerGroup>();
                    RemoveType<HeatmasterGroup>();
                    RemoveType<AquaComputerGroup>();
                    RemoveType<AeroCoolGroup>();
                    RemoveType<NzxtGroup>();
                    RemoveType<RazerGroup>();
                }
            }

            _controllerEnabled = value;
        }
    }

    /// <inheritdoc />
    public bool IsCpuEnabled
    {
        get { return _cpuEnabled; }
        set
        {
            if (_open && value != _cpuEnabled)
            {
                if (value)
                {
                    if (IsSimulationEnabled)
                        Add(Detect("Simulated CPU", () => new SimulatedCpuGroup(_simulationConfiguration, _settings)));
                    else
                        Add(Detect("CPU", () => new CpuGroup(_settings, _sensorConfig)));
                }
                else
                {
                    RemoveType<CpuGroup>();
                    RemoveType<SimulatedCpuGroup>();
                }
            }

            _cpuEnabled = value;
        }
    }

    /// <inheritdoc />
    public bool IsGpuEnabled
    {
        get { return _gpuEnabled; }
        set
        {
            if (_open && value != _gpuEnabled)
            {
                if (value)
                {
                    if (IsSimulationEnabled)
                    {
                        Add(Detect("Simulated GPU", () => new SimulatedGpuGroup(_simulationConfiguration, _settings)));
                    }
                    else
                    {
                        Add(Detect("NVIDIA GPUs", () => new NvidiaGroup(_settings, _sensorConfig)));
                        Add(Detect("AMD GPUs", () => new AmdGpuGroup(_settings, _sensorConfig)));
                        Add(Detect("Intel GPUs", () => new IntelGpuGroup(GetIntelCpus(), _settings, _sensorConfig)));
                    }
                }
                else
                {
                    RemoveType<AmdGpuGroup>();
                    RemoveType<NvidiaGroup>();
                    RemoveType<IntelGpuGroup>();
                    RemoveType<SimulatedGpuGroup>();
                }
            }

            _gpuEnabled = value;
        }
    }

    /// <inheritdoc />
    public bool IsMemoryEnabled
    {
        get { return _memoryEnabled; }
        set
        {
            if (_open && value != _memoryEnabled)
            {
                if (value)
                    Add(Detect("Memory", () => new MemoryGroup(_settings, _sensorConfig)));
                else
                    RemoveType<MemoryGroup>();
            }

            _memoryEnabled = value;
        }
    }

    /// <inheritdoc />
    public bool IsMotherboardEnabled
    {
        get { return _motherboardEnabled; }
        set
        {
            if (_open && value != _motherboardEnabled)
            {
                if (value)
                    Add(Detect("Motherboard", () => new MotherboardGroup(_smbios, _settings, _sensorConfig)));
                else
                    RemoveType<MotherboardGroup>();
            }

            _motherboardEnabled = value;
        }
    }

    /// <inheritdoc />
    public bool IsNetworkEnabled
    {
        get { return _networkEnabled; }
        set
        {
            if (_open && value != _networkEnabled)
            {
                if (value)
                    Add(Detect("Network", () => new NetworkGroup(_settings)));
                else
                    RemoveType<NetworkGroup>();
            }

            _networkEnabled = value;
        }
    }

    /// <inheritdoc />
    public bool IsPsuEnabled
    {
        get { return _psuEnabled; }
        set
        {
            if (_open && value != _psuEnabled)
            {
                if (value)
                {
                    Add(Detect("Corsair PSUs", () => new CorsairPsuGroup(_settings)));
                    Add(Detect("MSI PSUs", () => new MsiPsuGroup(_settings)));
                }
                else
                {
                    RemoveType<CorsairPsuGroup>();
                    RemoveType<MsiPsuGroup>();
                }
            }

            _psuEnabled = value;
        }
    }

    /// <inheritdoc />
    public bool IsStorageEnabled
    {
        get { return _storageEnabled; }
        set
        {
            if (_open && value != _storageEnabled)
            {
                if (value)
                    Add(Detect("Storage", () => new StorageGroup(_settings, _sensorConfig)));
                else
                    RemoveType<StorageGroup>();
            }

            _storageEnabled = value;
        }
    }

    /// <summary>
    /// Contains computer information table read in accordance with <see href="https://www.dmtf.org/standards/smbios">System Management BIOS (SMBIOS) Reference Specification</see>.
    /// </summary>
    public SMBios SMBios
    {
        get
        {
            if (!_open)
                throw new InvalidOperationException("SMBIOS cannot be accessed before opening.");

            return _smbios;
        }
    }

    /// <inheritdoc />
    public string GetReport()
    {
        lock (_lock)
        {
            using StringWriter w = new(CultureInfo.InvariantCulture);

            w.WriteLine();
            w.WriteLine("CapFrameX Monitoring Report");
            w.WriteLine();

            Version version = typeof(Computer).Assembly.GetName().Version;

            NewSection(w);
            w.Write("Version: ");
            w.WriteLine(version.ToString());
            w.WriteLine();

            NewSection(w);
            w.Write("Common Language Runtime: ");
            w.WriteLine(Environment.Version.ToString());
            w.Write("Operating System: ");
            w.WriteLine(Environment.OSVersion.ToString());
            w.Write("Process Type: ");
            w.WriteLine(IntPtr.Size == 4 ? "32-Bit" : "64-Bit");
            w.WriteLine();

            NewSection(w);
            w.WriteLine("Sensors");
            w.WriteLine();

            foreach (IGroup group in _groups)
            {
                foreach (IHardware hardware in group.Hardware)
                    ReportHardwareSensorTree(hardware, w, string.Empty);
            }

            w.WriteLine();

            NewSection(w);
            w.WriteLine("Parameters");
            w.WriteLine();

            foreach (IGroup group in _groups)
            {
                foreach (IHardware hardware in group.Hardware)
                    ReportHardwareParameterTree(hardware, w, string.Empty);
            }

            w.WriteLine();

            foreach (IGroup group in _groups)
            {
                string report = group.GetReport();
                if (!string.IsNullOrEmpty(report))
                {
                    NewSection(w);
                    w.Write(report);
                }

                foreach (IHardware hardware in group.Hardware)
                    ReportHardware(hardware, w);
            }

            return w.ToString();
        }
    }

    /// <summary>
    /// Triggers the <see cref="IVisitor.VisitComputer" /> method for the given observer.
    /// </summary>
    /// <param name="visitor">Observer who call to devices.</param>
    public void Accept(IVisitor visitor)
    {
        if (visitor == null)
            throw new ArgumentNullException(nameof(visitor));

        visitor.VisitComputer(this);
    }

    /// <summary>
    /// Triggers the <see cref="IElement.Accept" /> method with the given visitor for each device in each group.
    /// </summary>
    /// <param name="visitor">Observer who call to devices.</param>
    public void Traverse(IVisitor visitor)
    {
        lock (_lock)
        {
            // Use a for-loop instead of foreach to avoid a collection modified exception after sleep, even though everything is under a lock.
            for (int i = 0; i < _groups.Count; i++)
            {
                IGroup group = _groups[i];

                for (int j = 0; j < group.Hardware.Count; j++)
                    group.Hardware[j].Accept(visitor);
            }
        }
    }

    private void HardwareAddedEvent(IHardware hardware)
    {
        HardwareAdded?.Invoke(hardware);
    }

    private void HardwareRemovedEvent(IHardware hardware)
    {
        HardwareRemoved?.Invoke(hardware);
    }

    private void Add(IGroup group)
    {
        if (group == null)
            return;

        lock (_lock)
        {
            if (_groups.Contains(group))
                return;

            _groups.Add(group);

            if (group is IHardwareChanged hardwareChanged)
            {
                hardwareChanged.HardwareAdded += HardwareAddedEvent;
                hardwareChanged.HardwareRemoved += HardwareRemovedEvent;
            }
        }

        if (HardwareAdded != null)
        {
            foreach (IHardware hardware in group.Hardware)
                HardwareAdded(hardware);
        }
    }

    private void Remove(IGroup group)
    {
        lock (_lock)
        {
            if (!_groups.Contains(group))
                return;

            _groups.Remove(group);

            if (group is IHardwareChanged hardwareChanged)
            {
                hardwareChanged.HardwareAdded -= HardwareAddedEvent;
                hardwareChanged.HardwareRemoved -= HardwareRemovedEvent;
            }
        }

        if (HardwareRemoved != null)
        {
            foreach (IHardware hardware in group.Hardware)
                HardwareRemoved(hardware);
        }

        group.Close();
    }

    private void RemoveType<T>() where T : IGroup
    {
        List<T> list = [];

        lock (_lock)
        {
            foreach (IGroup group in _groups)
            {
                if (group is T t)
                    list.Add(t);
            }
        }

        foreach (T group in list)
            Remove(group);
    }

    /// <summary>
    /// If hasn't been opened before, opens <see cref="SMBios" />, <see cref="OpCode" /> and triggers the private <see cref="AddGroups" /> method depending on which categories are
    /// enabled.
    /// </summary>
    public void Open()
    {
        if (_open)
            return;

        _smbios = Detect("SMBIOS", () => new SMBios());

        Mutexes.Open();
        OpCode.Open();

        AddGroups();

        _open = true;
    }

    private void AddGroups()
    {
        if (_motherboardEnabled)
            Add(Detect("Motherboard", () => new MotherboardGroup(_smbios, _settings, _sensorConfig)));

        if (_cpuEnabled)
        {
            if (IsSimulationEnabled)
                Add(Detect("Simulated CPU", () => new SimulatedCpuGroup(_simulationConfiguration, _settings)));
            else
                Add(Detect("CPU", () => new CpuGroup(_settings, _sensorConfig)));
        }

        if (_memoryEnabled)
            Add(Detect("Memory", () => new MemoryGroup(_settings, _sensorConfig)));

        if (_gpuEnabled)
        {
            if (IsSimulationEnabled)
            {
                Add(Detect("Simulated GPU", () => new SimulatedGpuGroup(_simulationConfiguration, _settings)));
            }
            else
            {
                Add(Detect("NVIDIA GPUs", () => new NvidiaGroup(_settings, _sensorConfig)));
                Add(Detect("AMD GPUs", () => new AmdGpuGroup(_settings, _sensorConfig)));
                Add(Detect("Intel GPUs", () => new IntelGpuGroup(GetIntelCpus(), _settings, _sensorConfig)));
            }
        }

        if (_controllerEnabled)
        {
            Add(Detect("T-Balancer controllers", () => new TBalancerGroup(_settings)));
            Add(Detect("Heatmaster controllers", () => new HeatmasterGroup(_settings)));
            Add(Detect("Aqua Computer controllers", () => new AquaComputerGroup(_settings)));
            Add(Detect("AeroCool controllers", () => new AeroCoolGroup(_settings)));
            Add(Detect("NZXT controllers", () => new NzxtGroup(_settings)));
            Add(Detect("Razer controllers", () => new RazerGroup(_settings)));
        }

        if (_storageEnabled)
            Add(Detect("Storage", () => new StorageGroup(_settings, _sensorConfig)));

        if (_networkEnabled)
            Add(Detect("Network", () => new NetworkGroup(_settings)));

        if (_psuEnabled)
        {
            Add(Detect("Corsair PSUs", () => new CorsairPsuGroup(_settings)));
            Add(Detect("MSI PSUs", () => new MsiPsuGroup(_settings)));
        }

        if (_batteryEnabled)
            Add(Detect("Battery", () => new BatteryGroup(_settings)));
    }

    /// <summary>
    /// Logs <paramref name="step" /> and runs <paramref name="create" />. Hardware groups initialize
    /// vendor libraries and drivers in their constructors, where a native crash ends the process
    /// without an exception, so the last of these lines in a log names the step that was running.
    /// </summary>
    private static T Detect<T>(string step, Func<T> create)
    {
        Log.Information("Hardware detection: {Step}", step);
        return create();
    }

    private static void NewSection(TextWriter writer)
    {
        for (int i = 0; i < 8; i++)
            writer.Write("----------");

        writer.WriteLine();
        writer.WriteLine();
    }

    private static int CompareSensor(ISensor a, ISensor b)
    {
        int c = a.SensorType.CompareTo(b.SensorType);
        if (c == 0)
            return a.Index.CompareTo(b.Index);

        return c;
    }

    private static void ReportHardwareSensorTree(IHardware hardware, TextWriter w, string space)
    {
        w.WriteLine("{0}|", space);
        w.WriteLine("{0}+- {1} ({2})", space, hardware.Name, hardware.Identifier);

        ISensor[] sensors = hardware.Sensors;
        Array.Sort(sensors, CompareSensor);

        foreach (ISensor sensor in sensors)
            w.WriteLine("{0}|  +- {1,-14} : {2,8:G6} {3,8:G6} {4,8:G6} ({5})", space, sensor.Name, sensor.Value, sensor.Min, sensor.Max, sensor.Identifier);

        foreach (IHardware subHardware in hardware.SubHardware)
            ReportHardwareSensorTree(subHardware, w, "|  ");
    }

    private static void ReportHardwareParameterTree(IHardware hardware, TextWriter w, string space)
    {
        w.WriteLine("{0}|", space);
        w.WriteLine("{0}+- {1} ({2})", space, hardware.Name, hardware.Identifier);

        ISensor[] sensors = hardware.Sensors;
        Array.Sort(sensors, CompareSensor);

        foreach (ISensor sensor in sensors)
        {
            string innerSpace = space + "|  ";
            if (sensor.Parameters.Count > 0)
            {
                w.WriteLine("{0}|", innerSpace);
                w.WriteLine("{0}+- {1} ({2})", innerSpace, sensor.Name, sensor.Identifier);

                foreach (IParameter parameter in sensor.Parameters)
                {
                    string innerInnerSpace = innerSpace + "|  ";
                    w.WriteLine("{0}+- {1} : {2}", innerInnerSpace, parameter.Name, string.Format(CultureInfo.InvariantCulture, "{0} : {1}", parameter.DefaultValue, parameter.Value));
                }
            }
        }

        foreach (IHardware subHardware in hardware.SubHardware)
            ReportHardwareParameterTree(subHardware, w, "|  ");
    }

    private static void ReportHardware(IHardware hardware, TextWriter w)
    {
        string hardwareReport = hardware.GetReport();
        if (!string.IsNullOrEmpty(hardwareReport))
        {
            NewSection(w);
            w.Write(hardwareReport);
        }

        foreach (IHardware subHardware in hardware.SubHardware)
            ReportHardware(subHardware, w);
    }

    /// <summary>
    /// If opened before, removes all <see cref="IGroup" /> and triggers <see cref="OpCode.Close" />.
    /// </summary>
    public void Close()
    {
        if (!_open)
            return;

        lock (_lock)
        {
            while (_groups.Count > 0)
            {
                IGroup group = _groups[_groups.Count - 1];
                Remove(group);
            }
        }

        OpCode.Close();
        Mutexes.Close();

        _smbios = null;
        _open = false;
    }

    /// <summary>
    /// If opened before, removes all <see cref="IGroup" /> and recreates it.
    /// </summary>
    public void Reset()
    {
        if (!_open)
            return;

        RemoveGroups();
        AddGroups();
    }

    private void RemoveGroups()
    {
        lock (_lock)
        {
            while (_groups.Count > 0)
            {
                IGroup group = _groups[_groups.Count - 1];
                Remove(group);
            }
        }
    }

    private List<IntelCpu> GetIntelCpus()
    {
        // Create a temporary cpu group if one has not been added.
        lock (_lock)
        {
            IGroup cpuGroup = _groups.Find(x => x is CpuGroup) ?? new CpuGroup(_settings, _sensorConfig);
            return cpuGroup.Hardware.Select(x => x as IntelCpu).ToList();
        }
    }

    /// <summary>
    /// <see cref="Computer" /> specific additional settings passed to its <see cref="IHardware" />.
    /// </summary>
    private class Settings : ISettings
    {
        public bool Contains(string name)
        {
            return false;
        }

        public void SetValue(string name, string value)
        { }

        public string GetValue(string name, string value)
        {
            return value;
        }

        public void Remove(string name)
        { }
    }
}
