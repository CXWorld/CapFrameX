namespace CapFrameX.Service.Contracts.Frames;

/// <summary>
/// One present, normalised across frame sources. PresentMon on Windows and the Vulkan layer on
/// Linux fill different subsets; everything a source cannot measure stays <c>null</c> and is
/// absent from <see cref="FrameSourceInfo.AvailableMetrics"/>.
/// </summary>
/// <remarks>
/// A value type on purpose: at a few thousand presents per second this sits on the hot path
/// between the source and the capture buffer.
/// </remarks>
public readonly record struct FrameSample
{
    /// <summary>Process that issued the present.</summary>
    public int ProcessId { get; init; }

    /// <summary>
    /// When the frame started on the CPU, in seconds on the machine's monotonic clock - the clock
    /// <see cref="TimeProvider.GetTimestamp"/> of <see cref="TimeProvider.System"/> reads: the
    /// performance counter on Windows, which is what PresentMon's <c>CPUStartQPCTimeInMs</c> counts,
    /// and <c>CLOCK_MONOTONIC</c> on Linux.
    /// </summary>
    /// <remarks>
    /// One clock for the frames and for the service is what lets a capture start at the moment it
    /// was asked for: the frame in flight at the request is found by comparing this value with the
    /// time of the request, as CapFrameX 1.x compares <c>CPUStartQPCTime</c> with
    /// <c>QueryPerformanceCounter</c>. The value is not relative to anything; only differences mean
    /// something.
    /// </remarks>
    public double TimeInSeconds { get; init; }

    /// <summary>Interval between this present and the previous one, in milliseconds.</summary>
    public double MsBetweenPresents { get; init; }

    /// <summary>Interval between display changes, in milliseconds.</summary>
    public double? MsBetweenDisplayChange { get; init; }

    /// <summary>Time from the present call until rendering completed, in milliseconds.</summary>
    public double? MsUntilRenderComplete { get; init; }

    /// <summary>Time from the present call until the frame was displayed, in milliseconds.</summary>
    public double? MsUntilDisplayed { get; init; }

    /// <summary>GPU busy time for this frame, in milliseconds.</summary>
    public double? MsGpuBusy { get; init; }

    /// <summary>CPU busy time for this frame, in milliseconds.</summary>
    public double? MsCpuBusy { get; init; }

    /// <summary>Input-to-display latency for this frame, in milliseconds.</summary>
    public double? MsPcLatency { get; init; }

    /// <summary>
    /// Whether the frame carried the warp markers of NVIDIA Reflex Frame Warp. <c>false</c> does not
    /// prove that the game's setting is off, and <c>null</c> says nothing was seen of the frame.
    /// </summary>
    public bool? FrameWarpDetected { get; init; }

    /// <summary>Animation error for this frame, in milliseconds.</summary>
    public double? MsAnimationError { get; init; }

    /// <summary>Whether the present was dropped.</summary>
    public bool? Dropped { get; init; }

    /// <summary>Presentation mode as reported by the source.</summary>
    public string? PresentMode { get; init; }

    /// <summary>Frame type as reported by the source; identifies generated frames.</summary>
    public string? FrameType { get; init; }

    /// <summary>Swap chain this present belongs to.</summary>
    public ulong? SwapChainId { get; init; }

    /// <summary>Time spent inside the present call, in milliseconds.</summary>
    public double? MsInPresentApi { get; init; }

    /// <summary>Whether the swap chain allows tearing.</summary>
    public bool? AllowsTearing { get; init; }

    /// <summary>Sync interval the application presented with.</summary>
    public int? SyncInterval { get; init; }

    /// <summary>Presentation runtime as the source names it, for example <c>DXGI</c> or <c>D3D9</c>.</summary>
    public string? Runtime { get; init; }
}
