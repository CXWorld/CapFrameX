using System;

namespace CapFrameX.Contracts.Sensor
{
    public static class SensorIdentifierHelper
    {
        // The note behind the name of a mainboard sensor whose meaning is estimated. An import of new board tables
        // can confirm the name, and what the user chose must then find the sensor again. The names of a board are
        // unique without the note (MainboardSensorNames.Claim).
        private const string EstimateNote = " (est.)";

        /// <summary>
        /// Builds a version-stable identifier from hardware name, sensor type, and sensor name.
        /// Format: "{HardwareName}/{sensorTypeLowercase}/{sensorName}"
        /// Returns null if hardwareName is null or empty (e.g., for non-hardware entries).
        /// </summary>
        public static string BuildStableIdentifier(string hardwareName, string sensorType, string sensorName)
        {
            if (string.IsNullOrEmpty(hardwareName))
                return null;

            if (sensorName?.EndsWith(EstimateNote, StringComparison.Ordinal) == true)
                sensorName = sensorName.Substring(0, sensorName.Length - EstimateNote.Length);

            var sensorTypeLower = sensorType?.ToLowerInvariant() ?? string.Empty;
            return $"{hardwareName}/{sensorTypeLower}/{sensorName}";
        }

        /// <summary>
        /// Builds a stable identifier from an ISensorEntry.
        /// Returns null if the entry has no HardwareName.
        /// </summary>
        public static string BuildStableIdentifier(ISensorEntry entry)
        {
            return BuildStableIdentifier(entry.HardwareName, entry.SensorType, entry.Name);
        }
    }
}
