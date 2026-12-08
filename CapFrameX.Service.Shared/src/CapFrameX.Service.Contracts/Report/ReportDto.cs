namespace CapFrameX.Service.Contracts.Report;

/// <summary>What a report is asked for.</summary>
/// <param name="Ids">The records, one row each, in the order the rows should have.</param>
/// <param name="UsePmdValues">
/// Whether CPU and GPU power, and the frames per watt made of them, come from a power measurement
/// device (PMD) the capture recorded instead of the sensors; <c>null</c> follows the settings.
/// </param>
public sealed record ReportRequest(IReadOnlyList<Guid> Ids, bool? UsePmdValues = null);

/// <summary>One column a report can show.</summary>
/// <param name="Key">The stable identifier the settings and the rows refer to.</param>
/// <param name="Name">What a heading says, in the vocabulary of the 2.0 views ("1% low").</param>
/// <param name="Label">
/// What CapFrameX 1.x calls the column when it copies the table ("1% low average FPS"), so a
/// spreadsheet made from either reads the same.
/// </param>
/// <param name="Group">One of <see cref="ReportColumnGroups"/>.</param>
/// <param name="Kind">One of <see cref="ReportColumnKinds"/>: how the view formats and sorts it.</param>
/// <param name="Unit">The unit of its values, or <c>null</c> for none.</param>
/// <param name="Digits">The decimal places its values are rounded to, for a number.</param>
/// <param name="Description">What it means, for a heading's tool tip.</param>
public sealed record ReportColumnDto(
    string Key,
    string Name,
    string Label,
    string Group,
    string Kind,
    string? Unit,
    int? Digits,
    string Description);

/// <summary>One row of a report: one record.</summary>
/// <param name="Id">The record.</param>
/// <param name="Values">
/// The row's value per column key: a string for text, an ISO 8601 time stamp for a date or a time,
/// a number for a number. A column the capture cannot fill is missing or <c>null</c>, never zero.
/// </param>
/// <param name="Error">Why the capture could not be read; the row then holds its description only.</param>
public sealed record ReportRowDto(Guid Id, IReadOnlyDictionary<string, object?> Values, string? Error = null);

/// <summary>A report: the columns, one row per record and the row of averages.</summary>
/// <param name="Columns">Every column a report can show, in the order the settings start from.</param>
/// <param name="Rows">One row per record asked for, in the order asked for.</param>
/// <param name="Average">
/// CapFrameX 1.x's row of averages over the rows that could be read: every number column averaged
/// and rounded to one place; a column a row cannot fill has no average. <c>null</c> with fewer than
/// two such rows, as in 1.x.
/// </param>
public sealed record ReportResponse(
    IReadOnlyList<ReportColumnDto> Columns,
    IReadOnlyList<ReportRowDto> Rows,
    IReadOnlyDictionary<string, object?>? Average);

/// <summary>How a column's values are written and compared.</summary>
public static class ReportColumnKinds
{
    /// <summary>Text, compared as text.</summary>
    public const string Text = "text";

    /// <summary>The day of an ISO 8601 time stamp.</summary>
    public const string Date = "date";

    /// <summary>The time of day of an ISO 8601 time stamp.</summary>
    public const string Time = "time";

    /// <summary>A count.</summary>
    public const string Integer = "integer";

    /// <summary>A measured number, which the row of averages averages.</summary>
    public const string Number = "number";
}

/// <summary>The groups the column picker shows.</summary>
public static class ReportColumnGroups
{
    /// <summary>What describes the capture: when, how long, on what, the comment.</summary>
    public const string Capture = "capture";

    /// <summary>The frame rate statistics.</summary>
    public const string FrameRate = "frameRate";

    /// <summary>Animation error, latency and GPU-busy time.</summary>
    public const string FrameTiming = "frameTiming";

    /// <summary>Power and frames per watt.</summary>
    public const string Power = "power";

    /// <summary>What the other sensors read during the capture.</summary>
    public const string Sensors = "sensors";
}
