using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// Maps what the Vulkan layer reports onto the platform-neutral <see cref="FrameSample"/>.
/// </summary>
/// <remarks>
/// <para>
/// The layer takes its times from <c>CLOCK_MONOTONIC</c>, the clock
/// <see cref="TimeProvider.GetTimestamp"/> of <see cref="TimeProvider.System"/> reads on Linux. A
/// frame's time stays on that clock, in seconds: the shared capture compares it with the moment a
/// capture was asked for, so it must not be rebased onto anything.
/// </para>
/// <para>
/// <see cref="FrameSample.TimeInSeconds"/> is when the CPU began the frame: when the present
/// before it returned, <see cref="LayerFrame.PreviousEndNs"/>. That is PresentMon's CPU start, so
/// a capture on Linux begins with the same frame as one on Windows; the time of the frame's own
/// present would begin it one frame early. Not the moment the present before it was entered: a
/// present call that waits for the display belongs to the frame it presents, and with vsync it
/// takes most of a frame - 16 ms of 16.7 in vkcube on the test machine.
/// <see cref="FrameSample.MsCpuBusy"/> counts from the same moment, and
/// <see cref="FrameSample.MsBetweenPresents"/> from present to present, both as PresentMon's do.
/// </para>
/// <para>
/// The intervals are differences of the layer's integer nanoseconds and only then become
/// milliseconds, so they are exact however long the machine has been up. Fields the layer leaves
/// at zero are not measurements and become <c>null</c>, which is how the frontend learns to say
/// "this system has no display timing" instead of drawing a flat line at zero.
/// </para>
/// </remarks>
public static class LayerFrameMapper
{
    /// <summary>The presentation runtime of every frame a Vulkan layer reports.</summary>
    public const string Runtime = "Vulkan";

    /// <summary>
    /// The optional metrics every frame of this protocol carries, by how the layer builds a frame:
    /// the two present calls it measured give the CPU time, and a frame belongs to a swap chain.
    /// </summary>
    public const FrameMetrics EveryFrame = FrameMetrics.CpuBusy | FrameMetrics.SwapChain;

    /// <summary>
    /// The optional metrics a frame of this protocol can carry. A claim, not a promise: the CPU
    /// busy time and the swap chain come with every frame, the present mode once the process
    /// announced a swap chain, and the display times only where the layer was switched to ask
    /// the driver for them (<c>CAPFRAMEX_LAYER_PRESENT_TIMING</c>) and the driver answers for the
    /// game's surface - otherwise both fields stay zero. The interval between display changes has
    /// no field: it is the distance between the display times of two frames.
    /// </summary>
    public const FrameMetrics Metrics =
        FrameMetrics.CpuBusy
        | FrameMetrics.SwapChain
        | FrameMetrics.PresentMode
        | FrameMetrics.RenderComplete
        | FrameMetrics.UntilDisplayed
        | FrameMetrics.DisplayChange;

    private const double NanosecondsPerSecond = 1_000_000_000d;
    private const double NanosecondsPerMillisecond = 1_000_000d;

    /// <summary>
    /// Whether a frame's times can be right: it has a previous present, and the four times of the
    /// two present calls are in the order they were taken in. Anything else is not a slow frame but
    /// a frame nobody measured, and one interval of minus four seconds would poison every statistic
    /// of a capture.
    /// </summary>
    /// <param name="frame">Frame as the layer reported it.</param>
    public static bool IsPlausible(in LayerFrame frame) =>
        frame.PreviousStartNs != 0
        && frame.PreviousStartNs <= frame.PreviousEndNs
        && frame.PreviousEndNs <= frame.PresentStartNs
        && frame.PresentStartNs <= frame.PresentEndNs;

    /// <summary>Maps one frame.</summary>
    /// <param name="processId">The process the frame belongs to, as its message names it.</param>
    /// <param name="frame">Frame as the layer reported it.</param>
    /// <param name="presentMode">
    /// The present mode of the process' newest swap chain, as the daemon announced it; <c>null</c>
    /// while it announced none.
    /// </param>
    /// <param name="sample">The frame when this returns <c>true</c>.</param>
    /// <returns><c>false</c> for a frame that is not plausible (<see cref="IsPlausible"/>).</returns>
    public static bool TryMap(int processId, in LayerFrame frame, LayerPresentMode? presentMode, out FrameSample sample) =>
        TryMap(processId, frame, presentMode, previousDisplayedNs: 0, out sample);

    /// <summary>Maps one frame that follows another one on the display.</summary>
    /// <param name="processId">The process the frame belongs to, as its message names it.</param>
    /// <param name="frame">Frame as the layer reported it.</param>
    /// <param name="presentMode">
    /// The present mode of the process' newest swap chain, as the daemon announced it; <c>null</c>
    /// while it announced none.
    /// </param>
    /// <param name="previousDisplayedNs">
    /// When the frame before it on the display - the latest frame of its swap chain that has a
    /// display time - was displayed; 0 when there is none. A frame that never reached the display
    /// lies between two that did without being one of them.
    /// </param>
    /// <param name="sample">The frame when this returns <c>true</c>.</param>
    /// <returns><c>false</c> for a frame that is not plausible (<see cref="IsPlausible"/>).</returns>
    public static bool TryMap(
        int processId,
        in LayerFrame frame,
        LayerPresentMode? presentMode,
        ulong previousDisplayedNs,
        out FrameSample sample)
    {
        if (!IsPlausible(frame))
        {
            sample = default;
            return false;
        }

        sample = new FrameSample
        {
            ProcessId = processId,
            TimeInSeconds = frame.PreviousEndNs / NanosecondsPerSecond,
            MsBetweenPresents = Milliseconds(frame.PreviousStartNs, frame.PresentStartNs),
            MsInPresentApi = Milliseconds(frame.PresentStartNs, frame.PresentEndNs),
            MsCpuBusy = Milliseconds(frame.PreviousEndNs, frame.PresentStartNs),
            MsUntilDisplayed = Measured(frame.PresentStartNs, frame.DisplayedNs),
            MsBetweenDisplayChange = frame.DisplayedNs != 0 && previousDisplayedNs != 0 && frame.DisplayedNs > previousDisplayedNs
                ? Milliseconds(previousDisplayedNs, frame.DisplayedNs)
                : null,
            MsUntilRenderComplete = Measured(frame.PresentStartNs, frame.RenderCompleteNs),
            SwapChainId = frame.SwapchainId,
            Runtime = Runtime,
            PresentMode = presentMode?.Name,
            SyncInterval = presentMode?.SyncInterval,
            AllowsTearing = presentMode?.AllowsTearing,
        };

        return true;
    }

    /// <summary>
    /// The span between two of the layer's times. Signed: the GPU may have finished a frame before
    /// the game entered the present call.
    /// </summary>
    private static double Milliseconds(ulong fromNs, ulong toNs) => unchecked((long)(toNs - fromNs)) / NanosecondsPerMillisecond;

    /// <summary>Zero means "not measured" in the layer's frames, not "measured as zero".</summary>
    private static double? Measured(ulong presentStartNs, ulong timeNs) =>
        timeNs == 0 ? null : Milliseconds(presentStartNs, timeNs);
}
