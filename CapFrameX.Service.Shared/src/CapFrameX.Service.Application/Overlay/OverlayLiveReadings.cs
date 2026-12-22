using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>What this PC reads now for the preview of a design.</summary>
/// <param name="Sample">The values that are there, and the frames of the game.</param>
/// <param name="Game">The game the frames are of; <c>null</c> without one.</param>
public sealed record OverlayLiveSample(OverlaySample Sample, string? Game);

/// <summary>
/// The readings of this PC for the preview of a design, while somebody looks at one: what the overlay would show in the
/// game, without an overlay and also without a game.
/// </summary>
/// <remarks>
/// <para>
/// A preview is a picture after a picture, each asked for by itself, so nobody says when it ends. Reading begins with the
/// first question and ends <see cref="Linger"/> after the last one. Until then exactly the sensors of the designs asked for
/// are leased, and the process list is watched, as for an overlay that is shown.
/// </para>
/// <para>
/// The values change once per <see cref="OverlayCoordinator.RefreshInterval"/>, as they do in the game; the charts take
/// every frame. Without a game that is all there is of them: nothing is made up. Thread-safe.
/// </para>
/// </remarks>
public sealed class OverlayLiveReadings : IDisposable
{
    /// <summary>How long the readings go on after the last question.</summary>
    public static readonly TimeSpan Linger = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan LookAfter = TimeSpan.FromSeconds(1);

    // The charts show five seconds, the counted frame rate and the stutter threshold look back further.
    private const double ChartSeconds = 10;

    private readonly CaptureProcessList _processes;
    private readonly CaptureOrchestrator _capture;
    private readonly Func<SensorHub> _hub;
    private readonly DemandRegistry _demand;
    private readonly Func<string, object?> _session;
    private readonly Func<IReadOnlyCollection<string>>? _game;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly OverlayFrameMetrics _metrics;

    private readonly Lock _gate = new();

    // Every key asked for lately, with the moment.
    private readonly Dictionary<string, long> _wanted = new(StringComparer.Ordinal);
    private readonly Queue<OverlayPreviewFrame> _frames = new();
    private readonly List<IDisposable> _leases = [];
    private readonly List<IDisposable> _sensorLeases = [];
    private IReadOnlyList<SensorDescriptor> _sensors = [];
    private SensorHub? _found;
    private OverlayReadings? _readings;
    private Dictionary<string, object> _values = [];
    private long? _composed;
    private ITimer? _ending;
    private int _watch;
    private int _processId;
    private string? _gpu;
    private bool _disposed;

    /// <summary>Creates it; nothing is read yet.</summary>
    /// <param name="processes">Knows the game.</param>
    /// <param name="capture">Hands its frames on.</param>
    /// <param name="hub">The sensors; asked for with the first question.</param>
    /// <param name="demand">Where the sensors are leased.</param>
    /// <param name="analysis">The analysis options, which set the rounding and what counts as stutter.</param>
    /// <param name="session">What the keys about the game, the capture and the system say.</param>
    /// <param name="time">The clock.</param>
    /// <param name="logger">Records sensors that cannot be found.</param>
    /// <param name="game">The keys the overlay's backend reads in the game.</param>
    public OverlayLiveReadings(
        CaptureProcessList processes,
        CaptureOrchestrator capture,
        Func<SensorHub> hub,
        DemandRegistry demand,
        AnalysisSettings analysis,
        Func<string, object?> session,
        TimeProvider? time = null,
        ILogger<OverlayLiveReadings>? logger = null,
        Func<IReadOnlyCollection<string>>? game = null)
    {
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        _demand = demand ?? throw new ArgumentNullException(nameof(demand));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _game = game;
        _metrics = new OverlayFrameMetrics(analysis);
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<OverlayLiveReadings>.Instance;
    }

    /// <summary>Whether anything is being read.</summary>
    public bool IsReading
    {
        get
        {
            lock (_gate)
            {
                return _ending is not null;
            }
        }
    }

    /// <summary>
    /// The readings as they are now. The first ones are few: the hardware is looked for with the first question, which may take
    /// seconds, and this does not wait for it.
    /// </summary>
    /// <param name="keys">The keys of the design.</param>
    public OverlayLiveSample Read(IReadOnlyCollection<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);

        Begin();

        var target = _processes.Current.Processes.FirstOrDefault(process => process.IsTarget);

        lock (_gate)
        {
            if (_disposed)
            {
                return new OverlayLiveSample(new OverlaySample(new Dictionary<string, object>(), []), null);
            }

            var now = _time.GetTimestamp();
            var known = _wanted.Count;

            foreach (var key in keys)
            {
                _wanted[key] = now;
            }

            var rebind = _wanted.Count != known || _readings is null;

            if ((target?.ProcessId ?? 0) != _processId)
            {
                _processId = target?.ProcessId ?? 0;
                _metrics.Reset();
                _frames.Clear();
                _composed = null;
            }

            // The GPU a process presents on is known with its first swap chain.
            if (target?.GpuName is { } gpu && gpu != _gpu)
            {
                _gpu = gpu;
                rebind = true;
            }

            if (rebind)
            {
                Bind();
            }

            if (_composed is not { } composed || _time.GetElapsedTime(composed, now) >= OverlayCoordinator.RefreshInterval)
            {
                _values = _readings!.Values(_metrics.Snapshot(), _session, now);
                _composed = now;
            }

            return new OverlayLiveSample(
                new OverlaySample(keys.Where(_values.ContainsKey).ToDictionary(key => key, key => _values[key], StringComparer.Ordinal), [.. _frames]),
                target?.Name);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }

