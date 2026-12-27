using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Shared.Tests.Capture;

/// <summary>
/// The cut of a capture: the rules of CapFrameX 1.x's <c>GetAdjustedCaptureData</c>,
/// <c>DropFramesOfFirstStartTime</c> and <c>NormalizeTimes</c>, on frames.
/// </summary>
public sealed class CaptureWindowTests
{
    private static List<FrameSample> Steady(double from, double frameMs, int count, ulong swapChain = 1) =>
        [.. Enumerable.Range(0, count).Select(i => new FrameSample
        {
            ProcessId = 7,
            TimeInSeconds = from + i * frameMs / 1000,
            MsBetweenPresents = frameMs,
            SwapChainId = swapChain,
        })];

    [Fact]
    public void A_timed_capture_holds_the_frames_of_its_capture_time_from_the_frame_in_flight()
    {
        // 100 fps from t=99 s, the request at t=100.005 s, 2 s of capture time.
        var frames = Steady(99, 10, 400);

        var cut = CaptureWindow.Cut(frames, new CaptureWindowRequest(100.005, 2.0, 2.0));

        Assert.Null(cut.Error);
        // The frame in flight started at 100.000 and is dropped; the window then counts 2 s from
        // the first frame after it, 100.010, up to 102.010: 2 s from first to last frame.
        Assert.Equal(201, cut.Frames.Count);
        Assert.Equal(0, cut.Frames[0].TimeInSeconds);
        Assert.Equal(2.0, cut.Frames[^1].TimeInSeconds, 6);

        // Where the run begins on the frames' clock: what its sensor values are aligned by.
        Assert.Equal(100.010, cut.FirstFrameSeconds, 9);
    }

    [Fact]
    public void A_capture_stopped_early_ends_as_long_after_its_start_as_it_ran()
    {
        var frames = Steady(99, 10, 400);

        // Asked for 20 s, stopped after 1 s: the stop counts, not the capture time.
        var cut = CaptureWindow.Cut(frames, new CaptureWindowRequest(100.005, 1.0025, 20.0));

        Assert.Null(cut.Error);
        // From the first frame after the request (100.010) to the in-flight frame plus the time it
        // ran (101.000): 100 frames, less the one of the first start time.
        Assert.Equal(99, cut.Frames.Count);
    }

    [Fact]
    public void A_frame_generation_pair_at_the_start_is_dropped_as_a_whole()
    {
        // A generated frame and a real frame with one CPU start time, as PresentMon reports them.
        var frames = new List<FrameSample>();

        for (var i = 0; i < 100; i++)
        {
            var start = 10 + i * 0.010;
            frames.Add(new FrameSample { ProcessId = 7, TimeInSeconds = start, MsBetweenPresents = 9.9, FrameType = "AMD FSR-FG" });
            frames.Add(new FrameSample { ProcessId = 7, TimeInSeconds = start, MsBetweenPresents = 0.1, FrameType = "Application" });
        }

        var cut = CaptureWindow.Cut(frames, new CaptureWindowRequest(10.205, 0.5, 0.5));

        Assert.Null(cut.Error);
        // The pair at 10.200 is the pair in flight; the file starts with the generated frame of the next pair.
        Assert.Equal("AMD FSR-FG", cut.Frames[0].FrameType);
        Assert.Equal(0, cut.Frames[0].TimeInSeconds);

        // Its real partner starts at the same time and is moved 0.1 ms later.
        Assert.Equal(CaptureWindow.EqualStartSpreadSeconds, cut.Frames[1].TimeInSeconds, 9);
        Assert.True(cut.Frames.Count % 2 == 0, "pairs stay pairs");
    }

