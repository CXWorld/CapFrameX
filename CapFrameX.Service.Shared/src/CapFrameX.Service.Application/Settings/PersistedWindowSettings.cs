using CapFrameX.Service.Contracts.Settings;

namespace CapFrameX.Service.Application.Settings;

/// <summary>
/// The window section of the settings file: the app mode, and whether the window opens where it was left.
/// </summary>
/// <remarks>
/// A section of its own inside <see cref="PersistedSettings"/> rather than more flat properties, so
/// what it holds, checks and copies stays in one file. A file without the section, or with a
/// section that names no mode, keeps the default: the full window.
/// </remarks>
public sealed class PersistedWindowSettings
{
    /// <summary>The app mode the window was last switched to.</summary>
    public string Mode { get; set; } = AppModes.Full;

    /// <summary>Whether the window opens where the user left it; a file that does not say so keeps the default.</summary>
    public bool RememberPlacement { get; set; } = true;

    /// <summary>A copy, so a rejected patch leaves the live settings untouched.</summary>
    public PersistedWindowSettings Copy() => new() { Mode = Mode, RememberPlacement = RememberPlacement };

    /// <summary>The section as the API reports it.</summary>
    public WindowSettingsDto Describe() => new(string.IsNullOrWhiteSpace(Mode) ? AppModes.Full : Mode, RememberPlacement);

    /// <summary>Checks a patch of the section and applies it to <paramref name="result"/>.</summary>
    /// <param name="patch">What to change.</param>
    /// <param name="result">The copy the whole patch is applied to.</param>
    /// <param name="errors">Where everything wrong with the patch is collected.</param>
    public static void Apply(WindowSettingsPatch patch, PersistedWindowSettings result, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(errors);

        result.RememberPlacement = patch.RememberPlacement ?? result.RememberPlacement;

        if (patch.Mode is not { } mode)
        {
            return;
        }

        // A mode the frontend has no profile for would open a window it cannot lay out.
        var known = AppModes.All.FirstOrDefault(candidate => string.Equals(candidate, mode, StringComparison.OrdinalIgnoreCase));

        if (known is null)
        {
            errors.Add($"'{mode}' is not an app mode. Known modes: {string.Join(", ", AppModes.All)}.");
        }
        else
        {
            result.Mode = known;
        }
    }
}
