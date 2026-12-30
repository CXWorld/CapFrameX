using CapFrameX.Service.Monitoring.Contracts;

namespace CapFrameX.Service.Monitoring.Telemetry;

/// <summary>
/// Tells the hardware classes which sensors are wanted, so the expensive ones - vendor API calls,
/// SMU and PMC counters, SMART queries - are only evaluated for a sensor somebody asked for.
/// </summary>
/// <remarks>
/// The hardware classes ask <see cref="GetSensorEvaluate"/> per sensor on every update. The answer
/// follows CapFrameX 1.x: a sensor is evaluated the first time it is seen, so it exists with a
/// value in the catalogue, and afterwards only while it is requested. Selection, overlay and
/// persistence belong to the service, not to this library, so those members do nothing here.
/// </remarks>
internal sealed class DemandSensorConfig : ISensorConfig
{
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private volatile IReadOnlySet<string> _requested = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The sensors the current read asks for.</summary>
    public IReadOnlySet<string> Requested
    {
        get => _requested;
        set => _requested = value;
    }

    public bool IsCapturing { get; set; }

    public bool HasConfigFile => false;

    public int SensorEntryCount => 0;

    public bool WsSensorsEnabled { get; set; }

    public bool WsActiveSensorsEnabled { get; set; }

    public int SensorLoggingRefreshPeriod { get; set; } = 250;

    public bool GetSensorEvaluate(string identifier)
    {
        // Called from the update of one hardware at a time, under the source's lock.
        if (_seen.Add(identifier))
        {
            return true;
        }

        return _requested.Contains(identifier);
    }

    /// <remarks>
    /// Whoever asks for every sensor does not ask for those that are read only when chosen
    /// (<see cref="Core.Platform.SensorDescriptor.OnlyWhenChosen"/>), so a request for one names it.
    /// </remarks>
    public bool IsSensorChosen(string identifier) => _requested.Contains(identifier);

    public bool IsSelectedForLogging(string identifier) => false;

    public void SelectForLogging(string identifier, bool isActive)
    {
    }

    public bool IsSelectedForOverlay(string identifier) => false;

    public void SelectForOverlay(string identifier, bool isActive)
    {
    }

    public Task Save() => Task.CompletedTask;

    public void ResetConfig()
    {
    }

    public void ResetEvaluate() => _seen.Clear();

    public Dictionary<string, bool> GetSensorConfigCopy() => [];

    public bool IsSelectedForLoggingByStableId(string stableIdentifier) => false;

    public void SelectStableForLogging(string stableIdentifier, bool isActive)
    {
    }

    public Dictionary<string, bool> GetStableSensorConfigCopy() => [];
}
