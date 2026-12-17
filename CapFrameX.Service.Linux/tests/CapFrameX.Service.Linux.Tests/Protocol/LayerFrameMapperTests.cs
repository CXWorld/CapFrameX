using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Linux.Capture.Protocol;

namespace CapFrameX.Service.Linux.Tests.Protocol;

/// <summary>
/// Pins down how the layer's four clock readings around two present calls, and its "zero means
/// unmeasured" convention, become a platform-neutral frame.
/// </summary>
public sealed class LayerFrameMapperTests
{
    private const int Game = 4711;
    private const ulong Millisecond = 1_000_000;
    private const ulong Microsecond = 1_000;
    private const ulong Second = 1_000_000_000;

    /// <summary>
    /// A frame whose present was entered at <paramref name="startNs"/>, <paramref name="frameNs"/>
    /// after the one before it; both calls took <paramref name="presentNs"/>.
    /// </summary>
    private static LayerFrame Frame(
        ulong startNs,
        ulong frameNs = 20 * Millisecond,
        ulong presentNs = 2 * Millisecond,
        ulong displayedNs = 0,
        ulong renderCompleteNs = 0,
        uint swapchain = 1) =>
        new(1, startNs, startNs + presentNs, startNs - frameNs, startNs - frameNs + presentNs, displayedNs, renderCompleteNs, swapchain, 0);

    private static FrameSample Map(in LayerFrame frame, LayerPresentMode? presentMode = null)
    {
        Assert.True(LayerFrameMapper.TryMap(Game, frame, presentMode, out var sample));

        return sample;
    }

    [Fact]
    public void A_frames_time_is_when_the_present_before_it_returned_on_the_layers_monotonic_clock()
    {
        // The shared capture compares it with the time of the capture request, so it is neither
        // relative to a first frame nor the time of the frame's own present: the CPU began the
        // frame when the present before it returned - what PresentMon reports as the CPU start,
        // and what the shared capture decides its first frame by.
        var frame = Map(Frame(5_500 * Millisecond, frameNs: 20 * Millisecond, presentNs: 2 * Millisecond));

        Assert.Equal(5.482, frame.TimeInSeconds, 12);
        Assert.Equal(20, frame.MsBetweenPresents);
    }

    [Fact]
    public void A_present_that_waits_for_the_display_is_not_part_of_the_next_frames_time()
    {
        // With vsync the present call takes most of the frame. The frame after it began when that
        // call returned, 16 ms later than when it was entered.
        var frame = Map(Frame(1_016_700 * Microsecond, frameNs: 16_700 * Microsecond, presentNs: 16 * Millisecond));

        Assert.Equal(1.016, frame.TimeInSeconds, 12);
        Assert.Equal(0.7, frame.MsCpuBusy!.Value, 9);
        Assert.Equal(16.7, frame.MsBetweenPresents, 9);
    }

    [Fact]
    public void Frames_whose_presents_take_equally_long_lie_one_frame_time_apart()
    {
        var second = Map(Frame(5_020 * Millisecond, frameNs: 20 * Millisecond));
        var third = Map(Frame(5_030 * Millisecond, frameNs: 10 * Millisecond));

        Assert.Equal(5.002, second.TimeInSeconds, 12);
        Assert.Equal(5.022, third.TimeInSeconds, 12);
        Assert.Equal(second.TimeInSeconds + (second.MsBetweenPresents / 1000), third.TimeInSeconds, 12);
    }

    [Fact]
    public void The_three_intervals_are_the_differences_the_protocol_defines()
    {
        // The previous present from 1000.0 to 1001.5 ms, this one from 1016.0 to 1018.25 ms.
        var frame = new LayerFrame(
            FrameNumber: 9,
            PresentStartNs: 1_016_000_000,
            PresentEndNs: 1_018_250_000,
            PreviousStartNs: 1_000_000_000,
            PreviousEndNs: 1_001_500_000,
            DisplayedNs: 0,
            RenderCompleteNs: 0,
            SwapchainId: 4,
            Flags: 0);

        var sample = Map(frame);

        Assert.Equal(1.0015, sample.TimeInSeconds, 12);
        Assert.Equal(16.0, sample.MsBetweenPresents);
        Assert.Equal(2.25, sample.MsInPresentApi);
        Assert.Equal(14.5, sample.MsCpuBusy);
    }

