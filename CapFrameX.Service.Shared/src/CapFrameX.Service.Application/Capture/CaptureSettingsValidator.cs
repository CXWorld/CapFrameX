using CapFrameX.Service.Analysis;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// Checks changes to the capture section and describes it, for the shared settings store.
/// </summary>
/// <remarks>
/// Its own type so the shared validator gains one call rather than the capture rules. The limits
/// keep values out that would break a capture quietly: a negative delay, a run history of no runs,
/// a gesture nobody can press.
/// </remarks>
public static class CaptureSettingsValidator
{
    /// <summary>Longest capture time, an hour; 1.x accepted any number.</summary>
    public const double MaximumCaptureTimeSeconds = 3600d;

    /// <summary>Longest start delay.</summary>
    public const double MaximumStartDelaySeconds = 600d;

    /// <summary>Most runs a history holds.</summary>
    public const int MaximumHistoryRuns = 20;

    /// <summary>Applies a patch to a copy of the section, collecting every fault.</summary>
    /// <param name="patch">What to change.</param>
    /// <param name="result">The copy to change.</param>
    /// <param name="errors">Where the faults go.</param>
    public static void Apply(CaptureSettingsPatch patch, PersistedCaptureSettings result, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(errors);

        if (patch.Hotkey is { } hotkey)
        {
            if (HotkeyGesture.TryNormalize(hotkey, out var normalized))
            {
                result.Hotkey = normalized;
            }
            else
            {
                errors.Add($"'{hotkey}' is not a hotkey. Name a key, with Ctrl, Alt or Shift in front if wanted: F11, Ctrl+F11.");
            }
        }

        if (patch.ResetHistoryHotkey is { } reset)
        {
            if (HotkeyGesture.TryNormalize(reset, out var normalized))
            {
                result.ResetHistoryHotkey = normalized;
            }
            else
            {
                errors.Add($"'{reset}' is not a hotkey.");
            }
        }

        if (patch.CaptureTimeSeconds is { } time)
        {
            if (!double.IsFinite(time) || time < 0 || time > MaximumCaptureTimeSeconds)
            {
                errors.Add($"captureTimeSeconds has to be between 0 (until stopped) and {MaximumCaptureTimeSeconds}.");
            }
            else
            {
                result.CaptureTimeSeconds = time;
            }
        }

        if (patch.StartDelaySeconds is { } delay)
        {
            if (!double.IsFinite(delay) || delay < 0 || delay > MaximumStartDelaySeconds)
            {
                errors.Add($"startDelaySeconds has to be between 0 and {MaximumStartDelaySeconds}.");
            }
            else
            {
                result.StartDelaySeconds = delay;
            }
        }

        if (patch.HotkeySound is { } sound)
        {
            Choose(sound, CaptureSettingValues.HotkeySounds, "hotkeySound", value => result.HotkeySound = value, errors);
        }

        if (patch.HotkeySoundVolume is { } volume)
        {
            if (volume is < 0 or > 100)
            {
                errors.Add("hotkeySoundVolume has to be between 0 and 100.");
            }
            else
            {
                result.HotkeySoundVolume = volume;
            }
        }

        if (patch.HideOverlayWhileCapturing is { } hide)
        {
            result.HideOverlayWhileCapturing = hide;
        }

        if (patch.LogSensors is { } log)
        {
            result.LogSensors = log;
        }

        if (patch.UseRunHistory is { } useHistory)
        {
            result.UseRunHistory = useHistory;
        }

        if (patch.HistoryRuns is { } runs)
        {
            if (runs is < 1 or > MaximumHistoryRuns)
            {
                errors.Add($"historyRuns has to be between 1 and {MaximumHistoryRuns}.");
            }
            else
            {
                result.HistoryRuns = runs;
            }
        }

        if (patch.SecondMetric is { } second)
        {
            Metric(second, "secondMetric", value => result.SecondMetric = value, errors);
        }

        if (patch.ThirdMetric is { } third)
        {
            Metric(third, "thirdMetric", value => result.ThirdMetric = value, errors);
        }

        if (patch.Aggregate is { } aggregate)
        {
            result.Aggregate = aggregate;
        }

        if (patch.SaveAggregationOnly is { } aggregationOnly)
        {
            result.SaveAggregationOnly = aggregationOnly;
        }

        if (patch.OutlierHandling is { } handling)
        {
            Choose(handling, CaptureSettingValues.OutlierHandlings, "outlierHandling", value => result.OutlierHandling = value, errors);
        }

        if (patch.OutlierPercentage is { } percentage)
        {
            if (percentage is < 1 or > 100)
            {
                errors.Add("outlierPercentage has to be between 1 and 100.");
            }
            else
            {
                result.OutlierPercentage = percentage;
            }
        }

        if (patch.RelatedMetric is { } related)
        {
            Choose(related, CaptureSettingValues.RelatedMetrics, "relatedMetric", value => result.RelatedMetric = value, errors);
        }

        result.UpdateIgnoreList = patch.UpdateIgnoreList ?? result.UpdateIgnoreList;
        result.SuggestIgnored = patch.SuggestIgnored ?? result.SuggestIgnored;
    }

    /// <summary>The section as the API shows it.</summary>
    /// <param name="settings">The section, or <c>null</c> from a file that has none.</param>
    public static CaptureSettingsDto Describe(PersistedCaptureSettings? settings)
    {
        settings ??= new PersistedCaptureSettings();

        return new CaptureSettingsDto(
            settings.Hotkey,
            settings.ResetHistoryHotkey,
            settings.CaptureTimeSeconds,
            settings.StartDelaySeconds,
            settings.HotkeySound,
            settings.HotkeySoundVolume,
            settings.HideOverlayWhileCapturing,
            settings.LogSensors,
            settings.UseRunHistory,
            settings.HistoryRuns,
            settings.SecondMetric,
            settings.ThirdMetric,
            settings.Aggregate,
            settings.SaveAggregationOnly,
            settings.OutlierHandling,
            settings.OutlierPercentage,
            settings.RelatedMetric,
            settings.UpdateIgnoreList,
            settings.SuggestIgnored);
    }

    private static void Choose(string value, IReadOnlyList<string> allowed, string field, Action<string> assign, List<string> errors)
    {
        var match = allowed.FirstOrDefault(candidate => string.Equals(candidate, value.Trim(), StringComparison.OrdinalIgnoreCase));

        if (match is null)
        {
            errors.Add($"'{value}' is not a value of {field}. Known values: {string.Join(", ", allowed)}.");
        }
        else
        {
            assign(match);
        }
    }

    private static void Metric(string value, string field, Action<string> assign, List<string> errors)
    {
        if (string.Equals(value.Trim(), RunHistoryMetrics.None, StringComparison.OrdinalIgnoreCase))
        {
            assign(RunHistoryMetrics.None);
        }
        else if (MetricCatalog.TryParse(value, out var metric) && MetricCatalog.Source(metric) == MetricSource.Frametimes)
        {
            assign(MetricCatalog.Key(metric));
        }
        else
        {
            errors.Add($"'{value}' is not a metric for {field}. Known metrics: none, "
                + string.Join(", ", MetricCatalog.Supported.Where(m => MetricCatalog.Source(m) == MetricSource.Frametimes).Select(MetricCatalog.Key)) + ".");
        }
    }
}
