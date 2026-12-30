// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using CapFrameX.Service.Monitoring.Contracts;
using CapFrameX.Service.Monitoring.KernelDriver;
using CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc;
using CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc.EC;
using CapFrameX.Service.Monitoring.PawnIo;
using Serilog;
using OperatingSystem = CapFrameX.Service.Monitoring.Software.OperatingSystem;

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard;

/// <summary>
/// Represents the motherboard of a computer with its <see cref="LpcIO" /> and <see cref="EmbeddedController" /> as <see cref="SubHardware" />.
/// </summary>
public class Motherboard : IHardware
{
    private readonly LMSensors _lmSensors;
    private readonly LpcIO _lpcIO;
    private readonly string _name;
    private readonly ISettings _settings;
    private string _customName;

    /// <summary>
    /// Finds the hardware monitoring chips of the mainboard and creates their sensors.
    /// </summary>
    /// <param name="smBios"><see cref="CapFrameX.Service.Monitoring.Hardware.SMBios" /> table containing motherboard data.</param>
    /// <param name="settings">Additional settings passed by <see cref="IComputer" />.</param>
    /// <param name="sensorConfig">Knows which sensors are evaluated; a chip is only read while one of its sensors is.</param>
    public Motherboard(SMBios smBios, ISettings settings, ISensorConfig sensorConfig = null)
        : this(smBios, MainboardIdentity.From(smBios), settings, sensorConfig, () => new LpcIo(), true, openChipset: IntelPchThermal.Open)
    { }

    /// <param name="smBios">The SMBIOS, for the report.</param>
    /// <param name="identity">The mainboard.</param>
    /// <param name="settings">Additional settings passed by <see cref="IComputer" />.</param>
    /// <param name="sensorConfig">Knows which sensors are evaluated.</param>
    /// <param name="createPort">Opens the driver module for the ports of the chips. Tests put a simulated chip behind it.</param>
    /// <param name="findControllers">Whether to look for embedded and management controllers.</param>
    /// <param name="clockMilliseconds">The clock behind the read intervals; the system's by default.</param>
    /// <param name="openChipset">Opens the temperature sensor of an Intel chipset; null looks for none.</param>
    internal Motherboard(SMBios smBios, MainboardIdentity identity, ISettings settings, ISensorConfig sensorConfig, Func<ILpcPort> createPort, bool findControllers, Func<long> clockMilliseconds = null, Func<IntelPchThermal> openChipset = null)
    {
        _settings = settings;
        SMBios = smBios;
        Manufacturer = identity.Manufacturer;
        Model = identity.Model;

        if (identity.ProductName.Length == 0)
            _name = Manufacturer.ToString();
        else
            _name = Manufacturer == Manufacturer.Unknown ? identity.ProductName : Manufacturer + " " + identity.ProductName;

        _customName = settings.GetValue(new Identifier(Identifier, "name").ToString(), _name);

        List<ISuperIO> superIO;
        if (OperatingSystem.IsUnix)
        {
            _lmSensors = new LMSensors();
            superIO = _lmSensors.SuperIO.ToList();
        }
        else
        {
            _lpcIO = new LpcIO(identity, createPort);
            superIO = _lpcIO.SuperIO.ToList();

            if (findControllers && Ipmi.IsBmcPresent())
                superIO.Add(new Ipmi());
        }

        // The embedded controller first: it is only read on boards it is known for, so of two sensors with the same
        // meaning its one gets the plain name.
        var names = new MainboardSensorNames();
        EmbeddedController embeddedController = findControllers ? EmbeddedController.Create(identity, names, superIO.Count, settings, sensorConfig) : null;
        var subHardware = new List<IHardware>();

        for (int position = 0; position < superIO.Count; position++)
        {
            // There may be more than one chip of the same type: they are numbered per type.
            ISuperIO chip = superIO[position];
            int index = superIO.Take(position).Count(other => other.Chip == chip.Chip);

            ReadOnce(chip);
            IReadOnlyList<MainboardSensorDefinition> definitions = MainboardSensorCatalog.Create(chip, identity, index, position, names, out bool isKnownBoard);
            LogChip(chip, definitions, isKnownBoard);
            subHardware.Add(new SuperIOHardware(this, chip, definitions, Model, settings, sensorConfig, index, clockMilliseconds));
        }

        if (embeddedController != null)
        {
            Log.Information("Mainboard: embedded controller known for this board, {Sensors}", string.Join(", ", embeddedController.Sensors.Select(sensor => sensor.Name)));
            subHardware.Add(embeddedController);
        }

        bool hasMonitoringChip = subHardware.Count > 0;

        // Last, so that it takes no name from a sensor the board has anyway.
        IntelPchThermal chipset = OperatingSystem.IsUnix ? null : openChipset?.Invoke();
        if (chipset?.IsPresent() == true)
        {
            var hardware = new IntelChipsetHardware(this, chipset, names, superIO.Count + 1, settings, sensorConfig, clockMilliseconds);
            Log.Information("Mainboard: temperature sensor of the Intel chipset found: {Sensor}", hardware.Sensors[0].Name);
            subHardware.Add(hardware);
        }
        else if (chipset != null)
        {
            Log.Information("Mainboard: the Intel chipset is known, but its temperature sensor does not answer");
            chipset.Close();
        }

        if (!hasMonitoringChip)
            Log.Information("Mainboard: no hardware monitoring chip found on {Mainboard}. {Report}", _name, _lpcIO?.GetReport()?.Replace(Environment.NewLine, " "));

        SubHardware = subHardware.ToArray();
    }

