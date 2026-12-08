namespace CapFrameX.Service.Contracts.Analysis;

/// <summary>
/// The curves behind the chart, column by column.
/// </summary>
/// <remarks>
/// Columnar rather than an array of points: a capture is tens of thousands of frames, and one
/// object per frame costs several times the bytes and the parsing of one number per array slot.
/// A column the capture does not carry is absent rather than full of nulls.
/// </remarks>
/// <param name="Time">Seconds from the start of the capture, one per frame.</param>
/// <param name="Frametimes">Milliseconds between presents.</param>
/// <param name="Fps">Frames per second, the reciprocal of <paramref name="Frametimes"/>.</param>
/// <param name="DisplayChange">Milliseconds between display changes; null where a frame has none.</param>
/// <param name="PcLatency">Input-to-display latency in milliseconds; null where a frame has none.</param>
/// <param name="Window">What stretch of the capture this covers.</param>
/// <param name="MovingAverage">
/// CapFrameX 1.x's moving average of the frame times, the line its frame time chart draws; a frame
/// above the stuttering factor times this value counts as stutter.
/// </param>
/// <param name="InputLag">
/// 1.x's input lag estimate per displayed frame, from present and display times; null where a
/// frame was dropped or the estimate has no frame before it to start from.
/// </param>
/// <param name="InputLagLowerBound">The estimate's lower bound: the frame's time until it was displayed.</param>
/// <param name="InputLagUpperBound">
/// Its upper bound: the time since the previous displayed frame left the present call, the frames
/// dropped in between, and this frame's own time until displayed.
/// </param>
public sealed record SeriesResponse(
    double[] Time,
    double[]? Frametimes,
    double[]? Fps,
    double?[]? DisplayChange,
    double?[]? PcLatency,
    AnalysisWindowDto Window,
    double[]? MovingAverage = null,
    double?[]? InputLag = null,
    double?[]? InputLagLowerBound = null,
    double?[]? InputLagUpperBound = null);

/// <summary>The curves a caller can ask for.</summary>
public static class SeriesKinds
{
    /// <summary>Milliseconds between presents.</summary>
    public const string Frametimes = "frametimes";

    /// <summary>Frames per second.</summary>
    public const string Fps = "fps";

    /// <summary>Milliseconds between display changes.</summary>
    public const string DisplayChange = "displaychange";

    /// <summary>Input-to-display latency.</summary>
    public const string PcLatency = "pclatency";

    /// <summary>The moving average of the frame times, which the stutter threshold is a multiple of.</summary>
    public const string MovingAverage = "movingaverage";

    /// <summary>1.x's input lag estimate with its lower and upper bound: three columns.</summary>
    public const string InputLag = "inputlag";

    /// <summary>What a caller gets without naming any.</summary>
    public static IReadOnlyList<string> Default { get; } = [Frametimes];

    /// <summary>Every kind this service can produce.</summary>
    public static IReadOnlyList<string> All { get; } = [Frametimes, Fps, DisplayChange, PcLatency, MovingAverage, InputLag];
}
