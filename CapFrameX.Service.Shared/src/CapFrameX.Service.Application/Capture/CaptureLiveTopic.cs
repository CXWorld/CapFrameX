using CapFrameX.Service.Analysis;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Bridge;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// The capture's live data on the stream: the target's frame times as they arrive, and its live
/// numbers, in batches at <see cref="BatchesPerSecond"/>.
/// </summary>
/// <remarks>
/// A subscription keeps the process list watched - and so the frame source running and the target
/// subscribed - and computes the online metrics; nothing of it runs without one. The numbers are
/// computed five times a second at most, the frames go out with every batch.
/// </remarks>
/// <param name="capture">The orchestrator, which hands out the target's frames.</param>
/// <param name="processes">The process list, whose lease keeps the frames coming.</param>
/// <param name="settings">The analysis options, which set the rounding.</param>
/// <param name="time">The clock of the batches.</param>
public sealed class CaptureLiveTopic(
    CaptureOrchestrator capture,
    CaptureProcessList processes,
    AnalysisSettings settings,
    TimeProvider? time = null) : ILiveTopic
{
    /// <summary>The topic's name on the stream.</summary>
    public const string TopicName = "capture.live";

    /// <summary>How many batches a second the topic sends.</summary>
    public const int BatchesPerSecond = 15;

    /// <summary>How often the live numbers are computed again.</summary>
    public static readonly TimeSpan MetricsInterval = TimeSpan.FromMilliseconds(200);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly CaptureOrchestrator _capture = capture;
    private readonly CaptureProcessList _processes = processes;
    private readonly AnalysisSettings _settings = settings;

    /// <inheritdoc />
    public string Name => TopicName;

    /// <inheritdoc />
    public IDisposable Subscribe(Action<object> publish)
    {
        ArgumentNullException.ThrowIfNull(publish);

        return new Subscription(this, publish);
    }

    private sealed class Subscription : IDisposable
    {
        private readonly CaptureLiveTopic _topic;
        private readonly Action<object> _publish;
        private readonly Lock _gate = new();
        private readonly List<double> _times = [];
        private readonly List<double> _frameTimes = [];
        private readonly OnlineMetrics _metrics;
        private readonly IDisposable _lease;
        private readonly IDisposable _listener;
        private readonly ITimer _timer;
        private CaptureLiveMetricsDto _lastMetrics;
        private long _lastMetricsAt;
        private int _processId;
        private bool _disposed;

        public Subscription(CaptureLiveTopic topic, Action<object> publish)
        {
            _topic = topic;
            _publish = publish;
            _metrics = new OnlineMetrics(topic._settings);
            _lastMetrics = _metrics.Snapshot();
            _lease = topic._processes.Acquire();
            _listener = topic._capture.AddFrameListener(OnFrame);

            var period = TimeSpan.FromSeconds(1.0 / BatchesPerSecond);
            _timer = topic._time.CreateTimer(_ => Flush(), null, period, period);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
            }

            _timer.Dispose();
            _listener.Dispose();
            _lease.Dispose();
        }

        private void OnFrame(FrameSample frame)
        {
            _metrics.Add(frame);

            lock (_gate)
            {
                if (frame.ProcessId != _processId)
                {
                    // Frames of the previous target that wait for the batch are of no use beside
                    // the new one's.
                    _times.Clear();
                    _frameTimes.Clear();
                    _processId = frame.ProcessId;
                }

                _times.Add(Math.Round(frame.TimeInSeconds, 5));
                _frameTimes.Add(Math.Round(frame.MsBetweenPresents, 3));
            }
        }

        private void Flush()
        {
            double[] times;
            double[] frameTimes;
            int processId;

            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                times = [.. _times];
                frameTimes = [.. _frameTimes];
                processId = _processId;
                _times.Clear();
                _frameTimes.Clear();
            }

            var now = _topic._time.GetTimestamp();

            if (_topic._time.GetElapsedTime(_lastMetricsAt, now) >= MetricsInterval)
            {
                _lastMetrics = _metrics.Snapshot();
                _lastMetricsAt = now;
            }

            var status = _topic._capture.Status;

            // Nothing new and nothing running: a batch would only say what the last one said.
            if (times.Length == 0 && status.State is not (CaptureStates.Capturing or CaptureStates.Delay))
            {
                return;
            }

            _publish(new CaptureLiveBatchDto(
                processId,
                times,
                frameTimes,
                _lastMetrics,
                _topic._capture.CaptureStartSeconds,
                status.State));
        }
    }
}
