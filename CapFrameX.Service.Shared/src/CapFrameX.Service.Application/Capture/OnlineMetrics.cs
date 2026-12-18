using CapFrameX.Service.Analysis;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// The live numbers of the target: a port of the part of CapFrameX 1.x's <c>OnlineMetricService</c>
/// the capture view shows.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The window is <see cref="WindowSeconds"/> of the target's frames, by their own time stamps
/// (1.x's <c>MetricInterval</c>, 20 s by default); average and 1% low come from it through
/// <see cref="OnlineFpsWindow"/>, so they equal the provider's numbers on the same frames.</item>
/// <item>The current frame rate and frame time are the mean over the last second, as the
/// CapFrameX renderers' frame rate entry is the mean since the last refresh.</item>
/// <item>A frame of another process, a frame older than the last, or a gap of more than two
/// seconds starts the window over, as 1.x resets it.</item>
/// </list>
/// Fed only while something watches the live numbers. Thread-safe.
/// </remarks>
/// <param name="settings">The analysis options, which set the rounding.</param>
/// <param name="windowSeconds">How long the window is.</param>
public sealed class OnlineMetrics(AnalysisSettings settings, double windowSeconds = 20)
{
    /// <summary>A gap without frames this long starts the window over.</summary>
    public const double ResetGapSeconds = 2;

    private readonly Lock _gate = new();
    private readonly Queue<(double Time, double FrameTime)> _window = new();
    private readonly OnlineFpsWindow _fps = new();
    private int _processId;
    private double _lastTime = double.NaN;
    private double _sum1s;
    private int _count1s;
    private readonly Queue<(double Time, double FrameTime)> _second = new();

    /// <summary>How long the window is.</summary>
    public double WindowSeconds { get; } = windowSeconds;

    /// <summary>Adds a frame.</summary>
    /// <param name="frame">The frame.</param>
    public void Add(in FrameSample frame)
    {
        lock (_gate)
        {
            if (frame.ProcessId != _processId || frame.TimeInSeconds < _lastTime
                || frame.TimeInSeconds - _lastTime > ResetGapSeconds)
            {
                ResetLocked();
                _processId = frame.ProcessId;
            }

            _lastTime = frame.TimeInSeconds;

            if (!(frame.MsBetweenPresents > 0) || !double.IsFinite(frame.MsBetweenPresents))
            {
                return;
            }

            _window.Enqueue((frame.TimeInSeconds, frame.MsBetweenPresents));

            while (_window.Count > 0 && frame.TimeInSeconds - _window.Peek().Time > WindowSeconds)
            {
                _window.Dequeue();
            }

            _second.Enqueue((frame.TimeInSeconds, frame.MsBetweenPresents));
            _sum1s += frame.MsBetweenPresents;
            _count1s++;

            // A frame that started a full second ago ended its interval before the last second.
            while (_second.Count > 0 && frame.TimeInSeconds - _second.Peek().Time >= 1.0 - 1E-6)
            {
                _sum1s -= _second.Dequeue().FrameTime;
                _count1s--;
            }
        }
    }

    /// <summary>Starts the window over.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            ResetLocked();
        }
    }

    /// <summary>The numbers as they are.</summary>
    public CaptureLiveMetricsDto Snapshot()
    {
        lock (_gate)
        {
            if (_window.Count == 0)
            {
                return new CaptureLiveMetricsDto(null, null, null, null, null, WindowSeconds, 0);
            }

            _fps.Load(_window.Select(entry => entry.FrameTime));

            var digits = settings.FpsValuesRoundingDigits;
            double? frameTime = _count1s > 0 ? _sum1s / _count1s : null;

            return new CaptureLiveMetricsDto(
                frameTime is { } ms ? Math.Round(1000 / ms, digits, MidpointRounding.AwayFromZero) : null,
                Clean(_fps.Get(EMetric.Average, digits)),
                Clean(_fps.Get(EMetric.OnePercentLowAverage, digits)),
                Clean(_fps.Get(EMetric.P1, digits)),
                frameTime is { } value ? Math.Round(value, 2, MidpointRounding.AwayFromZero) : null,
                WindowSeconds,
                _fps.Count);
        }
    }

    /// <summary>
    /// Metrics of the window beyond those of <see cref="Snapshot"/>, in the order they were asked
    /// for; <c>null</c> for each while the window is empty.
    /// </summary>
    /// <param name="metrics">Metrics <see cref="OnlineFpsWindow.Supports"/> answers.</param>
    public double?[] Get(IReadOnlyList<EMetric> metrics)
    {
        lock (_gate)
        {
            if (_window.Count == 0)
            {
                return new double?[metrics.Count];
            }

            _fps.Load(_window.Select(entry => entry.FrameTime));

            return [.. metrics.Select(metric => Clean(_fps.Get(metric, settings.FpsValuesRoundingDigits)))];
        }
    }

    private void ResetLocked()
    {
        _window.Clear();
        _second.Clear();
        _sum1s = 0;
        _count1s = 0;
        _lastTime = double.NaN;
    }

    private static double? Clean(double value) => double.IsFinite(value) ? value : null;
}
