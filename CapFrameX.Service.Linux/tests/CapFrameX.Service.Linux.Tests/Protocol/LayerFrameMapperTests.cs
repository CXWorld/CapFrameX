using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Linux.Capture.Protocol;

namespace CapFrameX.Service.Linux.Tests.Protocol;

/// <summary>
/// Pins down how the layer's absolute nanosecond stamps and its "zero means unmeasured"
/// convention become a platform-neutral frame.
/// </summary>
public sealed class LayerFrameMapperTests
{
    private static LayerFrameData Frame(ulong timestampNs, float frametimeMs = 16.6f) =>
        new(1, timestampNs, frametimeMs, 60f, 4711, 0, 0, 0, 0);

    [Fact]
    public void Time_stays_on_the_layers_monotonic_clock()
    {
        // The shared capture compares it with the time of the capture request, so the first frame
        // must not become zero. The first frame of a swap chain has no frame time to take off.
        var first = LayerFrameMapper.Map(Frame(5_000_000_000, frametimeMs: 0f));

        Assert.Equal(5d, first.TimeInSeconds, 9);
    }

    [Fact]
    public void A_frames_time_is_when_the_cpu_started_on_it_not_when_it_was_presented()
    {
        // The layer stamps the present call and reports the distance to the present before. The
        // frame started when the one before it was presented - what PresentMon reports as the CPU
        // start, and what the shared capture decides its first frame by.
        var frame = LayerFrameMapper.Map(Frame(5_500_000_000, frametimeMs: 20f));

        Assert.Equal(5.48d, frame.TimeInSeconds, 6);
        Assert.Equal(20d, frame.MsBetweenPresents, 5);
    }

    [Fact]
    public void Consecutive_frames_start_where_the_one_before_was_presented()
    {
        var second = LayerFrameMapper.Map(Frame(5_020_000_000, frametimeMs: 20f));
        var third = LayerFrameMapper.Map(Frame(5_030_000_000, frametimeMs: 10f));

        Assert.Equal(5.00d, second.TimeInSeconds, 6);
        Assert.Equal(5.02d, third.TimeInSeconds, 6);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(-4f)]
    public void A_frame_time_that_is_no_span_leaves_the_stamp_as_it_is(float frametimeMs)
    {
        Assert.Equal(5d, LayerFrameMapper.Map(Frame(5_000_000_000, frametimeMs)).TimeInSeconds, 9);
    }

    [Fact]
    public void A_stamp_after_weeks_of_uptime_keeps_its_sub_microsecond_resolution()
    {
        const ulong thirtyDays = 30UL * 24 * 3600 * 1_000_000_000;

        var first = LayerFrameMapper.Map(Frame(thirtyDays, frametimeMs: 0f));
        var second = LayerFrameMapper.Map(Frame(thirtyDays + 4_166_667, frametimeMs: 0f));

        Assert.Equal(0.004166667, second.TimeInSeconds - first.TimeInSeconds, 8);
    }

    [Fact]
    public void Cpu_side_frametime_and_process_are_carried_over()
    {
        var sample = LayerFrameMapper.Map(Frame(1_000_000_000, frametimeMs: 8.25f));

        Assert.Equal(4711, sample.ProcessId);
        Assert.Equal(8.25d, sample.MsBetweenPresents, 5);
    }

    [Fact]
    public void Without_present_timing_the_display_side_metrics_are_absent()
    {
        var sample = LayerFrameMapper.Map(Frame(1_000_000_000));

        Assert.Null(sample.MsBetweenDisplayChange);
        Assert.Null(sample.MsUntilRenderComplete);
        Assert.Null(sample.MsUntilDisplayed);
        Assert.Equal(FrameMetrics.None, LayerFrameMapper.MetricsFor(presentTimingSupported: false));
    }

    [Fact]
    public void With_present_timing_the_display_side_metrics_are_mapped()
    {
        var frame = new LayerFrameData(1, 1_000_000_000, 16.6f, 60f, 4711, 1_000_100_000, 3.5f, 4.25f, 16.7f);

        var sample = LayerFrameMapper.Map(frame);

        Assert.Equal(16.7d, sample.MsBetweenDisplayChange!.Value, 5);
        Assert.Equal(3.5d, sample.MsUntilRenderComplete!.Value, 5);
        Assert.Equal(4.25d, sample.MsUntilDisplayed!.Value, 5);
        Assert.Equal(
            FrameMetrics.DisplayChange | FrameMetrics.RenderComplete | FrameMetrics.UntilDisplayed,
            LayerFrameMapper.MetricsFor(presentTimingSupported: true));
    }

    [Fact]
    public void A_display_side_value_that_is_no_number_is_not_a_measurement()
    {
        var frame = new LayerFrameData(1, 1_000_000_000, 16.6f, 60f, 4711, 0, float.NaN, float.PositiveInfinity, -1f);

        var sample = LayerFrameMapper.Map(frame);

        Assert.Null(sample.MsUntilRenderComplete);
        Assert.Null(sample.MsUntilDisplayed);
        Assert.Null(sample.MsBetweenDisplayChange);
    }

    [Fact]
    public void Metrics_the_layer_never_measures_stay_absent()
    {
        var sample = LayerFrameMapper.Map(Frame(1_000_000_000));

        Assert.Null(sample.MsPcLatency);
        Assert.Null(sample.MsGpuBusy);
        Assert.Null(sample.MsCpuBusy);
        Assert.Null(sample.FrameType);
        Assert.Null(sample.PresentMode);
        Assert.Null(sample.SwapChainId);
    }
}