    [Fact]
    public void Intervals_keep_their_nanoseconds_after_weeks_of_uptime()
    {
        const ulong thirtyDays = 30UL * 24 * 3600 * Second;

        // 240 frames per second, to the nanosecond: a double of the absolute time has run out of
        // digits for that long before, the difference of two integers has not.
        var frame = Map(Frame(thirtyDays + 4_166_667, frameNs: 4_166_667, presentNs: 1));

        Assert.Equal(4.166667, frame.MsBetweenPresents);
        Assert.Equal(0.000001, frame.MsInPresentApi);
        Assert.Equal(4.166666, frame.MsCpuBusy);
        Assert.Equal(30d * 24 * 3600, frame.TimeInSeconds, 6);
    }

    [Fact]
    public void The_process_the_swap_chain_and_the_runtime_are_carried_over()
    {
        var sample = Map(Frame(Second, swapchain: 7));

        Assert.Equal(Game, sample.ProcessId);
        Assert.Equal(7UL, sample.SwapChainId);
        Assert.Equal("Vulkan", sample.Runtime);
    }

    [Fact]
    public void Without_an_announced_swap_chain_a_frame_names_no_present_mode()
    {
        var sample = Map(Frame(Second));

        Assert.Null(sample.PresentMode);
        Assert.Null(sample.SyncInterval);
        Assert.Null(sample.AllowsTearing);
    }

    [Theory]
    [InlineData(0u, "IMMEDIATE", 0, true)]
    [InlineData(1u, "MAILBOX", 0, false)]
    [InlineData(2u, "FIFO", 1, false)]
    [InlineData(3u, "FIFO_RELAXED", 1, true)]
    public void A_frame_carries_the_present_mode_of_its_process_with_what_follows_from_it(uint mode, string name, int syncInterval, bool tears)
    {
        var sample = Map(Frame(Second), LayerPresentMode.From(mode));

        Assert.Equal(name, sample.PresentMode);
        Assert.Equal(syncInterval, sample.SyncInterval);
        Assert.Equal(tears, sample.AllowsTearing);
    }

    [Fact]
    public void A_present_mode_nobody_knows_is_named_by_its_number_and_claims_nothing()
    {
        var sample = Map(Frame(Second), LayerPresentMode.From(1000111000));

        Assert.Equal("VkPresentModeKHR(1000111000)", sample.PresentMode);
        Assert.Null(sample.SyncInterval);
        Assert.Null(sample.AllowsTearing);
    }

    [Fact]
    public void The_interval_between_display_changes_is_the_distance_to_the_frame_displayed_before()
    {
        // Two refresh cycles of a 60 Hz display apart, whatever the presents did in between.
        var frame = Frame(Second, displayedNs: Second + (40 * Millisecond));

        Assert.True(LayerFrameMapper.TryMap(Game, frame, null, previousDisplayedNs: Second + (40 * Millisecond) - 33_333_333, out var sample));
        Assert.Equal(33.333333, sample.MsBetweenDisplayChange!.Value, 9);
        Assert.Equal(40, sample.MsUntilDisplayed);
    }

    [Fact]
    public void A_frame_that_never_reached_the_display_has_no_display_interval()
    {
        // Replaced before a refresh, as most frames of an uncapped game are.
        Assert.True(LayerFrameMapper.TryMap(Game, Frame(Second), null, previousDisplayedNs: Second - (5 * Millisecond), out var sample));

        Assert.Null(sample.MsBetweenDisplayChange);
        Assert.Null(sample.MsUntilDisplayed);
    }

    [Fact]
    public void A_display_time_that_does_not_follow_the_one_before_gives_no_interval()
    {
        var frame = Frame(Second, displayedNs: Second + (8 * Millisecond));

        Assert.True(LayerFrameMapper.TryMap(Game, frame, null, previousDisplayedNs: Second + (8 * Millisecond), out var same));
        Assert.True(LayerFrameMapper.TryMap(Game, frame, null, previousDisplayedNs: Second + (9 * Millisecond), out var earlier));

        Assert.Null(same.MsBetweenDisplayChange);
        Assert.Null(earlier.MsBetweenDisplayChange);
        Assert.Equal(8, same.MsUntilDisplayed);
    }

    [Fact]
    public void Without_present_timing_the_display_side_metrics_are_absent()
    {
        // What today's layer sends: zero in both fields.
        var sample = Map(Frame(Second));

        Assert.Null(sample.MsUntilDisplayed);
        Assert.Null(sample.MsUntilRenderComplete);
        Assert.Null(sample.MsBetweenDisplayChange);
    }