    [Fact]
    public void Only_the_dominant_swap_chain_is_kept()
    {
        var frames = Steady(10, 10, 300, swapChain: 1)
            .Concat(Steady(10.0025, 50, 60, swapChain: 2))
            .OrderBy(frame => frame.TimeInSeconds)
            .ToList();

        var cut = CaptureWindow.Cut(frames, new CaptureWindowRequest(10.5, 1, 1));

        Assert.Equal(60, cut.DroppedSwapChainFrames);
        Assert.All(cut.Frames, frame => Assert.Equal(1UL, frame.SwapChainId));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_swap_chain_from_before_the_start_does_not_count(double definedSeconds)
    {
        // The archive holds 500 frames of the swap chain the game gave up just before the start.
        var frames = Steady(95, 10, 500, swapChain: 1).Concat(Steady(100, 10, 200, swapChain: 2)).ToList();

        var cut = CaptureWindow.Cut(frames, new CaptureWindowRequest(100.005, 1, definedSeconds));

        Assert.Null(cut.Error);
        Assert.All(cut.Frames, frame => Assert.Equal(2UL, frame.SwapChainId));
        Assert.InRange(cut.Frames[^1].TimeInSeconds, 0.97, 1.0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_swap_chain_from_after_the_stop_does_not_count(double definedSeconds)
    {
        // Frames arrive for some time after the stop. Counted too, the next swap chain won over that of a short capture.
        var frames = Steady(99.5, 10, 150, swapChain: 1).Concat(Steady(101.05, 5, 400, swapChain: 2)).ToList();

        var cut = CaptureWindow.Cut(frames, new CaptureWindowRequest(100.005, 1, definedSeconds));

        Assert.Null(cut.Error);
        Assert.All(cut.Frames, frame => Assert.Equal(1UL, frame.SwapChainId));
        Assert.InRange(cut.FirstFrameSeconds, 100.005, 100.025);
        Assert.InRange(cut.Frames[^1].TimeInSeconds, 0.96, 1.0);
    }

    [Fact]
    public void A_pause_around_the_start_is_not_taken_off_the_end()
    {
        // The frame in flight started at 99.49 s, the next one at 101 s; stopped by hand at 102.005 s.
        var frames = Steady(99, 10, 50).Concat(Steady(101, 10, 300)).ToList();

        var cut = CaptureWindow.Cut(frames, new CaptureWindowRequest(100, 2.005, 0));

        Assert.Null(cut.Error);
        Assert.Equal(102.0, cut.FirstFrameSeconds + cut.Frames[^1].TimeInSeconds, 6);
    }

    [Fact]
    public void A_capture_shorter_than_the_pause_it_starts_in_has_its_capture_time()
    {
        var frames = Steady(99, 10, 50).Concat(Steady(100.4, 10, 300)).ToList();

        var cut = CaptureWindow.Cut(frames, new CaptureWindowRequest(100, 0.5, 0.5));

        Assert.Null(cut.Error);
        Assert.Equal(100.4, cut.FirstFrameSeconds, 6);
        Assert.Equal(51, cut.Frames.Count);
    }

    [Fact]
    public void Without_a_frame_between_start_and_stop_there_is_no_run()
    {
        // The frames after it would show another moment.
        var frames = Steady(99, 10, 50).Concat(Steady(101, 10, 300)).ToList();

        var cut = CaptureWindow.Cut(frames, new CaptureWindowRequest(100, 0.5, 0.5));

        Assert.Empty(cut.Frames);
        Assert.Equal("The target showed no frame during the capture.", cut.Error);
    }

    [Fact]
    public void Without_a_frame_before_the_start_there_is_no_window()
    {
        var cut = CaptureWindow.Cut(Steady(10, 10, 100), new CaptureWindowRequest(20, 1, 1));

        Assert.Empty(cut.Frames);
        Assert.NotNull(cut.Error);
    }

    [Fact]
    public void Times_strictly_increase_after_normalising()
    {
        var frames = new List<FrameSample>
        {
            new() { TimeInSeconds = 5.000, MsBetweenPresents = 1 },
            new() { TimeInSeconds = 5.000, MsBetweenPresents = 1 },
            new() { TimeInSeconds = 5.010, MsBetweenPresents = 1 },
            new() { TimeInSeconds = 5.010, MsBetweenPresents = 1 },
        };

        var normalized = CaptureWindow.NormalizeTimes(frames);

        Assert.Equal([0, 0.0001, 0.01, 0.0101], normalized.Select(frame => Math.Round(frame.TimeInSeconds, 6)));
    }
}
