using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Settings;

namespace CapFrameX.Service.Application.Telemetry;

/// <summary>Checks the sensor part of a settings patch and applies it to the settings it would produce.</summary>
public static class SensorSettingsRules
{
    /// <summary>
    /// The most sensor ids the selection keeps. Far above any machine's catalogue, low enough that
    /// a client cannot make the settings file grow without end.
    /// </summary>
    public const int MaximumSelectionEntries = 10_000;

    /// <summary>Applies the patch to <paramref name="result"/>, or records why it cannot be.</summary>
    /// <param name="patch">What to change.</param>
    /// <param name="result">The settings the whole patch would produce, changed in place.</param>
    /// <param name="errors">Where faults go.</param>
    public static void Apply(SensorSettingsPatch patch, PersistedSettings result, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(errors);

        if (patch.PollingIntervalMs is { } interval)
        {
            // Faster than this the reads of some sensors take longer than the interval, and the
            // drivers they go through are shared with the game being measured.
            if (interval < SensorHub.MinimumPollingIntervalMs || interval > SensorHub.MaximumPollingIntervalMs)
            {
                errors.Add(
                    $"sensors.pollingIntervalMs has to be between {SensorHub.MinimumPollingIntervalMs} "
                    + $"and {SensorHub.MaximumPollingIntervalMs} milliseconds.");
            }
            else
            {
                result.SensorPollingIntervalMs = interval;
            }
        }

        if (patch.ResetLogged == true)
        {
            result.SensorLogging.Clear();
        }

        if (patch.Logged is { } logged)
        {
            if (logged.Keys.Any(string.IsNullOrWhiteSpace))
            {
                errors.Add("sensors.logged names a sensor without an id.");

                return;
            }

            foreach (var (id, isLogged) in logged)
            {
                result.SensorLogging[id] = isLogged;
            }

            if (result.SensorLogging.Count > MaximumSelectionEntries)
            {
                errors.Add($"sensors.logged can hold at most {MaximumSelectionEntries} sensors.");
            }
        }
    }

    /// <summary>The sensor settings as the API describes them.</summary>
    /// <param name="settings">The settings as they sit in the file.</param>
    public static SensorSettingsDto Describe(PersistedSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return new SensorSettingsDto(
            Math.Clamp(settings.SensorPollingIntervalMs, SensorHub.MinimumPollingIntervalMs, SensorHub.MaximumPollingIntervalMs),
            new Dictionary<string, bool>(settings.SensorLogging, StringComparer.Ordinal));
    }
}
