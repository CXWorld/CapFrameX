namespace CapFrameX.Service.Contracts.Capture;

/// <summary>
/// The capture settings of CapFrameX 1.x that 2.0 keeps: what the settings card and the run history
/// card of the capture view show.
/// </summary>
/// <remarks>
/// A section of <c>/api/settings</c>, and also answered and changed through
/// <c>/api/capture/settings</c>. The defaults are 1.x's, except that the run history is on: the
/// capture view is built around it.
/// </remarks>
/// <param name="Hotkey">Gesture that starts and stops a capture, for example <c>F11</c>; empty where the settings file names none.</param>
/// <param name="ResetHistoryHotkey">Gesture that empties the run history, for example <c>Alt+R</c>; empty where the settings file names none.</param>
/// <param name="CaptureTimeSeconds">How long a capture records; 0 records until it is stopped.</param>
/// <param name="StartDelaySeconds">How long a capture waits after it was asked for.</param>
/// <param name="HotkeySound">What a hotkey sounds like: <c>none</c>, <c>sound</c> or <c>voice</c>.</param>
/// <param name="HotkeySoundVolume">How loud, 0 to 100.</param>
/// <param name="HideOverlayWhileCapturing">Whether the overlay hides while a capture records.</param>
/// <param name="LogSensors">Whether sensor values are recorded with the frames.</param>
/// <param name="UseRunHistory">Whether captures are kept in the run history.</param>
/// <param name="HistoryRuns">How many runs make a complete history, 1 to 20.</param>
/// <param name="SecondMetric">Key of the history's second metric.</param>
/// <param name="ThirdMetric">Key of the history's third metric.</param>
/// <param name="Aggregate">Whether a complete history is aggregated into one record.</param>
/// <param name="SaveAggregationOnly">Whether, while aggregating, only the aggregated record is written.</param>
/// <param name="OutlierHandling"><c>replace</c> (an outlier is captured again) or <c>ignore</c>.</param>
/// <param name="OutlierPercentage">How far from the median a run may lie, in per cent.</param>
/// <param name="RelatedMetric">Which metric the outlier analysis compares: <c>average</c>, <c>second</c>, <c>third</c>.</param>
/// <param name="UpdateIgnoreList">Whether the list of programs that are no games is kept up to date from CapFrameX' server.</param>
/// <param name="SuggestIgnored">Whether what the user puts on that list or takes off it is suggested there, by the program's name.</param>
public sealed record CaptureSettingsDto(
    string Hotkey,
    string ResetHistoryHotkey,
    double CaptureTimeSeconds,
    double StartDelaySeconds,
    string HotkeySound,
    int HotkeySoundVolume,
    bool HideOverlayWhileCapturing,
    bool LogSensors,
    bool UseRunHistory,
    int HistoryRuns,
    string SecondMetric,
    string ThirdMetric,
    bool Aggregate,
    bool SaveAggregationOnly,
    string OutlierHandling,
    int OutlierPercentage,
    string RelatedMetric,
    bool UpdateIgnoreList = true,
    bool SuggestIgnored = false);

/// <summary>Changes to the capture settings; a field left out is left alone.</summary>
public sealed record CaptureSettingsPatch(
    string? Hotkey = null,
    string? ResetHistoryHotkey = null,
    double? CaptureTimeSeconds = null,
    double? StartDelaySeconds = null,
    string? HotkeySound = null,
    int? HotkeySoundVolume = null,
    bool? HideOverlayWhileCapturing = null,
    bool? LogSensors = null,
    bool? UseRunHistory = null,
    int? HistoryRuns = null,
    string? SecondMetric = null,
    string? ThirdMetric = null,
    bool? Aggregate = null,
    bool? SaveAggregationOnly = null,
    string? OutlierHandling = null,
    int? OutlierPercentage = null,
    string? RelatedMetric = null,
    bool? UpdateIgnoreList = null,
    bool? SuggestIgnored = null);

/// <summary>The values the settings take.</summary>
public static class CaptureSettingValues
{
    /// <summary>Hotkey sound modes.</summary>
    public static IReadOnlyList<string> HotkeySounds { get; } = ["none", "sound", "voice"];

    /// <summary>What happens to an outlier.</summary>
    public static IReadOnlyList<string> OutlierHandlings { get; } = ["replace", "ignore"];

    /// <summary>Which metric the outlier analysis compares.</summary>
    public static IReadOnlyList<string> RelatedMetrics { get; } = ["average", "second", "third"];
}
