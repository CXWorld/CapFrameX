using CapFrameX.Service.Contracts.Records;

namespace CapFrameX.Service.Contracts.Comparison;

/// <summary>
/// How the comparison view showed a set: what it takes to open the set as it was saved.
/// </summary>
/// <remarks>
/// The view's arrangement, not numbers: the numbers are worked out again from the records whenever
/// the set is opened. Every field may be left out, and the view then shows its default.
/// </remarks>
/// <param name="Metrics">The metrics of the bars, first to third, as the analysis' keys.</param>
/// <param name="LabelFirst">What names each capture first ("comment", "datetime", "gpu", ...).</param>
/// <param name="LabelSecond">What names it second, or "none".</param>
/// <param name="Sort">The order of the bars and the table.</param>
/// <param name="Descending">Whether that order runs highest first.</param>
/// <param name="Grouped">Whether the captures of one game stay together.</param>
/// <param name="Baseline">The record the others are measured against.</param>
/// <param name="Tab">The tab that was open.</param>
/// <param name="RangeStart">Where the range every capture is cut to starts, in seconds.</param>
/// <param name="RangeEnd">Where it ends.</param>
/// <param name="Curve">Whether the chart over time showed frame times or frame rates.</param>
/// <param name="Samples">Whether the numbers were made of the presents or of the display changes.</param>
public sealed record ComparisonOptionsDto(
    IReadOnlyList<string>? Metrics = null,
    string? LabelFirst = null,
    string? LabelSecond = null,
    string? Sort = null,
    bool? Descending = null,
    bool? Grouped = null,
    Guid? Baseline = null,
    string? Tab = null,
    double? RangeStart = null,
    double? RangeEnd = null,
    string? Curve = null,
    string? Samples = null);

/// <summary>A saved set as the list of sets shows it.</summary>
/// <param name="Id">Identity of the set.</param>
/// <param name="Name">What the user called it.</param>
/// <param name="Description">The user's note about it.</param>
/// <param name="RecordCount">How many records it names.</param>
/// <param name="MissingCount">How many of them the library no longer has.</param>
/// <param name="Revision">Counts its saved changes.</param>
/// <param name="CreatedAt">When it was saved first.</param>
/// <param name="UpdatedAt">When it was saved last.</param>
public sealed record ComparisonSetSummaryDto(
    Guid Id,
    string Name,
    string? Description,
    int RecordCount,
    int MissingCount,
    int Revision,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>One record of a set.</summary>
/// <param name="RecordId">The record, by its identity in the library.</param>
/// <param name="Position">Its place in the set, from zero.</param>
/// <param name="Label">What the user named it in this set.</param>
/// <param name="Caption">What it was called when the set was saved.</param>
/// <param name="Record">
/// The record as the library has it now, or <c>null</c> where the library no longer has it - its
/// capture was deleted. The item stays in the set until the user takes it out.
/// </param>
public sealed record ComparisonSetItemDto(
    Guid RecordId,
    int Position,
    string? Label,
    string? Caption,
    RecordSummaryDto? Record);

/// <summary>A saved set, with its records resolved.</summary>
/// <param name="Id">Identity of the set.</param>
/// <param name="Name">What the user called it.</param>
/// <param name="Description">The user's note about it.</param>
/// <param name="Revision">Counts its saved changes; send it back to update the set.</param>
/// <param name="CreatedAt">When it was saved first.</param>
/// <param name="UpdatedAt">When it was saved last.</param>
/// <param name="Options">How the comparison view showed it.</param>
/// <param name="Items">Its records, in their order.</param>
public sealed record ComparisonSetDto(
    Guid Id,
    string Name,
    string? Description,
    int Revision,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    ComparisonOptionsDto Options,
    IReadOnlyList<ComparisonSetItemDto> Items);

/// <summary>One record of a set, as a save names it.</summary>
/// <param name="RecordId">The record.</param>
/// <param name="Label">What the user named it in this set, if anything.</param>
/// <param name="Caption">What it is called, to name it should it be deleted later.</param>
public sealed record ComparisonSetItemRequest(Guid RecordId, string? Label = null, string? Caption = null);

/// <summary>Saves a comparison as a new set.</summary>
/// <param name="Name">What to call it; unique among the sets, ignoring case.</param>
/// <param name="Items">Its records, in their order.</param>
/// <param name="Description">A note about it.</param>
/// <param name="Options">How the comparison view shows it.</param>
public sealed record CreateComparisonSetRequest(
    string Name,
    IReadOnlyList<ComparisonSetItemRequest> Items,
    string? Description = null,
    ComparisonOptionsDto? Options = null);

/// <summary>
/// Changes a set. A field left out is left alone, so renaming sends the name only and saving sends
/// the records and the options.
/// </summary>
/// <param name="Name">A new name.</param>
/// <param name="Description">A new note; an empty one clears it.</param>
/// <param name="Items">Its records, replacing the ones it had.</param>
/// <param name="Options">How the comparison view shows it, replacing what it had.</param>
/// <param name="ExpectedRevision">
/// The revision the change was made against. A set saved meanwhile - in another window - has a
/// newer one, and the change is refused rather than written over it.
/// </param>
public sealed record UpdateComparisonSetRequest(
    string? Name = null,
    string? Description = null,
    IReadOnlyList<ComparisonSetItemRequest>? Items = null,
    ComparisonOptionsDto? Options = null,
    int? ExpectedRevision = null);

/// <summary>Copies a set under another name.</summary>
/// <param name="Name">The copy's name.</param>
public sealed record DuplicateComparisonSetRequest(string Name);

/// <summary>What the <c>comparisons.changed</c> event says: which set changed, and how.</summary>
/// <param name="Id">The set.</param>
/// <param name="Change">"created", "updated" or "deleted".</param>
public sealed record ComparisonsChangedDto(Guid Id, string Change);
