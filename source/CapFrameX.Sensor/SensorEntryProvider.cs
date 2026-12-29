using CapFrameX.Contracts.Sensor;
using CapFrameX.Extensions;
using CapFrameX.Monitoring.Contracts;
using LibreHardwareMonitor.Hardware;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CapFrameX.Sensor
{
    public class SensorEntryProvider : ISensorEntryProvider
    {
        private readonly ISensorService _sensorService;
        private readonly ISensorConfig _sensorConfig;

        public Action ConfigChanged { get; set; }

        public SensorEntryProvider(ISensorService sensorService,
            ISensorConfig sensorConfig)
        {
            _sensorService = sensorService;
            _sensorConfig = sensorConfig;
        }

        public async Task<IEnumerable<ISensorEntry>> GetWrappedSensorEntries()
        {
            var sensorEntries = await _sensorService.GetSensorEntries();
            var wrappedEntries = sensorEntries.Select(WrapSensorEntry);

            // Detect hardware/library changes by comparing identifier sets,
            // not just counts. This catches cases where sensor indices shifted
            // between versions while the total number of sensors stayed the same.
            bool needsReset = !_sensorConfig.HasConfigFile;

            if (!needsReset)
            {
                var configCopy = _sensorConfig.GetSensorConfigCopy();
                var currentIdentifiers = new HashSet<string>(sensorEntries.Select(e => e.Identifier));
                needsReset = currentIdentifiers.Any(id => !configCopy.ContainsKey(id));
            }

            if (needsReset)
            {
                var saved = _sensorConfig.GetSensorConfigCopy();
                var savedByStableId = _sensorConfig.GetStableSensorConfigCopy();
                _sensorConfig.ResetConfig();
                wrappedEntries.ForEach(entry => SetIsActiveDefault(entry, saved, savedByStableId));
                await SaveSensorConfig();
            }

            return wrappedEntries;
        }

        public async Task SaveSensorConfig()
        {
            await _sensorConfig.Save();
        }

        private SensorEntryWrapper WrapSensorEntry(ISensorEntry entry)
        {
            return new SensorEntryWrapper()
            {
                Identifier = entry.Identifier,
                Name = entry.Name,
                SensorType = entry.SensorType,
                HardwareType = entry.HardwareType,
                HardwareName = entry.HardwareName,
                UseForLogging = _sensorConfig.IsSelectedForLogging(entry.Identifier),
                UpdateLogState = UpdateLogState
            };
        }

        private void UpdateLogState(string identifier, string stableIdentifier, bool useForLogging)
        {
            ConfigChanged?.Invoke();
            _sensorConfig.SelectForLogging(identifier, useForLogging);
            _sensorConfig.SelectStableForLogging(stableIdentifier, useForLogging);
        }

        // The identifier has the index of the sensor, which another version or other hardware can give to another sensor;
        // the stable one has its name, which two equal devices share. A deselected default stays deselected only if both
        // agree or only the name is known.
        private void SetIsActiveDefault(ISensorEntry sensor, Dictionary<string, bool> saved, Dictionary<string, bool> savedByStableId)
        {
            var stableId = SensorIdentifierHelper.BuildStableIdentifier(sensor);
            bool isKnown = saved.TryGetValue(sensor.Identifier, out bool isSelected);
            bool isKnownByName = savedByStableId.TryGetValue(stableId ?? string.Empty, out bool isSelectedByName);

            bool isActive = isKnownByName && (!isKnown || isSelected == isSelectedByName)
                ? isSelectedByName
                : isSelected || GetIsDefaultActiveSensor(sensor);

            _sensorConfig.SelectForLogging(sensor.Identifier, isActive);
            _sensorConfig.SelectStableForLogging(stableId, isActive);
        }

        public bool GetIsDefaultActiveSensor(ISensorEntry sensor)
        {
            Enum.TryParse(sensor.HardwareType, out HardwareType hardwareType);
            Enum.TryParse(sensor.SensorType, out SensorType sensorType);

            // Nothing of the mainboard is read unless the user chooses it, whatever its name.
            if (hardwareType is HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.EmbeddedController)
                return false;

            bool isDefault = false;

            switch (sensor.Name)
            {
                case "CPU Total" when hardwareType == HardwareType.Cpu:
                case "CPU Max" when hardwareType == HardwareType.Cpu:
                case "CPU Max Clock" when sensorType == SensorType.Clock:
                case "CPU Package" when sensorType == SensorType.Power:
                case "CPU Package" when sensorType == SensorType.Temperature:
                case "CPU Package (Tctl/Tdie)" when sensorType == SensorType.Temperature:
                case "GPU Core" when sensorType == SensorType.Load:
                case "GPU Core" when sensorType == SensorType.Temperature:
                case "GPU Core" when sensorType == SensorType.Clock:
                case "GPU Power" when hardwareType == HardwareType.GpuNvidia && sensorType == SensorType.Power:
                case "GPU Power Limit" when hardwareType == HardwareType.GpuNvidia:
                case "GPU Total" when hardwareType == HardwareType.GpuAmd:
				case "GPU TBP" when hardwareType == HardwareType.GpuAmd:
                case "GPU TBP" when hardwareType == HardwareType.GpuIntel:
                case "GPU TDP" when hardwareType == HardwareType.GpuIntel:
                case "RAM Game Used" when hardwareType == HardwareType.Memory:
                case "GPU Memory Dedicated" when sensorType == SensorType.Data:
                case "GPU Memory Allocated" when sensorType == SensorType.Data:
                case "GPU Memory Dedicated Game" when sensorType == SensorType.Data:
                    isDefault = true;
                    break;
            }

            return isDefault;
        }
    }
}
