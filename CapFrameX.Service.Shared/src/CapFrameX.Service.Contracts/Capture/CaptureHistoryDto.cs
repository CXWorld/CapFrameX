namespace CapFrameX.Service.Contracts.Capture;

/// <summary>One run of the history.</summary>
/// <param name="Index">Its place in the history, 1-based.</param>
/// <param name="CapturedAt">When it was recorded.</param>
/// <param name="ProcessName">What it recorded.</param>
/// <param name="DurationSeconds">How long it is.</param>
/// <param name="FrameCount">How many frames it holds.</param>
/// <param name="Average">Average frame rate.</param>
/// <param name="Second">The history's second metric, for example P1.</param>
/// <param name="Third">The history's third metric, for example P0.2.</param>
/// <param name="DeviationPercent">
/// How far the related metric lies from the median of all runs, in per cent; <c>null</c> with
/// fewer than two runs. A run is an outlier exactly when this exceeds the outlier percentage.
/// </param>
/// <param name="Outlier">Whether the outlier analysis flagged it.</param>
/// <param name="FileName">The file in the capture folder it was written to, because the database did not take it; else <c>null</c>.</param>
public sealed record CaptureRunDto(
    int Index,
    DateTimeOffset CapturedAt,
    string ProcessName,
    double DurationSeconds,
    int FrameCount,
    double Average,
    double Second,
    double Third,
    double? DeviationPercent,
    bool Outlier,
    string? FileName);

/// <summary>Average, second and third metric over several runs together.</summary>
/// <param name="Average">Average frame rate over all their frames.</param>
/// <param name="Second">The second metric over all their frames.</param>
/// <param name="Third">The third metric over all their frames.</param>
/// <param name="Runs">How many runs it covers.</param>
public sealed record CaptureResultDto(double Average, double Second, double Third, int Runs);

/// <summary>
/// The run history of a benchmark session: the runs so far, their outliers and the result.
/// </summary>
/// <param name="Enabled">Whether captures are kept in the history.</param>
/// <param name="Slots">How many runs make a complete history.</param>
/// <param name="SecondMetric">Key of the second metric, for example <c>p1</c>.</param>
/// <param name="ThirdMetric">Key of the third metric, for example <c>p0dot2</c>.</param>
/// <param name="RelatedMetric">Which of the three the outlier analysis compares: <c>average</c>, <c>second</c> or <c>third</c>.</param>
/// <param name="OutlierPercentage">How far from the median a run may lie before it is an outlier.</param>
/// <param name="Aggregate">Whether a complete history is aggregated into one record.</param>
/// <param name="Runs">The runs, oldest first.</param>
/// <param name="ResultSoFar">The completed runs taken together, outliers left out; <c>null</c> without runs.</param>
/// <param name="Aggregated">The aggregated result, once a complete history passed the outlier analysis.</param>
/// <param name="AggregatedFileName">The same for the aggregation.</param>
public sealed record CaptureHistoryDto(
    bool Enabled,
    int Slots,
    string SecondMetric,
    string ThirdMetric,
    string RelatedMetric,
    int OutlierPercentage,
    bool Aggregate,
    IReadOnlyList<CaptureRunDto> Runs,
    CaptureResultDto? ResultSoFar,
    CaptureResultDto? Aggregated,
    string? AggregatedFileName);
