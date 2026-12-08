namespace CapFrameX.Service.Contracts.Report;

/// <summary>What the user has set about reports.</summary>
/// <param name="Columns">
/// The columns shown after the game, which is always the first, by key and in the order shown.
/// </param>
/// <param name="ShowAverageRow">Whether the row of averages is shown below the rows.</param>
/// <param name="UsePmdValues">
/// Whether CPU and GPU power come from a power measurement device (PMD) the capture recorded
/// instead of the sensors.
/// </param>
public sealed record ReportSettingsDto(IReadOnlyList<string> Columns, bool ShowAverageRow, bool UsePmdValues);

/// <summary>Changes to the report settings; a field left out is left alone.</summary>
/// <param name="Columns">The columns to show after the game, in order; replaces the list.</param>
/// <param name="ShowAverageRow">Whether the row of averages is shown.</param>
/// <param name="UsePmdValues">Whether power comes from a power measurement device.</param>
/// <param name="ResetColumns">Puts back the columns a new installation shows, in their order.</param>
public sealed record ReportSettingsPatch(
    IReadOnlyList<string>? Columns = null,
    bool? ShowAverageRow = null,
    bool? UsePmdValues = null,
    bool? ResetColumns = null);
