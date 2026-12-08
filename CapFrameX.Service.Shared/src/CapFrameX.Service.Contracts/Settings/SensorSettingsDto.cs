namespace CapFrameX.Service.Contracts.Settings;

/// <summary>What the user has set about sensors.</summary>
/// <remarks>
/// The selection is kept as the user's changes to the defaults, not as the full list of logged
/// sensors: a new graphics card brings sensors nobody has chosen yet, and those then follow the
/// defaults instead of being left out because a list written for the old card did not name them.
/// </remarks>
/// <param name="PollingIntervalMs">How often the sensors are read while something needs them.</param>
/// <param name="Logged">
/// Sensors whose logging the user switched away from the default, by sensor id: <c>true</c> logs a
/// sensor that is off by default, <c>false</c> leaves out one that is on.
/// </param>
public sealed record SensorSettingsDto(int PollingIntervalMs, IReadOnlyDictionary<string, bool> Logged);

/// <summary>Changes to the sensor settings; a field left out is left alone.</summary>
/// <param name="PollingIntervalMs">How often the sensors are read.</param>
/// <param name="Logged">
/// Sensors to log (<c>true</c>) or to leave out (<c>false</c>), by id. Merged into what is set; a
/// sensor the patch does not name keeps its state.
/// </param>
/// <param name="ResetLogged">
/// Forgets every change to the selection before <paramref name="Logged"/> is applied, so every
/// sensor follows the defaults again.
/// </param>
public sealed record SensorSettingsPatch(
    int? PollingIntervalMs = null,
    IReadOnlyDictionary<string, bool>? Logged = null,
    bool? ResetLogged = null);
