using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>
/// The overlay's numbers about the frames of the target: what the keys <c>fps</c>, <c>frametime</c>,
/// <c>cpuActiveTime</c> and their like show.
/// </summary>
/// <remarks>
/// <para>
/// The names and meanings are CapFrameX 1.x's (<c>OnlineMetricService</c>), whose designs use them, and so
/// is how far each looks back:
/// </para>
/// <list type="bullet">
/// <item>averages, percentiles and lows, the busy times and their deviation: the window of
/// <see cref="OnlineMetrics"/>, 20 seconds;</item>
/// <item>the share of stutter: five seconds;</item>
/// <item>the PC latency: one second, and nothing where most frames have none;</item>
/// <item>the animation error: the largest of half a second, with its sign - the mean of it is near zero
/// in any game.</item>
/// </list>
/// <para>
/// The current frame rate, frame time and display time are the mean over the last second, the time between
/// two refreshes; 1.x takes half of that. Thread-safe.
/// </para>
/// </remarks>
/// <param name="settings">The analysis options, which set the rounding and what counts as stutter.</param>
public sealed class OverlayFrameMetrics(AnalysisSettings settings)
{
    private const double StutterSeconds = 5;
    private const double CurrentSeconds = 1;
    private const double AnimationErrorSeconds = 0.5;

    /// <summary>The least share of frames that need a latency before there is one, as in 1.x.</summary>
    private const double LatencyShare = 0.4;

    /// <summary>1.x's bound for the animation error; beyond it something else went wrong.</summary>
    private const double LargestAnimationError = 1000;

    private const string FrameWarp = "frameWarp";

    private static readonly (string Key, EMetric Metric)[] WindowMetrics =
    [
        ("fps", EMetric.Average),
        ("fpsP1", EMetric.P1),
        ("fpsP0dot1", EMetric.P0dot1),
        ("fpsP0dot2", EMetric.P0dot2),
        ("fps1pctLow", EMetric.OnePercentLowAverage),
        ("fps0dot1pctLow", EMetric.ZerodotOnePercentLowAverage),
        ("fps0dot2pctLow", EMetric.ZerodotTwoPercentLowAverage),
    ];

    private static readonly EMetric[] Metrics = [.. WindowMetrics.Select(entry => entry.Metric)];

    // What the frame source has to deliver for a key; the rest every source has.
    private static readonly (string Key, FrameMetrics Metric)[] SourceMetrics =
    [
        ("displayTime", FrameMetrics.DisplayChange),
        ("gpuActiveTime", FrameMetrics.GpuBusy),
        ("gpuActiveDeviation", FrameMetrics.GpuBusy),
        ("cpuActiveTime", FrameMetrics.CpuBusy),
        ("pcLatency", FrameMetrics.PcLatency),
        ("animationError", FrameMetrics.AnimationError),
        (FrameWarp, FrameMetrics.FrameWarp),
    ];

    private readonly OnlineMetrics _online = new(settings);
    private readonly FrametimeStatisticProvider _statistics = new(settings);
    private readonly Lock _gate = new();

    // The frames of the long window with their running means, and those of the last five seconds.
    private readonly Queue<FrameSample> _window = new();
    private readonly Queue<FrameSample> _recent = new();
    private Mean _frameTime;
    private Mean _gpuBusy;
    private Mean _cpuBusy;
    private int _processId;
    private double _newest = double.NaN;

    /// <summary>Whether a key is one of these numbers, and the frame source delivers what it needs.</summary>
    /// <param name="key">The key.</param>
    /// <param name="available">What the frame source delivers.</param>
    public static bool Serves(string key, FrameMetrics available) =>
        key is "fpsCurrent" or "frametimeCurrent" or "frametime" or "stuttering"
        || WindowMetrics.Any(entry => entry.Key == key)
        || SourceMetrics.Any(entry => entry.Key == key && available.HasFlag(entry.Metric));

    /// <summary>A number of the snapshot as a design shows it: itself, or the text it stands for.</summary>
    /// <param name="key">The key.</param>
    /// <param name="number">Its number.</param>
    public static object Reading(string key, double number) =>
        key == FrameWarp ? (number > 0 ? "Detected" : "Not detected") : number;

    /// <summary>Adds a frame.</summary>
    /// <param name="frame">The frame.</param>
    public void Add(FrameSample frame)
    {
        _online.Add(frame);

        lock (_gate)
        {
            // As OnlineMetrics starts over: another game, or one that stood still.
            if (frame.ProcessId != _processId || frame.TimeInSeconds < _newest
                || frame.TimeInSeconds - _newest > OnlineMetrics.ResetGapSeconds)
            {
                ResetLocked();
                _processId = frame.ProcessId;
            }

            _newest = frame.TimeInSeconds;
            _window.Enqueue(frame);
            _recent.Enqueue(frame);
            Count(frame, 1);

            while (_newest - _window.Peek().TimeInSeconds > _online.WindowSeconds)
            {
                Count(_window.Dequeue(), -1);
            }

            while (_newest - _recent.Peek().TimeInSeconds > StutterSeconds)
            {
                _recent.Dequeue();
            }
        }
    }