    [Fact]
    public void With_present_timing_the_display_side_metrics_count_from_the_present_call()
    {
        var sample = Map(Frame(Second, displayedNs: Second + (11 * Millisecond) + 250_000, renderCompleteNs: Second + (3 * Millisecond) + 500_000));

        Assert.Equal(11.25, sample.MsUntilDisplayed);
        Assert.Equal(3.5, sample.MsUntilRenderComplete);

        // One frame alone has nothing to be an interval to.
        Assert.Null(sample.MsBetweenDisplayChange);
    }

    [Fact]
    public void Each_display_side_time_is_a_measurement_of_its_own()
    {
        var displayed = Map(Frame(Second, displayedNs: Second + (8 * Millisecond)));
        var rendered = Map(Frame(Second, renderCompleteNs: Second + (2 * Millisecond)));

        Assert.Equal(8, displayed.MsUntilDisplayed);
        Assert.Null(displayed.MsUntilRenderComplete);
        Assert.Equal(2, rendered.MsUntilRenderComplete);
        Assert.Null(rendered.MsUntilDisplayed);
    }

    [Fact]
    public void A_gpu_that_finished_before_the_present_call_is_a_negative_span_not_a_huge_one()
    {
        var sample = Map(Frame(Second, renderCompleteNs: Second - (1 * Millisecond) - 500_000));

        Assert.Equal(-1.5, sample.MsUntilRenderComplete);
    }

    [Fact]
    public void Metrics_the_layer_never_measures_stay_absent()
    {
        var sample = Map(Frame(Second), LayerPresentMode.Fifo);

        Assert.Null(sample.MsPcLatency);
        Assert.Null(sample.MsGpuBusy);
        Assert.Null(sample.MsAnimationError);
        Assert.Null(sample.Dropped);
        Assert.Null(sample.FrameType);
    }

    [Fact]
    public void The_claim_names_what_frames_of_this_protocol_can_tell()
    {
        // The display change interval has no field of its own: two display times make one.
        Assert.Equal(
            FrameMetrics.CpuBusy | FrameMetrics.SwapChain | FrameMetrics.PresentMode | FrameMetrics.RenderComplete
            | FrameMetrics.UntilDisplayed | FrameMetrics.DisplayChange,
            LayerFrameMapper.Metrics);
    }

    [Fact]
    public void A_present_that_took_no_time_and_a_frame_without_cpu_time_are_plausible()
    {
        // The clock did not tick between two readings: equal times are in order.
        var frame = new LayerFrame(2, PresentStartNs: 2000, PresentEndNs: 2000, PreviousStartNs: 1000, PreviousEndNs: 2000, 0, 0, 1, 0);

        Assert.True(LayerFrameMapper.IsPlausible(frame));

        var sample = Map(frame);

        Assert.Equal(0, sample.MsInPresentApi);
        Assert.Equal(0, sample.MsCpuBusy);
        Assert.Equal(0.001, sample.MsBetweenPresents);
    }

    /// <summary>previous start, previous end, present start, present end.</summary>
    [Theory]
    [InlineData(0UL, 0UL, 2000UL, 2100UL)]       // no previous present: the first one of a swap chain
    [InlineData(0UL, 1100UL, 2000UL, 2100UL)]
    [InlineData(3000UL, 3100UL, 2000UL, 2100UL)] // this present before the previous one
    [InlineData(1000UL, 1100UL, 2000UL, 1999UL)] // left before it was entered
    [InlineData(1000UL, 999UL, 2000UL, 2100UL)]  // the previous one left before it was entered
    [InlineData(1000UL, 2001UL, 2000UL, 2100UL)] // the previous one still ran when this one was entered
    [InlineData(1000UL, 1100UL, 0UL, 0UL)]
    [InlineData(ulong.MaxValue, ulong.MaxValue, 5UL, 6UL)]
    public void A_frame_whose_times_are_out_of_order_is_not_mapped(ulong previousStart, ulong previousEnd, ulong presentStart, ulong presentEnd)
    {
        var frame = new LayerFrame(2, presentStart, presentEnd, previousStart, previousEnd, 0, 0, 1, 0);

        Assert.False(LayerFrameMapper.IsPlausible(frame));
        Assert.False(LayerFrameMapper.TryMap(Game, frame, LayerPresentMode.Fifo, out var sample));
        Assert.Equal(default, sample);
    }

    [Fact]
    public void What_the_display_side_fields_hold_does_not_decide_whether_a_frame_is_plausible()
    {
        // Reserved for a layer that measures them; this one must not start dropping frames then.
        var frame = Frame(Second, displayedNs: 5, renderCompleteNs: ulong.MaxValue) with { Flags = 0xffffffff, FrameNumber = 0 };

        Assert.True(LayerFrameMapper.IsPlausible(frame));
    }
}
