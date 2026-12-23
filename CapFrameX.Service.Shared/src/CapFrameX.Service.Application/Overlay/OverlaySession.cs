using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>
/// What is read while one design is shown, from its first refresh to its last: the leases, the
/// binding and the timer.
/// </summary>
internal sealed class OverlaySession : IDisposable
{
    private readonly OverlayCoordinator _owner;
    private OverlayDesign _design;
    private readonly IOverlayBackend _backend;
    private readonly CaptureOrchestrator _capture;
    private readonly Func<SensorHub> _hub;
    private readonly DemandRegistry _demand;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Refreshes after which the process list has had the time to find a game.</summary>
    private const int SettledAfter = 3;

    private readonly OverlayFrameMetrics _frames;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _ending = new();
    private readonly List<IDisposable> _leases = [];
    private readonly List<IDisposable> _sensorLeases = [];
    private IDisposable? _listener;
    private IReadOnlyList<SensorDescriptor> _sensors = [];
    private OverlayReadings _readings;
    private string? _gpu;
    private int _targetProcessId;
    private ITimer? _timer;
    private int _refreshing;
    private int _refreshes;
    private bool _disposed;

    /// <summary>
    /// Takes what a shown overlay needs but the sensors, which are found later. From a session before it,
    /// which has not ended yet, it takes over the frames: another design of the same game goes on with
    /// its frame rates, where a new count would show none for a second and a young average after that.
    /// </summary>
    public OverlaySession(
        OverlayCoordinator owner,
        OverlayDesign design,
        IOverlayBackend backend,
        CaptureProcessList processes,
        CaptureOrchestrator capture,
        Func<SensorHub> hub,
        DemandRegistry demand,
        AnalysisSettings analysis,
        TimeProvider time,
        ILogger logger,
        OverlaySession? before,
        OverlayHeadStart? known = null)
    {
        _owner = owner;
        _design = design;
        _backend = backend;
        _capture = capture;
        _hub = hub;
        _demand = demand;
        _time = time;
        _logger = logger;
        _sensors = known?.Sensors ?? [];
        _gpu = known?.Gpu;
        _readings = Bind(known?.Readings);

        _leases.Add(demand.Acquire(DemandKeys.Overlay));
        _leases.Add(processes.Acquire());

        if (before?.HandOverFrames() is { } taken)
        {
            (_frames, _targetProcessId, _listener) = taken;
        }
        else
        {
            // An overlay that is switched on in a running game has its frame rates at once, as in 1.x, where something else
            // - the capture hotkey, a view - had the frames of that game read already.
            _targetProcessId = owner.TargetProcess?.ProcessId ?? 0;
            _frames = new OverlayFrameMetrics(analysis);
            _listener = capture.AddFrameListener(_frames.Add, _targetProcessId);
        }
    }

    /// <summary>What the sensors read.</summary>
    public OverlayReadings Readings => Volatile.Read(ref _readings);

    /// <summary>Keys of the design nothing on this machine reads.</summary>
    public IReadOnlyList<string> UnboundKeys => Volatile.Read(ref _readings).Binding.UnboundKeys;