    /// <summary>Forgets the frames: another target, or none.</summary>
    public void Reset()
    {
        _online.Reset();

        lock (_gate)
        {
            ResetLocked();
        }
    }

    /// <summary>The numbers as they are, by key; a number there is none of is missing.</summary>
    public Dictionary<string, double> Snapshot()
    {
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        var live = _online.Snapshot();
        var window = _online.Get(Metrics);

        Add("fpsCurrent", live.Current);
        Add("frametimeCurrent", live.FrameTime);

        for (var index = 0; index < WindowMetrics.Length; index++)
        {
            Add(WindowMetrics[index].Key, window[index]);
        }

        lock (_gate)
        {
            Add("frametime", _frameTime.Value);
            Add("gpuActiveTime", _gpuBusy.Value);
            Add("cpuActiveTime", _cpuBusy.Value);

            if (_frameTime.Value is { } frameTime && _gpuBusy.Value is { } gpuBusy)
            {
                Add("gpuActiveDeviation", Math.Round(Math.Abs((gpuBusy - frameTime) / frameTime * 100), MidpointRounding.AwayFromZero));
            }

            Add("stuttering", Stuttering());
            Add("displayTime", Since(CurrentSeconds).Select(frame => Time(frame.MsBetweenDisplayChange)).Average());
            Add("pcLatency", Latency());
            Add("animationError", AnimationError());
            // One frame with warp markers decides the second, as in 1.x: frames without them prove nothing.
            Add(FrameWarp, Since(CurrentSeconds).Max(frame => frame.FrameWarpDetected is { } warped ? (warped ? 1d : 0d) : (double?)null));
        }

        return values;

        void Add(string key, double? value)
        {
            if (value is { } number && double.IsFinite(number))
            {
                values[key] = Math.Round(number, 2, MidpointRounding.AwayFromZero);
            }
        }
    }

    /// <summary>The share of time spent in frames that took far longer than the others, in per cent.</summary>
    private double? Stuttering()
    {
        var times = _recent.Select(frame => Time(frame.MsBetweenPresents)).OfType<double>().ToList();

        return times.Count > 0 ? _statistics.GetOnlineStutteringTimePercentage(times, settings.StutteringFactor) : null;
    }

    private double? Latency()
    {
        var frames = Since(CurrentSeconds).ToList();
        var latencies = frames.Select(frame => Time(frame.MsPcLatency)).OfType<double>().ToList();

        return latencies.Count > 0 && latencies.Count >= frames.Count * LatencyShare ? latencies.Average() : null;
    }

    private double? AnimationError()
    {
        double? largest = null;

        foreach (var frame in Since(AnimationErrorSeconds))
        {
            // Of two alike the later one, as in 1.x.
            if (frame.MsAnimationError is { } error && double.IsFinite(error) && Math.Abs(error) >= Math.Abs(largest ?? 0))
            {
                largest = error;
            }
        }

        return largest is { } found ? Math.Clamp(found, -LargestAnimationError, LargestAnimationError) : null;
    }

    private IEnumerable<FrameSample> Since(double seconds) => _recent.SkipWhile(frame => _newest - frame.TimeInSeconds > seconds);

    /// <summary>A time that can be one.</summary>
    private static double? Time(double? milliseconds) => milliseconds is { } value && value > 0 && double.IsFinite(value) ? value : null;

    private void Count(in FrameSample frame, int sign)
    {
        _frameTime.Count(Time(frame.MsBetweenPresents), sign);
        _gpuBusy.Count(Finite(frame.MsGpuBusy), sign);
        _cpuBusy.Count(Finite(frame.MsCpuBusy), sign);

        static double? Finite(double? value) => value is { } number && double.IsFinite(number) ? number : null;
    }

    private void ResetLocked()
    {
        _window.Clear();
        _recent.Clear();
        _frameTime = _gpuBusy = _cpuBusy = default;
        _newest = double.NaN;
    }

    /// <summary>A mean frames are added to and taken from.</summary>
    private struct Mean
    {
        private double _sum;
        private int _count;

        public readonly double? Value => _count > 0 ? _sum / _count : null;

        public void Count(double? value, int sign)
        {
            if (value is { } number)
            {
                _sum += sign * number;
                _count += sign;
            }
        }
    }
}
