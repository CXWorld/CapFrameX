using CapFrameX.Service.Contracts.Comparison;

namespace CapFrameX.Service.Application.Comparison;

/// <summary>
/// The comparison section of the settings file: the saved set that was open last.
/// </summary>
/// <remarks>
/// A section of its own inside the settings file, as the window's is, so what it holds, checks and
/// copies stays in one file. A file without the section remembers no set.
/// </remarks>
public sealed class PersistedComparisonSettings
{
    /// <summary>The saved set that was open last, or <c>null</c>.</summary>
    public Guid? LastSetId { get; set; }

    /// <summary>A copy, so a rejected patch leaves the live settings untouched.</summary>
    public PersistedComparisonSettings Copy() => new() { LastSetId = LastSetId };

    /// <summary>The section as the API reports it.</summary>
    public ComparisonSettingsDto Describe() => new(LastSetId);

    /// <summary>Checks a patch of the section and applies it to <paramref name="result"/>.</summary>
    /// <param name="patch">What to change.</param>
    /// <param name="result">The copy the whole patch is applied to.</param>
    /// <param name="errors">Where everything wrong with the patch is collected.</param>
    public static void Apply(ComparisonSettingsPatch patch, PersistedComparisonSettings result, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(errors);

        if (patch.ForgetLastSet == true)
        {
            result.LastSetId = null;
        }

        if (patch.LastSetId is not { } id)
        {
            return;
        }

        // Whether the set exists is not asked here: the settings are checked without the database,
        // and a set can be deleted the moment after. The empty identity names no set at all.
        if (id == Guid.Empty)
        {
            errors.Add("comparison.lastSetId has to name a set; send forgetLastSet to remember none.");
        }
        else
        {
            result.LastSetId = id;
        }
    }
}
