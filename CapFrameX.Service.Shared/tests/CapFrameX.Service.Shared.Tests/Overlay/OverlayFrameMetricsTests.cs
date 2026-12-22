using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>How far each number about the frames looks back, and what it makes of them; both as in CapFrameX 1.x.</summary>
public sealed class OverlayFrameMetricsTests
{
    private readonly AnalysisSettings _settings = new();
    private double _time;

    /// <summary>Adds frames of one length for some seconds.</summary>
    private void Play(OverlayFrameMetrics frames, double frameMs, double seconds, Func<int, FrameSample, FrameSample>? shape = null)
    {
        for (var index = 0; index < Math.Round(seconds * 1000 / frameMs); index++)
        {
            _time += frameMs / 1000;

            var frame = new FrameSample { ProcessId = 1, TimeInSeconds = _time, MsBetweenPresents = frameMs };
            frames.Add(shape?.Invoke(index, frame) ?? frame);
        }
    }

    [Fact]
    public void The_share_of_stutter_is_of_the_last_five_seconds()
    {
        var frames = new OverlayFrameMetrics(_settings);

        Play(frames, 10, 4);
        Assert.Equal(0, frames.Snapshot()["stuttering"]);

        // Four frames of 100 ms among those of 10 ms: far above 2.5 times their mean. One of the first seconds
        // is still in the window.
        for (var stutter = 0; stutter < 4; stutter++)
        {
            Play(frames, 100, 0.1);
            Play(frames, 10, 0.9);
        }

        Assert.Equal(100 * 400.0 / 5000, frames.Snapshot()["stuttering"], 0);

        // The factor is the user's: nothing is twenty times as long as the mean.
        _settings.StutteringFactor = 20;
        Assert.Equal(0, frames.Snapshot()["stuttering"]);
        _settings.StutteringFactor = 2.5;

        Play(frames, 10, 5.1);
        Assert.Equal(0, frames.Snapshot()["stuttering"]);
    }

    [Fact]
    public void The_GPU_busy_deviation_is_how_far_its_mean_lies_from_the_frame_time()
    {
        var frames = new OverlayFrameMetrics(_settings);

        Play(frames, 10, 2, (index, frame) => frame with { MsGpuBusy = index % 2 == 0 ? 7 : 8 });
        Assert.Equal((7.5, 25d), (frames.Snapshot()["gpuActiveTime"], frames.Snapshot()["gpuActiveDeviation"]));

        // A GPU busy for longer than a frame deviates as well; there is no sign.
        frames.Reset();
        Play(frames, 10, 2, (_, frame) => frame with { MsGpuBusy = 11 });
        Assert.Equal(10, frames.Snapshot()["gpuActiveDeviation"]);

        frames.Reset();
        Play(frames, 10, 1);
        Assert.DoesNotContain("gpuActiveDeviation", frames.Snapshot().Keys);
    }

    [Fact]
    public void The_latency_and_the_display_time_are_of_the_last_second()
    {
        var frames = new OverlayFrameMetrics(_settings);

        Play(frames, 10, 5, (_, frame) => frame with { MsPcLatency = 80, MsBetweenDisplayChange = 20 });
        Play(frames, 10, 1.1, (_, frame) => frame with { MsPcLatency = 30, MsBetweenDisplayChange = 10 });
        Assert.Equal((30d, 10d), (frames.Snapshot()["pcLatency"], frames.Snapshot()["displayTime"]));

        // Every third frame has a latency, less than 1.x asks for; every second one is enough.
        Play(frames, 10, 1.1, (index, frame) => frame with { MsPcLatency = index % 3 == 0 ? 30 : null });
        Assert.DoesNotContain("pcLatency", frames.Snapshot().Keys);
        Assert.DoesNotContain("displayTime", frames.Snapshot().Keys);
        Play(frames, 10, 1.1, (index, frame) => frame with { MsPcLatency = index % 2 == 0 ? 40 : double.NaN });
        Assert.Equal(40, frames.Snapshot()["pcLatency"]);
    }

    [Fact]
    public void The_animation_error_is_the_largest_of_half_a_second_with_its_sign()
    {
        var frames = new OverlayFrameMetrics(_settings);

        Play(frames, 10, 1, (index, frame) => frame with { MsAnimationError = index == 80 ? -3.5 : index % 2 == 0 ? 0.4 : -0.4 });
        Assert.Equal(-3.5, frames.Snapshot()["animationError"]);

        Play(frames, 10, 0.6, (index, frame) => frame with { MsAnimationError = index % 2 == 0 ? 0.4 : -0.3 });
        Assert.Equal(0.4, frames.Snapshot()["animationError"]);

        Play(frames, 10, 0.02, (_, frame) => frame with { MsAnimationError = 5000 });
        Assert.Equal(1000, frames.Snapshot()["animationError"]);

        Play(frames, 10, 0.6);
        Assert.DoesNotContain("animationError", frames.Snapshot().Keys);
    }

    [Fact]
    public void One_warped_frame_of_the_last_second_says_that_the_game_warps()
    {
        var frames = new OverlayFrameMetrics(_settings);

        Play(frames, 10, 1);
        Assert.DoesNotContain("frameWarp", frames.Snapshot().Keys);

        Play(frames, 10, 0.5, (index, frame) => frame with { FrameWarpDetected = index % 2 == 0 ? false : null });
        Assert.Equal("Not detected", OverlayFrameMetrics.Reading("frameWarp", frames.Snapshot()["frameWarp"]));

        Play(frames, 10, 0.5, (index, frame) => frame with { FrameWarpDetected = index == 3 });
        Assert.Equal("Detected", OverlayFrameMetrics.Reading("frameWarp", frames.Snapshot()["frameWarp"]));

        Play(frames, 10, 1.1, (_, frame) => frame with { FrameWarpDetected = false });
        Assert.Equal("Not detected", OverlayFrameMetrics.Reading("frameWarp", frames.Snapshot()["frameWarp"]));
    }

    [Fact]
    public void The_averages_are_of_the_long_window_and_a_game_that_stood_still_starts_over()
    {
        var frames = new OverlayFrameMetrics(_settings);

        Play(frames, 20, 15, (_, frame) => frame with { MsCpuBusy = 12 });
        Play(frames, 10, 10, (_, frame) => frame with { MsCpuBusy = 6 });

        // Twenty seconds: ten of 20 ms and ten of 10 ms, so 500 frames and 1000.
        Assert.Equal(20000.0 / 1500, frames.Snapshot()["frametime"], 1);
        Assert.Equal(((500 * 12) + (1000 * 6)) / 1500.0, frames.Snapshot()["cpuActiveTime"], 1);

        _time += 2.5;
        Play(frames, 5, 0.5);
        var values = frames.Snapshot();
        Assert.Equal((5d, 0d), (values["frametime"], values["stuttering"]));
        Assert.DoesNotContain("cpuActiveTime", values.Keys);
    }

    [Fact]
    public void What_the_source_does_not_deliver_is_not_served()
    {
        // What the capture layer of Linux has without display times.
        const FrameMetrics layer = FrameMetrics.CpuBusy | FrameMetrics.SwapChain | FrameMetrics.PresentMode;

        Assert.All(["fps", "frametime", "stuttering", "cpuActiveTime"], key => Assert.True(OverlayFrameMetrics.Serves(key, layer), key));
        Assert.All(
            ["displayTime", "gpuActiveTime", "gpuActiveDeviation", "pcLatency", "animationError", "frameWarp", "upscalerVersion"],
            key => Assert.False(OverlayFrameMetrics.Serves(key, layer), key));
    }
}
