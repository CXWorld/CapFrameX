using System.Collections.Generic;
using System.Threading.Tasks;
using System;

namespace CapFrameX.Monitoring.Contracts
{
    public interface ISensorConfig
    {
        bool IsCapturing { get; set; }

        bool IsSensorLoggingActive { get; set; }

        bool HasConfigFile { get; }

        int SensorEntryCount { get; }

        bool WsSensorsEnabled { get; set; }

        bool WsActiveSensorsEnabled { get; set; }

        /// <summary>
        /// Indicates whether the current OSD layout contains at least one hardware-sensor
        /// identifier. Online metrics and other synthetic OSD rows do not count.
        /// </summary>
        bool HasSelectedOverlaySensors { get; }

        /// <summary>
        /// Indicates whether the current OSD layout contains a selected PmcReader sensor.
        /// </summary>
        bool HasSelectedPmcOverlaySensors { get; }

        /// <summary>
        /// Indicates whether the capture configuration contains a selected PmcReader sensor.
        /// </summary>
        bool HasSelectedPmcLoggingSensors { get; }

        /// <summary>
        /// Whether somebody needs every sensor regardless of the logging/overlay selection. It
        /// also keeps the sensor snapshot stream running.
        /// </summary>
        bool EvaluateAllSensors { get; }

        /// <summary>
        /// Whether a lease (<see cref="AcquireSensors"/>) names a hardware or PmcReader sensor. It
        /// keeps the sensor snapshot stream running, also with the overlay switched off.
        /// </summary>
        bool HasLeasedSensors { get; }

        /// <summary>
        /// Keeps every sensor available for an independent live consumer until the returned
        /// lease is disposed, except those that are read only when chosen
        /// (<see cref="IsSensorChosen"/>). For a consumer that shows a few sensors only, take
        /// <see cref="AcquireSensors"/>.
        /// </summary>
        IDisposable AcquireAllSensors();

        /// <summary>
        /// Keeps only the sensors with the given runtime identifiers available for an
        /// independent live consumer until the returned lease is disposed. The function is read
        /// on every evaluation and returns the current identifiers; null stands for every sensor,
        /// as <see cref="AcquireAllSensors"/> does. A leased hardware or PmcReader sensor counts
        /// as a selected overlay sensor for the polling gates
        /// (<see cref="HasSelectedOverlaySensors"/>, <see cref="HasSelectedPmcOverlaySensors"/>).
        /// </summary>
        IDisposable AcquireSensors(Func<IReadOnlySet<string>> identifiers);

        int SensorLoggingRefreshPeriod { get; set; }

        bool IsSelectedForLogging(string identifier);

        void SelectForLogging(string identifier, bool isActive);

        bool IsSelectedForOverlay(string identifier);

        void SelectForOverlay(string identifier, bool isActive);

        bool GetSensorEvaluate(string identifier);

        /// <summary>
        /// Whether somebody chose this very sensor: for the overlay, for a running capture or the active-sensors
        /// websocket, or with a lease that names it, as a tile design has. Unlike
        /// <see cref="GetSensorEvaluate"/> it leaves out the read of every sensor after the start and those who
        /// want all sensors.
        /// </summary>
        bool IsSensorChosen(string identifier);

        Task Save();

        void ResetConfig();

        void ResetEvaluate();

        Dictionary<string, bool> GetSensorConfigCopy();

        bool IsSelectedForLoggingByStableId(string stableIdentifier);

        void SelectStableForLogging(string stableIdentifier, bool isActive);

        Dictionary<string, bool> GetStableSensorConfigCopy();
    }
}
