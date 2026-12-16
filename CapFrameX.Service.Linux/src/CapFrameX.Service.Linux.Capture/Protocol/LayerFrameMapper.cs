using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// Maps what the Vulkan layer reports onto the platform-neutral <see cref="FrameSample"/>.
/// </summary>
/// <remarks>
/// <para>
/// The layer stamps a frame with <c>CLOCK_MONOTONIC</c> in nanoseconds (<c>timing_get_timestamp</c>
/// in the layer's <c>timing.c</c>), the clock <see cref="TimeProvider.GetTimestamp"/> of
/// <see cref="TimeProvider.System"/> reads on Linux. The time stays on that clock, in seconds: the
/// shared capture compares it with the moment a capture was asked for, so it must not be rebased
/// onto anything.
/// </para>
/// <para>
/// The stamp is taken right before the layer hands the present to the driver, and the layer's frame
/// time is the distance to the stamp before (<c>timing_record_frame</c>). <see cref="FrameSample.TimeInSeconds"/>
/// is when the CPU started on the frame, which is when the frame before it was presented: the stamp
/// less the frame time. So a capture on Linux begins with the same frame as one on Windows, where
/// PresentMon reports the CPU start; passing the stamp on unchanged would begin it one frame early.
/// What the present call itself took is not subtracted - PresentMon counts the CPU start from the
/// end of the present before, the layer's frame time from its beginning.
/// </para>
/// <para>
/// Fields the layer leaves at zero are not measurements and become <c>null</c>, which is how the
/// frontend learns to say "this system has no display timing" instead of drawing a flat line at
/// zero.
/// </para>
/// </remarks>
public static class LayerFrameMapper
{
    private const double NanosecondsPerSecond = 1_000_000_000d;

    /// <summary>
    /// The optional metrics a layer marks as its own with the present timing flag of its hello
    /// message. The mark says that the device offers a present timing extension, not that every
    /// frame carries the values; a frame without them maps to <c>null</c>.
    /// </summary>
    /// <param name="presentTimingSupported">Whether the layer reported a present timing extension.</param>
    public static FrameMetrics MetricsFor(bool presentTimingSupported) =>
        presentTimingSupported
            ? FrameMetrics.DisplayChange | FrameMetrics.RenderComplete | FrameMetrics.UntilDisplayed
            : FrameMetrics.None;

    /// <summary>Maps one frame.</summary>
    /// <param name="frame">Frame as the layer reported it.</param>
    public static FrameSample Map(in LayerFrameData frame) => new()
    {
        ProcessId = frame.ProcessId,
        TimeInSeconds = (frame.TimestampNs / NanosecondsPerSecond) - CpuSideSeconds(frame.FrametimeMs),
        MsBetweenPresents = frame.FrametimeMs,
        MsBetweenDisplayChange = Measured(frame.ActualFrametimeMs),
        MsUntilRenderComplete = Measured(frame.MsUntilRenderComplete),
        MsUntilDisplayed = Measured(frame.MsUntilDisplayed),
    };

    /// <summary>
    /// The frame time as the span between the frame's CPU start and its present. The first frame
    /// of a swap chain has none (zero), and a value that is no span leaves the stamp as it is.
    /// </summary>
    private static double CpuSideSeconds(float frametimeMs) =>
        frametimeMs > 0f && float.IsFinite(frametimeMs) ? frametimeMs / 1000d : 0d;

    /// <summary>Zero means "not measured" in the layer's frame data, not "measured as zero".</summary>
    private static double? Measured(float value) => value > 0f && float.IsFinite(value) ? value : null;
}
