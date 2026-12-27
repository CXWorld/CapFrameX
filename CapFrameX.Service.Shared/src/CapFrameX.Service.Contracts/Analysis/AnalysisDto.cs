namespace CapFrameX.Service.Contracts.Analysis;

/// <summary>One point of a curve.</summary>
/// <param name="X">Horizontal value; what it means depends on the curve.</param>
/// <param name="Y">Vertical value.</param>
public readonly record struct PointDto(double X, double Y);

/// <summary>One number the analysis view shows on a tile.</summary>
/// <param name="Key">Stable identifier, which is what a saved tile layout refers to.</param>
/// <param name="Label">Short label as CapFrameX has always written it.</param>
/// <param name="Value">The value, or <c>null</c> where the capture does not allow it.</param>
/// <param name="Unit">Unit of the value.</param>
/// <param name="Milliseconds">
/// The same statistic over frame times, as CapFrameX 1.x computes it when its statistics are shown
/// in milliseconds - the frame time P5 under the frame rate P95, the average of the slowest
/// percent under the 1% low. Not simply 1000 over <paramref name="Value"/>: a percentile of the
/// reciprocals is not the reciprocal of the percentile.
/// </param>
/// <param name="MillisecondsLabel">What 1.x calls that frame time statistic ("P5", "1% High Average").</param>
/// <param name="Name">
/// What the analysis view writes on a tile ("1% low", "Adaptive std. dev."): the vocabulary of the
/// 2.0 mockups, where <paramref name="Label"/> keeps 1.x's abbreviations ("1% Low Avg").
/// </param>
public sealed record MetricDto(
    string Key,
    string Label,
    double? Value,
    string Unit,
    double? Milliseconds = null,
    string? MillisecondsLabel = null,
    string? Name = null);

/// <summary>A metric the service can compute, for a picker.</summary>
/// <param name="Key">Stable identifier, as an analysis request names it.</param>
/// <param name="Label">Short label as CapFrameX has always written it.</param>
/// <param name="Source">
/// What it is computed from: <c>frametimes</c>, or <c>gpuActive</c> for the metrics that need the
/// GPU-busy column, which not every capture has.
/// </param>
/// <param name="Name">What a tile calls it, as <see cref="MetricDto.Name"/>.</param>
/// <param name="Description">What it is, spelled out ("1% low average").</param>
public sealed record MetricInfoDto(string Key, string Label, string Source, string Name, string Description);

/// <summary>Where a single frame took far longer than its neighbours.</summary>
/// <param name="TimeSeconds">When it happened, measured from the start of the capture.</param>
/// <param name="Milliseconds">How long that frame took.</param>
public sealed record SpikeDto(double TimeSeconds, double Milliseconds);

/// <summary>
/// How evenly the frames arrived, as a split of the captured time.
/// </summary>
/// <param name="SmoothPercent">Time that was neither stuttering nor below the low-FPS threshold.</param>
/// <param name="StutterPercent">Time in frames far above their local average.</param>
/// <param name="LowFpsPercent">Time in frames that were slow without being stutter.</param>
/// <param name="SpikeCount">How many frames count as stutter.</param>
/// <param name="WorstSpike">The longest of them, or <c>null</c> when there is none.</param>
/// <param name="SmoothSeconds">The smooth share as time: seconds of the analysed frames.</param>
/// <param name="StutterSeconds">The stuttering share as time.</param>
/// <param name="LowFpsSeconds">The low-FPS share as time.</param>
public sealed record FramePacingDto(
    double SmoothPercent,
    double StutterPercent,
    double LowFpsPercent,
    int SpikeCount,
    SpikeDto? WorstSpike,
    double SmoothSeconds = 0,
    double StutterSeconds = 0,
    double LowFpsSeconds = 0);

/// <summary>What the frames spent their time on, beside the latency.</summary>
/// <param name="GpuBusyMs">Mean GPU-busy time, or <c>null</c> where the capture has no such column.</param>
/// <param name="AnimationErrorMs">
/// Mean absolute animation error, or <c>null</c> where the capture has no such column.
/// </param>
public sealed record FrameTimingsDto(double? GpuBusyMs, double? AnimationErrorMs);

