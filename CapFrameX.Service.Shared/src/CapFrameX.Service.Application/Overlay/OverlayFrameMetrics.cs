using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>
/// The overlay's numbers about the frames of the target: what the keys <c>fps</c>, <c>frametime</c>,
/// <c>cpuActiveTime</c> and their like show.
/// </summary>
/// <remarks>
/// The names and meanings are CapFrameX 1.x's, whose designs use them: the averages and lows run over
/// the window of <see cref="OnlineMetrics"/>, the current frame rate and frame time are the mean over
/// the last second, the time between two refreshes. Thread-safe.
/// </remarks>
/// <param name="settings">The analysis options, which set the rounding.</param>
public sealed class OverlayFrameMetrics(AnalysisSettings settings)
{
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
    private static readonly (string Key, FrameMetrics Metric, Func<FrameSample, double?> Value)[] FrameColumns =
    [
        ("displayTime", FrameMetrics.DisplayChange, frame => frame.MsBetweenDisplayChange),
        ("gpuActiveTime", FrameMetrics.GpuBusy, frame => frame.MsGpuBusy),
        ("cpuActiveTime", FrameMetrics.CpuBusy, frame => frame.MsCpuBusy),
        ("pcLatency", FrameMetrics.PcLatency, frame => frame.MsPcLatency),
        ("animationError", FrameMetrics.AnimationError, frame => frame.MsAnimationError is { } error ? Math.Abs(error) : null),
    ];

    private readonly OnlineMetrics _online = new(settings);
    private readonly Lock _gate = new();
    private readonly Queue<(double Time, double?[] Values)> _columns = new();
    private readonly double[] _sums = new double[FrameColumns.Length];
    private readonly int[] _counts = new int[FrameColumns.Length];
    private int _processId;

    /// <summary>Whether a key is one of these numbers, and the frame source delivers what it needs.</summary>
    /// <param name="key">The key.</param>
    /// <param name="available">What the frame source delivers.</param>
    public static bool Serves(string key, FrameMetrics available) =>
        key is "fpsCurrent" or "frametimeCurrent" or "frametime"
        || WindowMetrics.Any(entry => entry.Key == key)
        || FrameColumns.Any(entry => entry.Key == key && available.HasFlag(entry.Metric));

    /// <summary>Adds a frame.</summary>
    /// <param name="frame">The frame.</param>
    public void Add(FrameSample frame)
    {
        _online.Add(frame);

        lock (_gate)
        {
            if (frame.ProcessId != _processId)
            {
                ResetLocked();
                _processId = frame.ProcessId;
            }

            var values = new double?[FrameColumns.Length];
            var any = false;

            for (var column = 0; column < values.Length; column++)
            {
                if (FrameColumns[column].Value(frame) is { } value && double.IsFinite(value))
                {
                    values[column] = value;
                    _sums[column] += value;
                    _counts[column]++;
                    any = true;
                }
            }

            if (any)
            {
                _columns.Enqueue((frame.TimeInSeconds, values));
            }

            while (_columns.Count > 0 && frame.TimeInSeconds - _columns.Peek().Time > _online.WindowSeconds)
            {
                var (_, old) = _columns.Dequeue();

                for (var column = 0; column < old.Length; column++)
                {
                    if (old[column] is { } value)
                    {
                        _sums[column] -= value;
                        _counts[column]--;
                    }
                }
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

        Add("frametime", window[0] is > 0 and { } average ? Math.Round(1000 / average, 2, MidpointRounding.AwayFromZero) : null);

        lock (_gate)
        {
            for (var column = 0; column < FrameColumns.Length; column++)
            {
                Add(FrameColumns[column].Key, _counts[column] > 0 ? Math.Round(_sums[column] / _counts[column], 2) : null);
            }
        }

        return values;

        void Add(string key, double? value)
        {
            if (value is { } number && double.IsFinite(number))
            {
                values[key] = number;
            }
        }
    }

    private void ResetLocked()
    {
        _columns.Clear();
        Array.Clear(_sums);
        Array.Clear(_counts);
    }
}