    /// <summary>Starts the refreshes and looks for the sensors.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _timer = _time.CreateTimer(
                _ => _ = RefreshAsync(),
                null,
                OverlayCoordinator.RefreshInterval,
                OverlayCoordinator.RefreshInterval);
        }

        _ = FindSensorsAsync();
    }

    /// <summary>Publishes the values as they are. One at a time: a refresh that finds one running is left out.</summary>
    public async Task RefreshAsync()
    {
        if (Interlocked.Exchange(ref _refreshing, 1) == 1)
        {
            return;
        }

        try
        {
            if (_disposed)
            {
                return;
            }

            var target = _owner.TargetProcess;
            var processId = target?.ProcessId ?? 0;

            if (processId != _targetProcessId)
            {
                _targetProcessId = processId;
                _frames.Reset();
            }

            // The GPU a process presents on is known with its first swap chain.
            if (target?.GpuName is { } gpu && gpu != _gpu)
            {
                _gpu = _owner.Gpu = gpu;
                Rebind();
            }

            if (++_refreshes == SettledAfter)
            {
                await _owner.FollowTargetAsync(settled: true);
            }

            await _owner.PlaceAsync();
            await _backend.PublishValuesAsync(
                Volatile.Read(ref _readings).Compose(_frames.Snapshot(), _owner.SessionValue, _time.GetTimestamp()),
                _ending.Token);
        }
        catch (OperationCanceledException)
        {
            // Ended meanwhile.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "Overlay: the values could not be published.");
        }
        finally
        {
            Volatile.Write(ref _refreshing, 0);
        }
    }

    /// <summary>Lets go of everything.</summary>
    public void Dispose()
    {
        IDisposable[] leases;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _timer?.Dispose();
            leases = [.. _sensorLeases, .. _leases, .. _listener is { } listener ? [listener] : Array.Empty<IDisposable>()];
            _sensorLeases.Clear();
            _leases.Clear();
            _listener = null;
        }

        _ending.Cancel();

        foreach (var lease in leases)
        {
            lease.Dispose();
        }
    }

    /// <summary>Gives away the frames with the listener that counts them; nothing once the session has ended.</summary>
    private (OverlayFrameMetrics Frames, int ProcessId, IDisposable Listener)? HandOverFrames()
    {
        lock (_gate)
        {
            if (_listener is not { } listener)
            {
                return null;
            }

            _listener = null;

            return (_frames, _targetProcessId, listener);
        }
    }

    /// <summary>Asks for the sensors; on a first use the source looks for its hardware now.</summary>
    private async Task FindSensorsAsync()
    {
        try
        {
            var hub = _hub();
            var sensors = await hub.GetSensorsAsync(_ending.Token);

            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _leases.Add(hub.AddReadListener(readings => Volatile.Read(ref _readings).Take(readings)));
            }

            // Groups of cores have the cores of this processor from now on, and so other keys.
            if (await _owner.LayOutAsync(this) is { } laidOut)
            {
                Volatile.Write(ref _design, laidOut);
            }

            _sensors = sensors;
            Rebind();
            await hub.ReadNowAsync();
            await RefreshAsync();
            _owner.Announce();
        }
        catch (OperationCanceledException)
        {
            // Ended meanwhile.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "Overlay: the sensors could not be found; the design shows the frames alone.");
        }
    }

    private OverlayReadings Bind(OverlayReadings? before) => new(
        OverlayBinding.Create(Volatile.Read(ref _design).Keys, _sensors, _capture.Source.AvailableMetrics, _gpu, _backend.GameReadings),
        _time.TimestampFrequency,
        before);

    /// <summary>Binds again and leases what the new binding reads.</summary>
    private void Rebind()
    {
        var readings = Bind(Volatile.Read(ref _readings));
        IDisposable[] previous;

        // The new leases first, so a sensor both bindings read is not let go in between.
        var leases = readings.Binding.SensorIds
            .Select(id => _demand.Acquire(DemandKeys.Sensor(id), OverlayCoordinator.RefreshInterval))
            .ToArray();

        lock (_gate)
        {
            if (_disposed)
            {
                previous = leases;
            }
            else
            {
                previous = [.. _sensorLeases];
                _sensorLeases.Clear();
                _sensorLeases.AddRange(leases);
                Volatile.Write(ref _readings, readings);
            }
        }

        foreach (var lease in previous)
        {
            lease.Dispose();
        }

        _logger.LogInformation(
            "Overlay: {Design} reads {Sensors} sensors of this machine; {Unbound} of its keys have no source here.",
            _design.Name,
            readings.Binding.SensorIds.Count,
            readings.Binding.UnboundKeys.Count);
    }
}
