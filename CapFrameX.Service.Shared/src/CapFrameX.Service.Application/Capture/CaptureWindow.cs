using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Application.Capture;

/// <summary>What a stopped capture asks to be cut to.</summary>
/// <param name="StartSeconds">When the capture started, on the frames' clock.</param>
/// <param name="ElapsedSeconds">How long it ran between start and stop, measured by the service.</param>
/// <param name="DefinedSeconds">The capture time it was given; 0 when it ran until stopped.</param>
public readonly record struct CaptureWindowRequest(double StartSeconds, double ElapsedSeconds, double DefinedSeconds);

/// <summary>The frames of a capture, or why there are none.</summary>
/// <param name="Frames">The frames, their times rebased onto the first one.</param>
/// <param name="Error">Why nothing came out; <c>null</c> when frames did.</param>
/// <param name="DroppedSwapChainFrames">Frames of other swap chains the cut left out.</param>
/// <param name="FirstFrameSeconds">
/// When the first of the frames started, on the frames' clock: the time their own times were rebased
/// onto, which is what anything else recorded beside them - the sensors - is aligned by.
/// </param>
public sealed record CaptureWindowResult(
    IReadOnlyList<FrameSample> Frames,
    string? Error,
    int DroppedSwapChainFrames = 0,
    double FirstFrameSeconds = 0);

/// <summary>
/// Cuts the frames a capture recorded to the window it was asked for, as CapFrameX 1.x does
/// (<c>CaptureManager.GetAdjustedCaptureData</c>, <c>DropFramesOfFirstStartTime</c> and
/// <c>NormalizeTimes</c>), so a 2.0 capture holds the same frames 1.9.x would have written.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Only the dominant swap chain counts: a process that presents through two (CS2: DXGI and
/// Vulkan) would otherwise interleave two frame streams.</item>
/// <item>The window starts at the frame in flight at the start request: the last frame that
/// started before it. With a capture time, it ends that long after the first frame of the
/// window; stopped by hand or early, it ends as long after the start as the capture ran.</item>
/// <item>The frames of the window's first start time are dropped: they began before the request,
/// and under frame generation they are a pair, so dropping one row left the pair's real frame as
/// the first frame without its partner.</item>
/// <item>Times are rebased onto the first frame; a frame that starts at the time of the one before
/// it - the other half of a frame generation pair - is moved 0.1 ms later, so time stays strictly
/// increasing.</item>
/// </list>
/// </remarks>
public static class CaptureWindow
{
    /// <summary>How much earlier than the capture time a stop counts as a stop by hand.</summary>
    public const double EarlyStopToleranceSeconds = 0.2;

    /// <summary>What a frame that starts with the frame before it is moved by, in seconds.</summary>
    public const double EqualStartSpreadSeconds = 1E-04;

    /// <summary>Cuts the frames.</summary>
    /// <param name="frames">Every frame of the target from before the start to after the stop, in arrival order.</param>
    /// <param name="request">The window.</param>
    public static CaptureWindowResult Cut(IReadOnlyList<FrameSample> frames, CaptureWindowRequest request)
    {
        ArgumentNullException.ThrowIfNull(frames);

        if (frames.Count == 0)
        {
            return new CaptureWindowResult([], "No frames of the target arrived.");
        }

        var (filtered, dropped) = DominantSwapChain(frames);

        // The frame in flight at the request is the last one that started before it.
        double? startTime = null;

        for (var i = 0; i < filtered.Count - 1; i++)
        {
            if (filtered[i + 1].TimeInSeconds >= request.StartSeconds)
            {
                startTime = filtered[i].TimeInSeconds;
                break;
            }
        }

        if (startTime is not { } start)
        {
            return new CaptureWindowResult([], "No frame of the target started before and after the capture start.", dropped);
        }

        var autoTermination = request.DefinedSeconds > 0
            && !(request.ElapsedSeconds < request.DefinedSeconds - EarlyStopToleranceSeconds && request.ElapsedSeconds > 0);

        var interval = new List<FrameSample>();

        if (!autoTermination)
        {
            foreach (var frame in filtered)
            {
                if (frame.TimeInSeconds >= request.StartSeconds && frame.TimeInSeconds - start <= request.ElapsedSeconds)
                {
                    interval.Add(frame);
                }
            }
        }
        else
        {
            var normalizeOffset = 0d;

            foreach (var frame in filtered)
            {
                var recordTime = Math.Round(frame.TimeInSeconds - start, 3, MidpointRounding.AwayFromZero);
                var maximum = Math.Round(request.DefinedSeconds + normalizeOffset, 3, MidpointRounding.AwayFromZero);

                if (frame.TimeInSeconds >= start && recordTime <= maximum)
                {
                    interval.Add(frame);

                    // The file starts with the first frame after the start time (see
                    // DropFramesOfFirstStartTime), so the defined time counts from it.
                    if (normalizeOffset == 0 && frame.TimeInSeconds > start)
                    {
                        normalizeOffset = frame.TimeInSeconds - start;
                    }
                }
            }
        }

        if (interval.Count == 0)
        {
            return new CaptureWindowResult([], "The capture window holds no frame.", dropped);
        }

        var captured = DropFramesOfFirstStartTime(interval);

        if (captured.Count == 0)
        {
            return new CaptureWindowResult([], "The capture window holds no frame after its first.", dropped);
        }

        return new CaptureWindowResult(NormalizeTimes(captured), null, dropped, captured[0].TimeInSeconds);
    }

    /// <summary>Drops the frames that share the window's first start time.</summary>
    /// <param name="interval">The frames of the window.</param>
    public static List<FrameSample> DropFramesOfFirstStartTime(IReadOnlyList<FrameSample> interval)
    {
        ArgumentNullException.ThrowIfNull(interval);

        if (interval.Count == 0)
        {
            return [];
        }

        var first = interval[0].TimeInSeconds;
        var skip = 1;

        while (skip < interval.Count && interval[skip].TimeInSeconds.Equals(first))
        {
            skip++;
        }

        return [.. interval.Skip(skip)];
    }

    /// <summary>Rebases the frames' times onto the first one.</summary>
    /// <param name="frames">The frames to keep.</param>
    public static List<FrameSample> NormalizeTimes(IReadOnlyList<FrameSample> frames)
    {
        ArgumentNullException.ThrowIfNull(frames);

        var result = new List<FrameSample>(frames.Count);

        if (frames.Count == 0)
        {
            return result;
        }

        var timeStart = frames[0].TimeInSeconds;
        var previous = 0d;

        result.Add(frames[0] with { TimeInSeconds = 0 });

        for (var i = 1; i < frames.Count; i++)
        {
            var normalized = frames[i].TimeInSeconds - timeStart;
            var delta = normalized == previous ? EqualStartSpreadSeconds : 0d;

            previous = normalized;
            result.Add(frames[i] with { TimeInSeconds = normalized + delta });
        }

        return result;
    }

    private static (IReadOnlyList<FrameSample> Frames, int Dropped) DominantSwapChain(IReadOnlyList<FrameSample> frames)
    {
        var counts = new Dictionary<ulong, int>();

        foreach (var frame in frames)
        {
            if (frame.SwapChainId is { } id)
            {
                counts[id] = counts.GetValueOrDefault(id) + 1;
            }
        }

        if (counts.Count <= 1)
        {
            return (frames, 0);
        }

        var dominant = counts.MaxBy(pair => pair.Value).Key;
        var kept = frames.Where(frame => frame.SwapChainId is null || frame.SwapChainId == dominant).ToList();

        return (kept, frames.Count - kept.Count);
    }
}
