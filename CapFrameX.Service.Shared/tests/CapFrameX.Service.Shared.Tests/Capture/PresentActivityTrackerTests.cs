using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Frames;

namespace CapFrameX.Service.Shared.Tests.Capture;

/// <summary>The per-process statistics a frame source keeps for the process list and the target selection.</summary>
public sealed class PresentActivityTrackerTests
{
    private static FrameSample Frame(int pid, double ms = 10, double? gpu = 8, string? mode = "Hardware: Independent Flip", string? type = "Application") =>
        new() { ProcessId = pid, MsBetweenPresents = ms, MsGpuBusy = gpu, PresentMode = mode, FrameType = type };

    private static void Pass(PresentActivityTracker tracker, int pid, int frames, Func<int, FrameSample>? make = null)
    {
        for (var i = 0; i < frames; i++)
        {
            tracker.Observe(make?.Invoke(i) ?? Frame(pid));
        }

        tracker.CompletePass();
    }

    [Fact]
    public void Rates_count_only_completed_passes()
    {
        var tracker = new PresentActivityTracker();

        tracker.Observe(Frame(1));
        Assert.Equal(0, tracker.Get(1)!.PresentsPerSecond);
        Assert.Null(tracker.Get(1)!.GpuBusyShare);

        tracker.CompletePass();

        // Three more passes: the rate is taken over the last three completed ones.
        Pass(tracker, 1, 100);
        Pass(tracker, 1, 100);
        Pass(tracker, 1, 100);

        var activity = tracker.Get(1)!;
        Assert.Equal(100, activity.PresentsPerSecond);
        Assert.Equal(0.8, activity.GpuBusyShare!.Value, 3);
    }

    [Fact]
    public void Several_swap_chains_cannot_keep_the_GPU_busier_than_all_the_time()
    {
        var tracker = new PresentActivityTracker();

        Pass(tracker, 1, 300, _ => Frame(1, gpu: 9));

        Assert.Equal(1.0, tracker.Get(1)!.GpuBusyShare);
    }

    [Fact]
    public void One_composed_frame_does_not_decide_the_present_mode()
    {
        var tracker = new PresentActivityTracker();

        Pass(tracker, 1, 60, i => Frame(1, mode: i == 59 ? "Composed: Flip" : "Hardware: Independent Flip"));

        var activity = tracker.Get(1)!;
        Assert.Equal("Composed: Flip", activity.PresentMode);
        Assert.Equal("Hardware: Independent Flip", activity.DominantPresentMode);
    }

    [Fact]
    public void Idle_seconds_count_the_passes_without_a_present()
    {
        var tracker = new PresentActivityTracker();

        Pass(tracker, 1, 10);
        tracker.CompletePass();
        tracker.CompletePass();

        Assert.Equal(3, tracker.Get(1)!.IdleSeconds);
    }

    [Fact]
    public void Generated_frames_are_remembered_for_the_activity_window()
    {
        var tracker = new PresentActivityTracker();

        Pass(tracker, 1, 10, i => Frame(1, type: i == 0 ? "NVIDIA DLSS-G" : "Application"));
        Assert.True(tracker.Get(1)!.HasGeneratedFrames);

        for (var i = 0; i < PresentActivityTracker.ActivityWindowPasses + 1; i++)
        {
            Pass(tracker, 1, 10);
        }

        Assert.False(tracker.Get(1)!.HasGeneratedFrames);
    }

    [Theory]
    [InlineData("Application", false)]
    [InlineData("NotSet", false)]
    [InlineData("Repeated", false)]
    [InlineData("AMD FSR-FG", true)]
    [InlineData("Unknown", true)]
    [InlineData(null, false)]
    public void Frame_types_name_generated_frames(string? type, bool generated)
    {
        Assert.Equal(generated, FrameTypes.IsGenerated(type));
    }

    [Fact]
    public void The_sparkline_keeps_the_latest_frame_times_oldest_first()
    {
        var tracker = new PresentActivityTracker();

        Pass(tracker, 1, 100, i => Frame(1, ms: i));

        var recent = tracker.Get(1)!.RecentFrameTimes;
        Assert.Equal(PresentActivityTracker.RecentFrameTimeCount, recent.Count);
        Assert.Equal(99, recent[^1]);
        Assert.Equal(100 - PresentActivityTracker.RecentFrameTimeCount, recent[0]);
    }
}
