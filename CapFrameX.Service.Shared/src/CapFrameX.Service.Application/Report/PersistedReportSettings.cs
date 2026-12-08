using CapFrameX.Service.Contracts.Report;

namespace CapFrameX.Service.Application.Report;

/// <summary>
/// The report section of the settings file: which columns, in which order, and the two switches
/// 1.x's report has.
/// </summary>
/// <remarks>
/// A section of its own inside the settings file, so what it holds, checks and copies stays in one
/// place. The columns are stored only once the user changed them: until then the section follows
/// the defaults, so a later version that shows another column by default shows it to everybody who
/// never chose. A stored key this version does not know - written by a newer one - is skipped
/// rather than refused, so the file still loads.
/// </remarks>
public sealed class PersistedReportSettings
{
    /// <summary>The columns shown after the game, in order, or <c>null</c> for the defaults.</summary>
    public List<string>? Columns { get; set; }

    /// <summary>Whether the row of averages is shown. Off by default, as in 1.x.</summary>
    public bool ShowAverageRow { get; set; }

    /// <summary>Whether power comes from a power measurement device. Off by default, as in 1.x.</summary>
    public bool UsePmdValues { get; set; }

    /// <summary>A copy, so a rejected patch leaves the live settings untouched.</summary>
    public PersistedReportSettings Copy() => new()
    {
        Columns = Columns is null ? null : [.. Columns],
        ShowAverageRow = ShowAverageRow,
        UsePmdValues = UsePmdValues,
    };

    /// <summary>The section as the API reports it.</summary>
    public ReportSettingsDto Describe() => new(
        Columns is null
            ? ReportColumns.Default
            : [.. Columns.Where(ReportColumns.IsKnown).Distinct(StringComparer.Ordinal)],
        ShowAverageRow,
        UsePmdValues);

    /// <summary>Checks a patch of the section and applies it to <paramref name="result"/>.</summary>
    /// <param name="patch">What to change.</param>
    /// <param name="result">The copy the whole patch is applied to.</param>
    /// <param name="errors">Where everything wrong with the patch is collected.</param>
    public static void Apply(ReportSettingsPatch patch, PersistedReportSettings result, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(errors);

        if (patch.ResetColumns == true)
        {
            result.Columns = null;
        }

        if (patch.Columns is { } columns)
        {
            var unknown = columns.Where(key => !ReportColumns.IsKnown(key)).ToArray();
            var twice = columns.GroupBy(key => key, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key).ToArray();

            if (unknown.Length > 0)
            {
                // The game is no column to choose: it is always the first.
                errors.Add($"report.columns names columns a report does not have: {string.Join(", ", unknown)}.");
            }

            if (twice.Length > 0)
            {
                errors.Add($"report.columns names columns more than once: {string.Join(", ", twice)}.");
            }

            if (unknown.Length == 0 && twice.Length == 0)
            {
                result.Columns = [.. columns];
            }
        }

        if (patch.ShowAverageRow is { } showAverageRow)
        {
            result.ShowAverageRow = showAverageRow;
        }

        if (patch.UsePmdValues is { } usePmdValues)
        {
            result.UsePmdValues = usePmdValues;
        }
    }
}