        End();
    }

    private void Begin()
    {
        int watch;

        lock (_gate)
        {
            if (_disposed || _ending is not null)
            {
                return;
            }

            watch = ++_watch;
            _ending = _time.CreateTimer(_ => Forget(), null, LookAfter, LookAfter);
        }

        // Outside the lock: the registry tells the process list and the hub at once, on this thread.
        Hold([_processes.Acquire(), _capture.AddFrameListener(Add)], watch);

        _ = FindSensorsAsync(watch);
    }

    /// <summary>Lets go of the keys nobody asks for any more, and of everything with the last one.</summary>
    private void Forget()
    {
        lock (_gate)
        {
            var now = _time.GetTimestamp();
            var known = _wanted.Count;

            foreach (var (key, asked) in _wanted.ToArray())
            {
                if (_time.GetElapsedTime(asked, now) >= Linger)
                {
                    _wanted.Remove(key);
                }
            }

            if (_wanted.Count == known)
            {
                return;
            }

            if (_wanted.Count > 0)
            {
                Bind();

                return;
            }
        }

        End();
    }

    private void End()
    {
        IDisposable[] leases;

        lock (_gate)
        {
            _watch++;
            _ending?.Dispose();
            _ending = null;
            leases = [.. _sensorLeases, .. _leases];
            _sensorLeases.Clear();
            _leases.Clear();
            _wanted.Clear();
            _frames.Clear();
            _metrics.Reset();
            _found = null;
            _readings = null;
            _composed = null;
            _processId = 0;
            _gpu = null;
        }

        Release(leases);
    }

    private void Hold(IReadOnlyList<IDisposable> leases, int watch)
    {
        lock (_gate)
        {
            if (watch == _watch)
            {
                _leases.AddRange(leases);

                return;
            }
        }

        Release(leases);
    }

    private static void Release(IEnumerable<IDisposable> leases)
    {
        foreach (var lease in leases)
        {
            lease.Dispose();
        }
    }

    private void Add(FrameSample frame)
    {
        _metrics.Add(frame);

        var moment = frame.TimeInSeconds * 1000;

        lock (_gate)
        {
            // Another game, or a clock that began anew.
            if (_frames.Count > 0 && moment < _frames.Peek().TimeMs)
            {
                _frames.Clear();
            }

            _frames.Enqueue(new OverlayPreviewFrame(moment, frame.MsBetweenPresents, frame.MsBetweenDisplayChange ?? 0));

            while (moment - _frames.Peek().TimeMs > ChartSeconds * 1000)
            {
                _frames.Dequeue();
            }
        }
    }

    private async Task FindSensorsAsync(int watch)
    {
        try
        {
            var hub = _hub();
            var sensors = await hub.GetSensorsAsync();

            Hold([hub.AddReadListener(readings => Volatile.Read(ref _readings)?.Take(readings))], watch);

            lock (_gate)
            {
                if (watch != _watch)
                {
                    return;
                }

                _sensors = sensors;
                _found = hub;

                // Nobody has asked for a reading yet where the sensors were known already.
                if (_readings is not null)
                {
                    Bind();
                }
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "Overlay: the sensors could not be found; the preview shows the frames alone.");
        }
    }

    /// <summary>Reads what was leased just now, for the next picture and not for the next second.</summary>
    private async Task ReadAsync(SensorHub hub)
    {
        try
        {
            await hub.ReadNowAsync();

            lock (_gate)
            {
                _composed = null;
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "Overlay: the sensors could not be read for a preview.");
        }
    }

    /// <summary>Binds the keys that are asked for, and leases what they read. Under the lock.</summary>
    private void Bind()
    {
        var known = _readings?.Binding.SensorIds ?? [];
        var readings = new OverlayReadings(
            OverlayBinding.Create(_wanted.Keys, _sensors, _capture.Source.AvailableMetrics, _gpu, _game?.Invoke()),
            _time.TimestampFrequency,
            _readings);

        // The new leases first, so a sensor that both read is not let go in between.
        var leases = readings.Binding.SensorIds.Select(id => _demand.Acquire(DemandKeys.Sensor(id), OverlayCoordinator.RefreshInterval)).ToArray();

        Release(_sensorLeases);
        _sensorLeases.Clear();
        _sensorLeases.AddRange(leases);
        _composed = null;
        Volatile.Write(ref _readings, readings);

        if (_found is { } hub && readings.Binding.SensorIds.Except(known, StringComparer.Ordinal).Any())
        {
            _ = Task.Run(() => ReadAsync(hub));
        }
    }
}
