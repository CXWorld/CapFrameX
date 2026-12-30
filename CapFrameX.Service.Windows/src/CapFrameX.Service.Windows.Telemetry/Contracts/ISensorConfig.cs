namespace CapFrameX.Service.Monitoring.Contracts;

public interface ISensorConfig
{
    bool IsCapturing { get; set; }

    bool HasConfigFile { get; }

    int SensorEntryCount { get; }

    bool WsSensorsEnabled { get; set; }

    bool WsActiveSensorsEnabled { get; set; }

    int SensorLoggingRefreshPeriod { get; set; }

    bool IsSelectedForLogging(string identifier);

    void SelectForLogging(string identifier, bool isActive);

    bool IsSelectedForOverlay(string identifier);

    void SelectForOverlay(string identifier, bool isActive);

    bool GetSensorEvaluate(string identifier);

    /// <summary>
    /// Whether somebody asks for this very sensor. Unlike <see cref="GetSensorEvaluate"/> it leaves out the
    /// first evaluation of every sensor, which gives it a value in the catalogue.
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
