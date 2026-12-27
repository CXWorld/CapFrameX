namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// The capture section of the settings file.
/// </summary>
/// <remarks>
/// Flat, mutable and with a default on every property, like the rest of the file, so a file written
/// before the section existed loads with CapFrameX 1.x's defaults. The run history is the exception:
/// 1.x shipped it off, and the capture view of 2.0 is built around it.
/// </remarks>
public sealed class PersistedCaptureSettings
{
    /// <summary>Gesture that starts and stops a capture; empty for none.</summary>
    public string Hotkey { get; set; } = "F11";

    /// <summary>Gesture that empties the run history; empty for none.</summary>
    public string ResetHistoryHotkey { get; set; } = "Alt+R";

    /// <summary>How long a capture records; 0 records until it is stopped.</summary>
    public double CaptureTimeSeconds { get; set; } = 20d;

    /// <summary>How long a capture waits after it was asked for.</summary>
    public double StartDelaySeconds { get; set; }

    /// <summary>What a hotkey sounds like.</summary>
    public string HotkeySound { get; set; } = "voice";

    /// <summary>How loud, 0 to 100.</summary>
    public int HotkeySoundVolume { get; set; } = 25;

    /// <summary>Whether the overlay hides while a capture records.</summary>
    public bool HideOverlayWhileCapturing { get; set; } = true;

    /// <summary>Whether sensor values are recorded with the frames.</summary>
    public bool LogSensors { get; set; } = true;

    /// <summary>Whether captures are kept in the run history.</summary>
    public bool UseRunHistory { get; set; } = true;

    /// <summary>How many runs make a complete history.</summary>
    public int HistoryRuns { get; set; } = 3;

    /// <summary>Key of the history's second metric.</summary>
    public string SecondMetric { get; set; } = "p1";

    /// <summary>Key of the history's third metric.</summary>
    public string ThirdMetric { get; set; } = "p0dot2";

    /// <summary>Whether a complete history is aggregated into one record.</summary>
    public bool Aggregate { get; set; }

    /// <summary>Whether, while aggregating, only the aggregated record is written.</summary>
    public bool SaveAggregationOnly { get; set; } = true;

    /// <summary>What happens to an outlier.</summary>
    public string OutlierHandling { get; set; } = "replace";

    /// <summary>How far from the median a run may lie, in per cent.</summary>
    public int OutlierPercentage { get; set; } = 3;

    /// <summary>Which metric the outlier analysis compares.</summary>
    public string RelatedMetric { get; set; } = "second";

    /// <summary>Whether the list of programs that are no games is kept up to date.</summary>
    public bool UpdateIgnoreList { get; set; } = true;

    /// <summary>Whether what the user puts on that list or takes off it is suggested to CapFrameX.</summary>
    public bool SuggestIgnored { get; set; }

    /// <summary>A copy, so a rejected patch leaves the live section untouched.</summary>
    public PersistedCaptureSettings Copy() => (PersistedCaptureSettings)MemberwiseClone();
}
