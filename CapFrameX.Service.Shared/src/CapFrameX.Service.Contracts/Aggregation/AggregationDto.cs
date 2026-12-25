using CapFrameX.Service.Contracts.Records;

namespace CapFrameX.Service.Contracts.Aggregation;

/// <summary>Which captures to aggregate, and how.</summary>
/// <remarks>
/// An option left out is the one in the settings (<see cref="AggregationSettingsDto"/>), so a client
/// that shows the settings need not repeat them, and one that tries another value need not change
/// them first.
/// </remarks>
/// <param name="RecordIds">The records, each one a run, in the order the user chose them. The first decides the game.</param>
/// <param name="SecondMetric">Key of the second metric, or "none".</param>
/// <param name="ThirdMetric">Key of the third metric, or "none".</param>
/// <param name="RelatedMetric">Which metric the outlier analysis compares: "average", "second" or "third".</param>
/// <param name="OutlierPercentage">How far from the median a run may lie, in per cent.</param>
/// <param name="IncludeOutliers">
/// Saving only: whether the outliers are written into the new record as well. 1.x offers both
/// where the runs hold some outliers but not only outliers; otherwise every run that counts is
/// written, whatever this says.
/// </param>
public sealed record AggregationRequest(
    IReadOnlyList<Guid> RecordIds,
    string? SecondMetric = null,
    string? ThirdMetric = null,
    string? RelatedMetric = null,
    int? OutlierPercentage = null,
    bool IncludeOutliers = false);

/// <summary>
/// What aggregating the chosen captures would give, without writing anything.
/// </summary>
/// <param name="GameName">The game of the captures that count: the first capture's.</param>
/// <param name="ProcessName">The executable the captures that count were recorded from.</param>
/// <param name="Options">The options every number was computed with.</param>
/// <param name="Runs">Every chosen capture, in the order asked, with what it counts for.</param>
/// <param name="Median">The median of the related metric over the runs that count; null below two.</param>
/// <param name="Counted">How many runs count.</param>
/// <param name="Outliers">How many of them are outliers.</param>
/// <param name="CanAggregate">Whether the runs can be aggregated and saved.</param>
/// <param name="Reason">Why not, in words, when <paramref name="CanAggregate"/> is false.</param>
/// <param name="Result">The result over every run that counts, outliers included.</param>
/// <param name="WithoutOutliers">
/// The result without the outliers, where 1.x offers that choice: some runs are outliers, not all
/// of them. Null otherwise.
/// </param>
public sealed record AggregationPreviewDto(
    string? GameName,
    string? ProcessName,
    AggregationSettingsDto Options,
    IReadOnlyList<AggregationRunDto> Runs,
    double? Median,
    int Counted,
    int Outliers,
    bool CanAggregate,
    string? Reason,
    AggregationResultDto? Result,
    AggregationResultDto? WithoutOutliers);

/// <summary>One chosen capture as a run of the aggregation.</summary>
/// <param name="RecordId">The record.</param>
/// <param name="Record">The record as the library lists it; null when it is not indexed.</param>
/// <param name="Average">The average frame rate over all its frames; null when it does not count.</param>
/// <param name="Second">The second metric; null when it does not count or cannot be computed.</param>
/// <param name="Third">The third metric; null when it does not count or cannot be computed.</param>
/// <param name="Deviation">How far its related metric lies from the median, in per cent with the sign.</param>
/// <param name="Outlier">Whether the outlier analysis flags it.</param>
/// <param name="LeftOut">Why it does not count, in words; null when it counts.</param>
public sealed record AggregationRunDto(
    Guid RecordId,
    RecordSummaryDto? Record,
    double? Average,
    double? Second,
    double? Third,
    double? Deviation,
    bool Outlier,
    string? LeftOut);

/// <summary>The metrics over the frames of several runs taken together.</summary>
/// <param name="Average">The average frame rate.</param>
/// <param name="Second">The second metric; null where it cannot be computed or is "none".</param>
/// <param name="Third">The third metric; null where it cannot be computed or is "none".</param>
/// <param name="Runs">How many runs - captures - went in.</param>
/// <param name="Frames">How many frames.</param>
/// <param name="DurationSeconds">How long they last together.</param>
public sealed record AggregationResultDto(
    double Average,
    double? Second,
    double? Third,
    int Runs,
    int Frames,
    double DurationSeconds);

/// <summary>What saving the aggregate did.</summary>
/// <param name="Record">The new record as the library lists it; null when it is a file the index has not taken up yet.</param>
/// <param name="Result">The metrics of what was written.</param>
/// <param name="IncludesOutliers">Whether outliers were written into it.</param>
/// <param name="FileName">The file in the capture folder it was written to, because the database did not take it; else null.</param>
/// <param name="Problem">Why it did not, in a sentence for the user.</param>
public sealed record AggregationSavedDto(
    RecordSummaryDto? Record,
    AggregationResultDto Result,
    bool IncludesOutliers,
    string? FileName = null,
    string? Problem = null);