/// <summary>
/// CapFrameX 1.x's input lag estimate, averaged over the analysed frames.
/// </summary>
/// <remarks>
/// What 1.x's synchronization view computes from present and display times, without the offset
/// its users type in for the input device and the system: that part is not measured, and a number
/// that includes it would look measured.
/// </remarks>
/// <param name="ExpectedMs">The middle of the two bounds.</param>
/// <param name="LowerBoundMs">The time from the present call until the frame was displayed.</param>
/// <param name="UpperBoundMs">From the previous displayed frame's present call until this one was displayed.</param>
public sealed record InputLagDto(double ExpectedMs, double LowerBoundMs, double UpperBoundMs);

/// <summary>
/// How many of the frames took a given amount longer or shorter than the frame before them: one of
/// CapFrameX 1.x's five variance groups.
/// </summary>
/// <param name="FromMs">The smallest difference in the group, in milliseconds.</param>
/// <param name="ToMs">Where the next group begins; <c>null</c> for the last one, which has no end.</param>
/// <param name="Percent">Its share of all differences, to a hundredth of a percent as 1.x rounds it.</param>
public sealed record VarianceShareDto(double FromMs, double? ToMs, double Percent);

/// <summary>Input-to-display latency, where the capture recorded it.</summary>
/// <param name="AverageMs">Mean latency.</param>
/// <param name="P99Ms">99th percentile.</param>
public sealed record PcLatencyDto(double AverageMs, double P99Ms);

/// <summary>The stretch of the capture an analysis covers.</summary>
/// <param name="StartSeconds">Where it begins.</param>
/// <param name="EndSeconds">Where it ends.</param>
/// <param name="FrameCount">Frames inside it, after outlier removal.</param>
/// <param name="Run">Index of the single run analysed, or <c>null</c> for all of them.</param>
public sealed record AnalysisWindowDto(double StartSeconds, double EndSeconds, int FrameCount, int? Run);

/// <summary>What the analysis was told to assume.</summary>
/// <param name="StutteringFactor">How far above its local average a frame counts as stutter.</param>
/// <param name="StutteringThreshold">Frame rate below which a frame counts as low FPS.</param>
/// <param name="OutlierMethod">How outliers were removed, if at all.</param>
/// <param name="AdaptiveStdWindowMs">
/// The time window of the moving average the adaptive standard deviation is measured against.
/// </param>
public sealed record AnalysisThresholdsDto(
    double StutteringFactor,
    double StutteringThreshold,
    string OutlierMethod,
    int AdaptiveStdWindowMs = 0);

/// <summary>One capture analysed.</summary>
/// <param name="Metrics">The numbers the tiles show, in the order they were asked for.</param>
/// <param name="FramePacing">How evenly the frames arrived.</param>
/// <param name="PcLatency">Latency, or <c>null</c> where the capture does not carry it.</param>
/// <param name="LShape">Frame rate against percentile, the curve CapFrameX calls the L-shape.</param>
/// <param name="Distribution">
/// How the frame times are distributed: the line through the bins, which lies on zero across a gap no frame falls into.
/// </param>
/// <param name="Window">What stretch of the capture this covers.</param>
/// <param name="Thresholds">What it was told to assume.</param>
/// <param name="Percentiles">
/// The percentile bars, from P99 down to the 0.1% low, each with its frame time statistic; only
/// when the request asked for the details.
/// </param>
/// <param name="Timings">GPU-busy and animation error averages; only with the details.</param>
/// <param name="InputLag">
/// 1.x's input lag estimate, or <c>null</c> where the capture lacks the present and display times
/// it is computed from; only with the details.
/// </param>
/// <param name="Variances">
/// How far the frame times lie from the one before them, as 1.x's five groups from the smallest
/// differences to the largest, or <c>null</c> where no run has two frames to compare; only with
/// the details.
/// </param>
public sealed record AnalysisDto(
    IReadOnlyList<MetricDto> Metrics,
    FramePacingDto FramePacing,
    PcLatencyDto? PcLatency,
    IReadOnlyList<PointDto> LShape,
    IReadOnlyList<PointDto> Distribution,
    AnalysisWindowDto Window,
    AnalysisThresholdsDto Thresholds,
    IReadOnlyList<MetricDto>? Percentiles = null,
    FrameTimingsDto? Timings = null,
    InputLagDto? InputLag = null,
    IReadOnlyList<VarianceShareDto>? Variances = null);