    // The one read without a demand, at the start: which inputs of an unknown board have a sensor shows only their value.
    // Another monitoring program may hold the bus, and a sensor missing here would drop out of the user's profile.
    private static void ReadOnce(ISuperIO chip)
    {
        const int attempts = 20;

        for (int i = 0; i < attempts; i++)
        {
            chip.Update(SuperIoReadings.All);
            if (chip.Temperatures.Any(value => value != null) || chip.Voltages.Any(value => value != null))
                return;
        }
    }

    // Every input with its value and name: with it a user's log is enough to correct a name or to add a board.
    private void LogChip(ISuperIO chip, IReadOnlyList<MainboardSensorDefinition> definitions, bool isKnownBoard)
    {
        Log.Information("Mainboard: {Chip} on {Mainboard}, board {Known} in the tables", ChipName.GetName(chip.Chip), _name, isKnownBoard ? "found" : "not found");

        LogInputs("temperatures (°C)", SensorType.Temperature, chip.Temperatures);
        LogInputs("fans (RPM)", SensorType.Fan, chip.Fans);
        LogInputs("voltages at the inputs (V)", SensorType.Voltage, chip.Voltages);

        void LogInputs(string kind, SensorType type, float?[] values)
        {
            var inputs = new List<string>();
            for (int i = 0; i < values.Length; i++)
            {
                MainboardSensorDefinition definition = definitions.FirstOrDefault(candidate => candidate.Type == type && candidate.Index == i);
                if (definition == null && values[i] == null && type != SensorType.Voltage)
                    continue;

                string source = type == SensorType.Temperature ? chip.GetTemperatureSource(i).Name : null;
                string value = values[i]?.ToString("0.###", CultureInfo.InvariantCulture) ?? "no value";
                string name = definition == null ? "not listed" : $"{definition.Name} [{definition.Origin}, {definition.Evidence}]";
                inputs.Add($"{i}{(source == null ? string.Empty : " " + source)} = {value}: {name}");
            }

            Log.Information("Mainboard: {Kind}: {Inputs}", kind, string.Join("; ", inputs));
        }
    }

    // The motherboard's sensors belong to its sub-hardware (super I/O chips, embedded
    // controller); the motherboard itself never adds or removes a sensor.

    /// <inheritdoc />
    public event SensorEventHandler SensorAdded { add { } remove { } }

    /// <inheritdoc />
    public event SensorEventHandler SensorRemoved { add { } remove { } }

    /// <inheritdoc />
    public HardwareType HardwareType => HardwareType.Motherboard;

    /// <inheritdoc />
    public Identifier Identifier => new("motherboard");

    /// <summary>
    /// Gets the <see cref="CapFrameX.Service.Monitoring.Hardware.Motherboard.Manufacturer" />.
    /// </summary>
    public Manufacturer Manufacturer { get; }

    /// <summary>
    /// Gets the <see cref="CapFrameX.Service.Monitoring.Hardware.Motherboard.Model" />.
    /// </summary>
    public Model Model { get; }

    /// <summary>
    /// Gets the name obtained from <see cref="CapFrameX.Service.Monitoring.Hardware.SMBios" />.
    /// </summary>
    public string Name
    {
        get { return _customName; }
        set
        {
            string identifier = new Identifier(Identifier, "name").ToString();

            if (!string.IsNullOrEmpty(value))
            {
                _customName = value;
                _settings.SetValue(identifier, value);
            }
            else
            {
                _customName = _name;
                _settings.Remove(identifier);
            }
        }
    }

    /// <inheritdoc />
    /// <returns>Always <see langword="null" /></returns>
    public virtual IHardware Parent
    {
        get { return null; }
    }

    /// <inheritdoc />
    public virtual IDictionary<string, string> Properties => new SortedDictionary<string, string>();

    /// <inheritdoc />
    public ISensor[] Sensors
    {
        get { return Array.Empty<ISensor>(); }
    }

    /// <summary>
    /// Gets the <see cref="CapFrameX.Service.Monitoring.Hardware.SMBios" /> information.
    /// </summary>
    public SMBios SMBios { get; }

    /// <inheritdoc />
    public IHardware[] SubHardware { get; }

    /// <inheritdoc />
    public string GetReport()
    {
        StringBuilder r = new();

        r.AppendLine("Motherboard");
        r.AppendLine();
        r.Append(SMBios?.GetReport());

        if (_lpcIO != null)
            r.Append(_lpcIO.GetReport());

        return r.ToString();
    }

    /// <summary>
    /// Motherboard itself cannot be updated. Update <see cref="SubHardware" /> instead.
    /// </summary>
    public void Update() { }

    /// <inheritdoc />
    public virtual string GetDriverVersion()
      => "Unknown";

    /// <inheritdoc />
    public void Accept(IVisitor visitor)
    {
        if (visitor == null)
            throw new ArgumentNullException(nameof(visitor));

        visitor.VisitHardware(this);
    }

    /// <inheritdoc />
    public void Traverse(IVisitor visitor)
    {
        foreach (IHardware hardware in SubHardware)
            hardware.Accept(visitor);
    }

    /// <summary>
    /// Closes <see cref="SubHardware" /> using <see cref="Hardware.Close" />.
    /// </summary>
    public void Close()
    {
        foreach (IHardware iHardware in SubHardware)
        {
            if (iHardware is Hardware hardware)
                hardware.Close();
        }

        _lmSensors?.Close();
        _lpcIO?.Close();
    }
}
