// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using BlackSharp.Hardware.Memory.Hardware;
using BlackSharp.Hardware.Memory.Models;
using CapFrameX.Service.Monitoring.Contracts;
using CapFrameX.Service.Monitoring.Hardware.Memory.Sensors;
using BlackSharpMemoryType = BlackSharp.Hardware.Memory.Enums.MemoryType;

namespace CapFrameX.Service.Monitoring.Hardware.Memory;

internal sealed class DimmMemory : Hardware
{
    /// <summary>
    /// Minimum time between two temperature reads of one module.
    /// </summary>
    internal static readonly TimeSpan TemperatureRefreshInterval = TimeSpan.FromSeconds(2);

    // Sensor indices of the capacity, as the RAMSPDToolkit versions numbered them, so saved sensor
    // settings keep their identifiers.
    private const int Ddr5CapacityIndex = 15;
    private const int CapacityIndex = 18;

    private static readonly char[] SpdPadding = ['\0', ' ', '\t', '\r', '\n'];

    private readonly SpdThermalSensor _thermalSensor;
    private readonly string _manufacturer;
    private readonly string _partNumber;

    // temperatureReader: null when the module has no usable thermal sensor. temperatureRefreshPhase offsets
    // this module's temperature reads from those of the other modules.
    public DimmMemory(MemoryHardware module, DimmTemperatureReader temperatureReader, TimeSpan temperatureRefreshPhase, ISettings settings, ISensorConfig sensorConfig = null)
        : this(module.Snapshot, temperatureReader, temperatureRefreshPhase, settings, sensorConfig)
    { }

    internal DimmMemory(MemoryModuleSnapshot snapshot, DimmTemperatureReader temperatureReader, TimeSpan temperatureRefreshPhase, ISettings settings, ISensorConfig sensorConfig = null)
        : this(snapshot.Location.SlotIndex, snapshot.MemoryType, ManufacturerName(snapshot), Clean(snapshot.StaticData.ModulePartNumber), snapshot.StaticData.CapacityGB, temperatureReader, temperatureRefreshPhase, settings, sensorConfig)
    { }

    private DimmMemory(int slot, BlackSharpMemoryType memoryType, string manufacturer, string partNumber, double? capacityGB, DimmTemperatureReader temperatureReader, TimeSpan temperatureRefreshPhase, ISettings settings, ISensorConfig sensorConfig)
        : base(DisplayName(slot, manufacturer, partNumber), new Identifier("memory", "dimm", $"{slot}"), settings)
    {
        _manufacturer = manufacturer;
        _partNumber = partNumber;

        if (temperatureReader != null)
        {
            _thermalSensor = new SpdThermalSensor($"DIMM #{slot}",
                slot,
                SensorType.Temperature,
                this,
                settings,
                temperatureReader.Read,
                new RefreshThrottle(TemperatureRefreshInterval, temperatureRefreshPhase),
                sensorConfig)
            { PresentationSortKey = $"1_{slot}" };

            ActivateSensor(_thermalSensor);
        }

        if (capacityGB is double capacity)
        {
            var sensor = new Sensor("Capacity", memoryType == BlackSharpMemoryType.DDR5 ? Ddr5CapacityIndex : CapacityIndex, false, SensorType.Data, this, null, _settings)
            {
                Value = (float)capacity,
            };

            ActivateSensor(sensor);
        }
    }

    public override HardwareType HardwareType => HardwareType.Memory;

    public override IDictionary<string, string> Properties
    {
        get
        {
            // Identity is read during discovery; reading properties never accesses the SMBus.
            SortedDictionary<string, string> properties = new();

            if (!string.IsNullOrWhiteSpace(_manufacturer))
                properties.Add("Manufacturer", _manufacturer);

            if (!string.IsNullOrWhiteSpace(_partNumber))
                properties.Add("PartNumber", _partNumber);

            return properties;
        }
    }

    public override void Update()
    {
        _thermalSensor?.UpdateSensor();
    }

    internal static string DisplayName(int slot, string manufacturer, string partNumber)
    {
        bool hasManufacturer = !string.IsNullOrWhiteSpace(manufacturer);
        bool hasPartNumber = !string.IsNullOrWhiteSpace(partNumber);

        if (hasManufacturer && hasPartNumber)
            return $"{manufacturer} - {partNumber} (#{slot})";

        if (hasManufacturer || hasPartNumber)
            return $"{(hasManufacturer ? manufacturer : partNumber)} (#{slot})";

        return $"DIMM #{slot}";
    }

    // The JEP106 name of the module manufacturer. The library reports an ID its table lacks by the ID
    // ("JEP106(Bank 7, Code 0xD3)"), which is no name: then the ID from the SPD is looked up in
    // JedecManufacturerTable, which adds the entries the library's table lost. Null when neither knows it.
    internal static string ManufacturerName(MemoryModuleSnapshot snapshot)
    {
        MemoryStaticData staticData = snapshot.StaticData;
        string manufacturer = Clean(staticData.ModuleManufacturer);

        if (manufacturer != null && manufacturer != Clean(staticData.ModuleManufacturerID) && !manufacturer.StartsWith("JEP106(", StringComparison.Ordinal))
            return manufacturer;

        return TryReadModuleManufacturerId(snapshot, out ushort id) && JedecManufacturerTable.TryGetName(id, out string name)
            ? name
            : null;
    }

    // The JEDEC module manufacturer ID of the SPD (continuation codes, then the code): DDR5 bytes 512-513,
    // DDR4 320-321, DDR3 117-118.
    internal static bool TryReadModuleManufacturerId(MemoryModuleSnapshot snapshot, out ushort id)
    {
        id = 0;

        int offset = snapshot.MemoryType switch
        {
            BlackSharpMemoryType.DDR5 => 512,
            BlackSharpMemoryType.DDR4 => 320,
            BlackSharpMemoryType.DDR3 => 117,
            _ => -1
        };

        byte[] spd = offset < 0 ? null : snapshot.DumpSPD();
        if (spd == null || spd.Length < offset + 2)
            return false;

        id = (ushort)(spd[offset] | (spd[offset + 1] << 8));
        return id != 0;
    }

    private static string Clean(string value)
    {
        string trimmed = value?.Trim(SpdPadding);
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
