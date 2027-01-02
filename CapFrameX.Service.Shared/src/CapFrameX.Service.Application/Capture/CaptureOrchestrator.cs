using System.Globalization;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Application.Power;
using CapFrameX.Service.Application.SystemInfo;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Application.Capture;

/// <summary>What a capture command came to.</summary>
/// <param name="Accepted">Whether it was carried out.</param>
/// <param name="Problem">Why not, in words; <c>null</c> when it was.</param>
/// <param name="Status">The status after it.</param>
public sealed record CaptureCommandResult(bool Accepted, string? Problem, CaptureStatusDto Status);

/// <summary>What one capture does differently from the settings.</summary>
/// <param name="CaptureTimeSeconds">How long it runs; 0 until it is stopped, <c>null</c> as set.</param>
/// <param name="StartDelaySeconds">How long it waits before; <c>null</c> as set.</param>
/// <param name="Comment">The comment its record gets.</param>
public sealed record CaptureOnce(double? CaptureTimeSeconds = null, double? StartDelaySeconds = null, string? Comment = null);

/// <summary>
/// The capture lifecycle: idle, armed, delay, capturing, processing - one capture at a time, the same
/// transitions for the API, the hotkey and the view.
/// </summary>
/// <remarks>
/// <para>
/// <b>Armed</b> means the target's frames arrive: the orchestrator subscribes to the target as soon as
/// there is one, so a capture starts at the request rather than after a frame source started up, and
/// the last <see cref="ArchiveLength"/> frames before the request are at hand. That is CapFrameX 1.x's
/// archive: PresentMon reports a frame after it was presented, so the frame in flight at the request
/// arrives after it.
/// </para>
/// <para>
/// A capture is cut by the frames' own clock, not by when they arrived: the start is the moment of
/// the request (after the delay), and the stop waits <see cref="GatherLateFrames"/> for the frames
/// that were still under way, and up to <see cref="GatherLateFramesLimit"/> longer while its end is not
/// there, as 1.x does. <see cref="CaptureWindow"/> then cuts them, the run goes into the
/// <see cref="RunHistory"/> and is stored by the <see cref="ICaptureRecordWriter"/>.
/// </para>
/// <para>
/// The frames of a target can end: the game exits, or the frame source is gone
/// (<see cref="IFrameSource.Availability"/>). A capture that runs then stops with what it has and says so, and the target is
/// subscribed to again as soon as the source is back and lists it.
/// </para>
/// <para>
/// Sensors are another part's (<see cref="ICaptureSensorLog"/>): where the host has one and the
/// user logs sensors, it is told when a capture has become possible, started with the capture and
/// stopped with the run's place on the frames' clock, so its values come back on the run's time
/// line. It is stopped for every capture it was started for, whatever became of the capture and of
/// the setting meanwhile, because it reads hardware until then.
/// </para>
/// </remarks>
public sealed class CaptureOrchestrator : IAsyncDisposable
{
    /// <summary>Frames kept from before a capture starts.</summary>
    public const int ArchiveLength = 500;

    /// <summary>How long a stopped capture keeps taking frames that are still under way.</summary>
    public static readonly TimeSpan GatherLateFrames = TimeSpan.FromMilliseconds(2500);

    /// <summary>
    /// How much longer it waits while no frame from after the end has arrived, which shows that none is missing. PresentMon's
    /// frames arrive in waves about a second apart, some up to 4 s late at 60 fps. A game that shows no frame any more takes all of it.
    /// </summary>
    public static readonly TimeSpan GatherLateFramesLimit = TimeSpan.FromMilliseconds(2500);

    /// <summary>
    /// The same when the service ends: it waits for the first frame from after the stop, and no longer than this. Windows gives
    /// a program five seconds at the end of the session, for everything (Windows service plan 2.3).
    /// </summary>
    public static readonly TimeSpan GatherAtTheEnd = TimeSpan.FromSeconds(1);

    /// <summary>Lines the capture log keeps.</summary>
    public const int LogLength = 50;

    private readonly IFrameSource _source;
    private readonly CaptureProcessList _processes;
    private readonly RunHistory _history;
    private readonly ICaptureSettings _settings;
    private readonly ICaptureRecordWriter _writer;
    private readonly ProcessCatalog _catalog;
    private readonly IBridgeEventPublisher _events;
    private readonly ICaptureSensorLog? _sensorLog;
    private readonly PowerMeasurement? _power;
    private readonly CaptureSounds? _sounds;
    private readonly SystemInformation? _system;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    private readonly Lock _gate = new();
    private readonly Queue<FrameSample> _archive = new(ArchiveLength);
    private readonly LinkedList<CaptureLogEntryDto> _log = new();
    private readonly List<Action<FrameSample>> _frameListeners = [];
    private Action<FrameSample>[] _listenerSnapshot = [];

    private string _state = CaptureStates.Idle;
    private CaptureTargetDto? _target;
    private Subscription? _subscription;
    private List<FrameSample>? _buffer;
    private CaptureTargetDto? _captureTarget;
    private CaptureOnce? _once;
    private Guid? _lastRecord;
    private (string? Name, string? Driver) _captureGpu;
    private long _startTimestamp;
    private double _startSeconds;
    private double _definedSeconds;
    private long _delayEndTimestamp;
    private int _run;
    private string? _message;
    private string? _framesEnded;
    private int? _endedProcessId;
    private string? _publishedReason;
    private CancellationTokenSource? _delay;
    private ITimer? _autoStop;
    private Task _work = Task.CompletedTask;
    private Task? _sensorLogStart;
    private IDisposable? _powerLog;
    private long _framesReceived;
    private bool _disposed;

    // What a stopped capture waits for: a frame that started after its end, so that none is missing.
    private CaptureWindowRequest _window;
    private double? _firstFrameSeconds;
    private TaskCompletionSource _gathered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _closing = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Creates the orchestrator; it follows the target of <paramref name="processes"/>.</summary>
    public CaptureOrchestrator(
        IFrameSource source,
        CaptureProcessList processes,
        RunHistory history,
        ICaptureSettings settings,
        ICaptureRecordWriter writer,
        ProcessCatalog catalog,
        IBridgeEventPublisher events,
        TimeProvider? time = null,
        ILogger<CaptureOrchestrator>? logger = null,
        ICaptureSensorLog? sensorLog = null,
        CaptureSounds? sounds = null,
        SystemInformation? system = null,
        PowerMeasurement? power = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _writer = writer ?? throw new ArgumentNullException(nameof(writer));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _sensorLog = sensorLog;
        _sounds = sounds;
        _system = system;
        _power = power;
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<CaptureOrchestrator>.Instance;

        _processes.TargetChanged += OnTargetChanged;
        _processes.Changed += OnProcessesChanged;
        _history.Changed += history => _events.Publish(BridgeEventTypes.CaptureHistoryChanged, history);
        _settings.Changed += OnSettingsChanged;
    }

    /// <summary>Frames of the target received so far; for tests and diagnostics.</summary>
    public long FramesReceived => Interlocked.Read(ref _framesReceived);

    /// <summary>The source this orchestrator captures from.</summary>
    public FrameSourceInfo Source => _source.Info;

    /// <summary>The work under way - a delay, the processing of a stopped capture - for whoever has to wait for it.</summary>
    public Task Work
    {
        get
        {
            lock (_gate)
            {
                return _work;
            }
        }
    }

    /// <summary>Where the capture stands.</summary>
    public CaptureStatusDto Status
    {
        get
        {
            lock (_gate)
            {
                return Describe();
            }
        }
    }

    /// <summary>When the running capture started, on the frames' clock; <c>null</c> without one.</summary>
    public double? CaptureStartSeconds
    {
        get
        {
            lock (_gate)
            {
                return _state is CaptureStates.Capturing or CaptureStates.Processing ? _startSeconds : null;
            }
        }
    }

    /// <summary>The capture log, oldest first.</summary>
    public IReadOnlyList<CaptureLogEntryDto> Log
    {
        get
        {
            lock (_gate)
            {
                return [.. _log];
            }
        }
    }

    /// <summary>Raised with every change of the status, outside the lock.</summary>
    public event Action<CaptureStatusDto>? StatusChanged;

    /// <summary>
    /// Hands every frame of the target to a listener - the live metrics, the live stream - until the
    /// returned handle is disposed. Called on the thread that reads the frame source; keep it short.
    /// </summary>
    /// <param name="listener">Receives each frame.</param>
    /// <param name="recentOf">
    /// A process whose latest frames, up to the 500 kept for a capture, the listener receives before this returns; none where
    /// they stopped arriving. No frame is left out or doubled between those and the ones that follow.
    /// </param>
    public IDisposable AddFrameListener(Action<FrameSample> listener, int? recentOf = null)
    {
        ArgumentNullException.ThrowIfNull(listener);

        lock (_gate)
        {
            // Under the lock, so that the thread that reads the source cannot come in between with a later frame.
            if (recentOf is { } processId && _archive.Count > 0
                && Seconds(_time.GetTimestamp()) - _archive.Last().TimeInSeconds <= GatherLateFrames.TotalSeconds)
            {
                foreach (var frame in _archive.Where(frame => frame.ProcessId == processId))
                {
                    listener(frame);
                }
            }

            _frameListeners.Add(listener);
            _listenerSnapshot = [.. _frameListeners];
        }

        return new Removal(() =>
        {
            lock (_gate)
            {
                _frameListeners.Remove(listener);
                _listenerSnapshot = [.. _frameListeners];
            }
        });
    }

    /// <summary>The record of the last capture that was stored; <c>null</c> before the first, and where the database did not take it.</summary>
    public Guid? LastRecord
    {
        get
        {
            lock (_gate)
            {
                return _lastRecord;
            }
        }
    }

    /// <summary>Starts a capture of the target, after the start delay if one is set.</summary>
    /// <param name="once">What this one does differently from the settings.</param>
    public Task<CaptureCommandResult> StartAsync(CaptureOnce? once = null)
    {
        CaptureCommandResult result;
        var began = false;

        lock (_gate)
        {
            if (Refuse() is { } problem)
            {
                return Task.FromResult(new CaptureCommandResult(false, problem, Describe()));
            }

            _once = once;
            var settings = CaptureSettings();
            _captureTarget = _target;
            _definedSeconds = settings.CaptureTimeSeconds;
            _run = _history.NextIndex();
            _processes.HoldTarget(true);

            if (settings.StartDelaySeconds > 0)
            {
                _state = CaptureStates.Delay;
                _delay = new CancellationTokenSource();
                _delayEndTimestamp = _time.GetTimestamp() + (long)(settings.StartDelaySeconds * _time.TimestampFrequency);
                _work = DelayThenBeginAsync(TimeSpan.FromSeconds(settings.StartDelaySeconds), _delay.Token);
                AddLog($"Capture delay of {Seconds(settings.StartDelaySeconds)} started", "info");
            }
            else
            {
                Begin(settings);
                began = true;
            }

            result = new CaptureCommandResult(true, null, Describe());
        }

        Publish();

        if (began)
        {
            _sounds?.Play(CaptureSound.CaptureStarted);
        }

        return Task.FromResult(result);
    }

    /// <summary>Stops the running capture, or cancels a capture that waits out its delay.</summary>
    public Task<CaptureCommandResult> StopAsync() => StopAsync(automatic: false);

    /// <summary>What the capture hotkey does: start when armed, stop or cancel otherwise.</summary>
    public Task<CaptureCommandResult> ToggleAsync()
    {
        string state;

        lock (_gate)
        {
            state = _state;
        }

        return state is CaptureStates.Capturing or CaptureStates.Delay ? StopAsync() : StartAsync();
    }

    /// <summary>
    /// The service ends: takes no new capture, stops the one that runs as a hotkey would, and returns when it is stored.
    /// </summary>
    public async Task CloseAsync()
    {
        lock (_gate)
        {
            _closing.TrySetResult();
        }

        // Nothing to do where none runs.
        await StopAsync(automatic: false);
        await Work;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        Subscription? subscription;
        Task? sensorLog;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _processes.TargetChanged -= OnTargetChanged;
            _processes.Changed -= OnProcessesChanged;
            _settings.Changed -= OnSettingsChanged;
            _delay?.Cancel();
            _autoStop?.Dispose();
            subscription = _subscription;
            _subscription = null;
            sensorLog = _sensorLogStart;
            _sensorLogStart = null;
            _powerLog?.Dispose();
            _powerLog = null;
        }

        // A capture that is cut off by the shutdown: its sensors are not read on.
        await StopSensorLogAsync(sensorLog, null);

        if (subscription is not null)
        {
            await subscription.DisposeAsync();
        }
    }

    private Task<CaptureCommandResult> StopAsync(bool automatic)
    {
        CaptureCommandResult result;
        var stopped = false;

        lock (_gate)
        {
            if (_state == CaptureStates.Delay)
            {
                _delay?.Cancel();
                _delay = null;
                _state = _subscription is null ? CaptureStates.Idle : CaptureStates.Armed;
                _captureTarget = null;
                _processes.HoldTarget(false);
                _message = "Capture canceled.";
                AddLog("Capture canceled", "info");
                result = new CaptureCommandResult(true, null, Describe());
            }
            else if (_state != CaptureStates.Capturing)
            {
                return Task.FromResult(new CaptureCommandResult(false, "No capture is running.", Describe()));
            }
            else
            {
                var elapsed = _time.GetElapsedTime(_startTimestamp).TotalSeconds;
                _autoStop?.Dispose();
                _autoStop = null;
                _state = CaptureStates.Processing;
                _window = new CaptureWindowRequest(_startSeconds, elapsed, _definedSeconds);
                _gathered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                AddLog(automatic ? "Capture time reached" : "Capture stopped", "info");
                _work = ProcessAsync(_window);
                result = new CaptureCommandResult(true, null, Describe());
                stopped = true;
            }
        }

        Publish();

        if (stopped)
        {
            _sounds?.Play(CaptureSound.CaptureStopped);
        }

        return Task.FromResult(result);
    }

    /// <summary>Why a capture cannot start now; <c>null</c> when it can. Called under the lock.</summary>
    private string? Refuse()
    {
        if (_disposed || _closing.Task.IsCompleted)
        {
            return "The capture is shutting down.";
        }

        if (!_source.Availability.IsAvailable)
        {
            return _source.Availability.Reason ?? "This service cannot capture.";
        }

        return _state switch
        {
            CaptureStates.Delay or CaptureStates.Capturing => "A capture is already running.",
            CaptureStates.Processing => "The last capture is still being processed.",
            _ when _target is null => NoTargetReason(),
            _ when _subscription is null => "The target's frames do not arrive yet.",
            _ => null,
        };
    }

    private string NoTargetReason()
    {
        var current = _processes.Current;

        if (!current.Watching)
        {
            return "No process is being watched; open the capture view or register the capture hotkey.";
        }

        return current.Processes.Count(process => !process.Ignored) > 1
            ? "Several processes present and none can be chosen automatically; pick one in the process list."
            : "No process is presenting.";
    }

    private async Task DelayThenBeginAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(delay, _time, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        lock (_gate)
        {
            if (_state != CaptureStates.Delay || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            _delay = null;
            Begin(CaptureSettings());
        }

        Publish();
        _sounds?.Play(CaptureSound.CaptureStarted);
    }

    /// <summary>The settings with what this one capture does differently. Called under the lock.</summary>
    private CaptureSettingsDto CaptureSettings() => _settings.Current is var settings && _once is { } once
        ? settings with { CaptureTimeSeconds = once.CaptureTimeSeconds ?? settings.CaptureTimeSeconds, StartDelaySeconds = once.StartDelaySeconds ?? settings.StartDelaySeconds }
        : settings;

    /// <summary>Starts recording. Called under the lock.</summary>
    private void Begin(CaptureSettingsDto settings)
    {
        _state = CaptureStates.Capturing;

        // Now, because a game that ends with the capture is not in the list any more when the record is made.
        var process = _processes.Current.Processes.FirstOrDefault(process => process.ProcessId == _captureTarget?.ProcessId);
        _captureGpu = (process?.GpuName, process?.GpuDriver);
        _startTimestamp = _time.GetTimestamp();
        _startSeconds = Seconds(_startTimestamp);
        _definedSeconds = settings.CaptureTimeSeconds;
        _buffer = new List<FrameSample>(Math.Max(ArchiveLength * 4, (int)(Math.Max(1, _definedSeconds) * 200)));
        _buffer.AddRange(_archive);
        _firstFrameSeconds = null;
        _message = null;
        _framesEnded = null;

        if (_definedSeconds > 0)
        {
            _autoStop = _time.CreateTimer(_ => _ = StopAsync(automatic: true), null, TimeSpan.FromSeconds(_definedSeconds), Timeout.InfiniteTimeSpan);
        }

        // Not on this thread, which holds the lock the frames are read under: the log asks the
        // sensor hub, and the hub's first answer waits for the hardware to be found.
        _sensorLogStart = settings.LogSensors && _sensorLog is not null ? Task.Run(StartSensorLogAsync) : null;
        _powerLog?.Dispose();
        _powerLog = _power?.Record();

        var name = _captureTarget?.ProcessName ?? "?";
        AddLog(_definedSeconds > 0
            ? $"Capturing {name} for {Seconds(_definedSeconds)}"
            : $"Capturing {name} until stopped", "info");
        _logger.LogInformation("Capture of {Process} (PID {ProcessId}) started.", name, _captureTarget?.ProcessId);
    }

    private async Task StartSensorLogAsync()
    {
        try
        {
            await _sensorLog!.StartAsync();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "The sensor log could not be started.");
        }
    }

    /// <summary>
    /// Stops the sensor log of a capture, if one was started for it, and returns its values for the run.
    /// </summary>
    /// <param name="started">The start of the log, or <c>null</c> when the capture logs no sensors.</param>
    /// <param name="cut">The run, or <c>null</c> when there is none to return values for.</param>
    private async Task<ISessionSensorData2?> StopSensorLogAsync(Task? started, CaptureWindowResult? cut)
    {
        if (started is null || _sensorLog is null)
        {
            return null;
        }

        try
        {
            // The start never throws; a stop that overtook it would leave the log running.
            await started;

            CaptureSensorWindow? window = cut is { Error: null, Frames.Count: > 0 }
                ? new CaptureSensorWindow(cut.FirstFrameSeconds, cut.Frames[^1].TimeInSeconds)
                : null;

            var result = await _sensorLog.StopAsync(window);

            if (result.Problem is { } problem)
            {
                _logger.LogWarning("Capture sensors: {Problem}", problem);

                lock (_gate)
                {
                    AddLog(problem, result.Data is null ? "warning" : "info");
                }
            }

            return result.Data;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "The sensor log could not be stopped.");

            return null;
        }
    }

    /// <summary>
    /// Lets the sensor log find its hardware now that a capture can start, so the first capture does
    /// not spend its first seconds on it.
    /// </summary>
    private void PrepareSensorLog()
    {
        if (_sensorLog is not { } log || !_settings.Current.LogSensors)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await log.PrepareAsync();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _logger.LogWarning(exception, "The sensor log could not be prepared.");
            }
        });
    }

    private void OnSettingsChanged(CaptureSettingsDto settings)
    {
        Publish();

        bool armed;

        lock (_gate)
        {
            armed = _state == CaptureStates.Armed;
        }

        // Sensor logging switched on beside a game that is already presenting.
        if (armed && settings.LogSensors)
        {
            PrepareSensorLog();
        }
    }

    private async Task ProcessAsync(CaptureWindowRequest window)
    {
        string? framesEnded;

        lock (_gate)
        {
            framesEnded = _framesEnded;
        }

        // Frames still under way at the stop arrive after it.
        if (framesEnded is null)
        {
            await GatherAsync();
        }

        List<FrameSample> frames;
        CaptureTargetDto? target;
        Task? sensorLog;
        IDisposable? powerLog;

        lock (_gate)
        {
            frames = _buffer ?? [];
            _buffer = null;
            target = _captureTarget;
            sensorLog = _sensorLogStart;
            _sensorLogStart = null;
            powerLog = _powerLog;
            _powerLog = null;
        }

        string message;
        string level;

        try
        {
            (message, level) = await FinishAsync(frames, target, window, sensorLog, powerLog);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(exception, "Processing the capture failed.");
            message = "Processing the capture failed: " + exception.Message;
            level = "error";

            // Wherever it failed: a log that is already stopped has nothing left to stop.
            await StopSensorLogAsync(sensorLog, null);
        }
        finally
        {
            powerLog?.Dispose();
        }

        if (framesEnded is not null)
        {
            message = $"{message.TrimEnd('.')}. It ended early: {framesEnded}";
            level = level == "error" ? level : "warning";
        }

        CaptureTargetDto? follow;

        lock (_gate)
        {
            _captureTarget = null;
            _state = _subscription is null ? CaptureStates.Idle : CaptureStates.Armed;
            _message = message;
            _processes.HoldTarget(false);
            AddLog(message, level);

            // The target may have changed while the capture held the old one.
            // One whose frames ended is left to the next refresh of the list, which knows whether it still runs.
            follow = _subscription?.ProcessId != _target?.ProcessId && _target?.ProcessId != _endedProcessId ? _target : null;
        }

        Publish();

        if (follow is not null || (_target is null && _subscription is not null))
        {
            await FollowTargetAsync(_target);
        }
    }

    /// <summary>Waits for the frames that were under way at the stop.</summary>
    private async Task GatherAsync()
    {
        Task gathered;

        lock (_gate)
        {
            gathered = _gathered.Task;
        }

        var late = Task.Delay(GatherLateFrames, _time);
        var limit = Task.Delay(GatherLateFrames + GatherLateFramesLimit, _time);

        if (await Task.WhenAny(Task.WhenAll(late, gathered), limit, _closing.Task) == _closing.Task)
        {
            await Task.WhenAny(limit, gathered, Task.Delay(GatherAtTheEnd, _time));
        }
    }

    /// <returns>What became of the capture, and whether that is as it should be: "info", or "warning".</returns>
    private async Task<(string Message, string Level)> FinishAsync(
        List<FrameSample> frames,
        CaptureTargetDto? target,
        CaptureWindowRequest request,
        Task? sensorLog,
        IDisposable? powerLog)
    {
        var cut = CaptureWindow.Cut(frames, request);
        var sensors = await StopSensorLogAsync(sensorLog, cut);

        if (cut.Error is { } error || target is null)
        {
            _logger.LogWarning("Capture produced no run: {Error}", cut.Error);

            return ("No run was saved: " + (cut.Error ?? "the capture had no target."), "warning");
        }

        if (cut.DroppedSwapChainFrames > 0)
        {
            _logger.LogInformation("Capture: {Count} frames of other swap chains were left out.", cut.DroppedSwapChainFrames);
        }

        var run = CaptureSessionBuilder.BuildRun(cut.Frames, _source.Info);
        run.SensorData2 = sensors;

        var duration = cut.Frames[^1].TimeInSeconds;
        AddPower(run, powerLog, cut.FirstFrameSeconds, duration);

        var captured = new CapturedRun(_time.GetUtcNow(), target.ProcessName, run, duration);
        var outcome = AddToHistory(captured);
        var settings = _settings.Current;
        var gameName = _catalog.GameName(target.ProcessName);
        var graphicsApi = CaptureSessionBuilder.GraphicsApi(cut.Frames);
        var presentation = CaptureSessionBuilder.PresentationMode(cut.Frames);
        var summary = $"{Seconds(duration)} · {cut.Frames.Count.ToString("N0", CultureInfo.InvariantCulture)} frames";

        (string? Name, string? Driver) gpu;
        string? comment;

        lock (_gate)
        {
            gpu = _captureGpu;
            comment = _once?.Comment;
        }

        var machine = _system is null ? null : await _system.DescribeAsync(gpu.Name, gpu.Driver);
        // A run the history did not take is in no aggregation.
        var writeSingle = outcome is null || !(settings.UseRunHistory && settings.Aggregate && settings.SaveAggregationOnly);
        StoredCapture? stored = null;
        string? problem = null;

        if (writeSingle)
        {
            stored = await _writer.WriteAsync(new CaptureRecordRequest(
                target.ProcessName, gameName, [run], captured.CapturedAt, Comment: comment, Machine: machine, GraphicsApi: graphicsApi, PresentationMode: presentation));
            problem = stored?.Problem;

            lock (_gate)
            {
                _lastRecord = stored?.RecordId;
            }

            if (stored?.FilePath is { } file && outcome?.Index > 0)
            {
                _history.SetFileName(outcome.Index, Path.GetFileName(file));
            }
        }

        if (outcome?.AggregatedRuns is { } aggregated)
        {
            var together = await _writer.WriteAsync(new CaptureRecordRequest(
                target.ProcessName, gameName, [.. aggregated.Select(entry => entry.Run)], captured.CapturedAt,
                Machine: machine, GraphicsApi: graphicsApi, PresentationMode: presentation));
            problem ??= together?.Problem;

            if (together?.FilePath is { } file)
            {
                _history.SetAggregatedFileName(Path.GetFileName(file));
            }

            lock (_gate)
            {
                AddLog(outcome.Message, "info");
            }
        }
        else if (outcome?.Index > 0 && outcome.Message.StartsWith("Aggregation outliers", StringComparison.Ordinal))
        {
            lock (_gate)
            {
                AddLog(outcome.Message, "warning");
            }
        }

        var label = outcome?.Index > 0 ? $"Run {outcome.Index}" : "Capture";

        if (problem is not null)
        {
            return ($"{label} saved as a file in the capture folder · {summary}. {problem}", "warning");
        }

        return stored is not null
            ? ($"{label} saved · {summary}", "info")
            : writeSingle ? ($"{label} recorded but not saved · {summary}", "warning") : ($"{label} recorded · {summary}", "info");
    }

    /// <summary>Takes in what a power measurement device measured meanwhile, in the fields 1.x has for it.</summary>
    private void AddPower(SessionRun run, IDisposable? powerLog, double startSeconds, double duration)
    {
        if (powerLog is null || PowerMeasurement.Finish(powerLog, startSeconds, duration) is not { } power)
        {
            return;
        }

        if (power.Gpu.Length > 0)
        {
            (run.SampleTime, run.PmdGpuPower, run.PmdCpuPower, run.PmdSystemPower) = (power.SampleMs, power.Gpu, power.Cpu, power.System);
        }

        if (power.Problem is { } problem)
        {
            _logger.LogWarning("Capture power: {Problem}", problem);

            lock (_gate)
            {
                AddLog(problem, power.Gpu.Length > 0 ? "info" : "warning");
            }
        }
    }

    /// <summary>Adds the run to the history, whose failure must not cost the capture.</summary>
    /// <returns><c>null</c> when it failed.</returns>
    private RunHistoryOutcome? AddToHistory(CapturedRun run)
    {
        try
        {
            return _history.Add(run);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(exception, "The run could not be added to the history. It is saved nevertheless.");

            return null;
        }
    }

    private void OnTargetChanged(CaptureTargetDto? target)
    {
        _ = FollowTargetAsync(target);
    }

    /// <summary>Subscribes to the new target's frames, unless a capture holds the old one.</summary>
    private async Task FollowTargetAsync(CaptureTargetDto? target)
    {
        Subscription? previous = null;
        bool changed;
        var settled = false;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            changed = _target?.ProcessId != target?.ProcessId;
            _target = target;

            // A capture keeps its subscription until it is processed; the new target is taken up after.
            if (_state is CaptureStates.Delay or CaptureStates.Capturing or CaptureStates.Processing)
            {
                return;
            }

            if (_subscription?.ProcessId == target?.ProcessId)
            {
                settled = true;
            }
            else
            {
                previous = _subscription;
                _subscription = null;
                _archive.Clear();
                _state = CaptureStates.Idle;
            }
        }

        if (settled)
        {
            // The frames of a target end before the list says that it is gone.
            if (changed)
            {
                Publish();
            }

            return;
        }

        if (previous is not null)
        {
            await previous.DisposeAsync();
        }

        if (target is not null && _source.Availability.IsAvailable)
        {
            try
            {
                var subscription = await _source.SubscribeAsync(target.ProcessId);
                var started = new Subscription(subscription);

                lock (_gate)
                {
                    if (_disposed || _target?.ProcessId != target.ProcessId || _subscription is not null)
                    {
                        _ = started.DisposeAsync();

                        return;
                    }

                    _subscription = started;
                    _endedProcessId = null;

                    if (_state == CaptureStates.Idle)
                    {
                        _state = CaptureStates.Armed;
                    }

                    started.Pump = PumpAsync(started);
                }

                AddLogLocked($"Target {target.ProcessName} ({(target.Pinned ? "pinned" : "auto")})");
                PrepareSensorLog();
                _system?.Prepare();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _logger.LogWarning(exception, "Could not subscribe to the frames of {Process}.", target.ProcessName);
            }
        }

        Publish();
    }

    private async Task PumpAsync(Subscription subscription)
    {
        try
        {
            await foreach (var frame in subscription.Inner.Frames.WithCancellation(subscription.Cancellation))
            {
                Action<FrameSample>[] listeners;

                lock (_gate)
                {
                    if (_buffer is not null && ReferenceEquals(_subscription, subscription))
                    {
                        _buffer.Add(frame);

                        if (_firstFrameSeconds is null && frame.TimeInSeconds >= _startSeconds)
                        {
                            _firstFrameSeconds = frame.TimeInSeconds;
                        }

                        // The window compares in whole milliseconds.
                        if (_state == CaptureStates.Processing && _firstFrameSeconds is { } first
                            && frame.TimeInSeconds > _window.EndSeconds(first) + 0.001)
                        {
                            _gathered.TrySetResult();
                        }
                    }

                    if (_archive.Count == ArchiveLength)
                    {
                        _archive.Dequeue();
                    }

                    _archive.Enqueue(frame);
                    listeners = _listenerSnapshot;
                }

                Interlocked.Increment(ref _framesReceived);

                foreach (var listener in listeners)
                {
                    try
                    {
                        listener(frame);
                    }
                    catch (Exception exception) when (exception is not OutOfMemoryException)
                    {
                        _logger.LogWarning(exception, "A frame listener failed.");
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Disposed.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "The frames of process {ProcessId} stopped arriving.", subscription.ProcessId);
        }

        OnFramesEnded(subscription);
    }

    /// <summary>No frame of the subscription will come any more, and not because the capture let it go.</summary>
    private void OnFramesEnded(Subscription subscription)
    {
        var capturing = false;

        lock (_gate)
        {
            if (_disposed || !ReferenceEquals(_subscription, subscription))
            {
                return;
            }

            var availability = _source.Availability;
            var reason = availability.IsAvailable ? "The game ended." : availability.Reason ?? "The frame source is gone.";

            _subscription = null;
            _endedProcessId = subscription.ProcessId;
            _archive.Clear();

            if (_state == CaptureStates.Capturing)
            {
                _framesEnded = reason;
                capturing = true;
            }
            else if (_state == CaptureStates.Delay)
            {
                _delay?.Cancel();
                _delay = null;
                _state = CaptureStates.Idle;
                _captureTarget = null;
                _processes.HoldTarget(false);
                _message = "Capture canceled. " + reason;
                AddLog(_message, "warning");
            }
            else if (_state == CaptureStates.Armed)
            {
                _state = CaptureStates.Idle;
            }
            else if (_state == CaptureStates.Processing)
            {
                // None is under way any more.
                _gathered.TrySetResult();
            }
        }

        // It waits for the pump, which this runs on.
        _ = subscription.DisposeAsync().AsTask();

        if (capturing)
        {
            _ = StopAsync(automatic: false);
        }
        else
        {
            Publish();
        }
    }

    /// <summary>
    /// With every refresh of the list: takes a target up again whose frames ended with the source and come again, and passes on
    /// what the source says about itself, which has no event of its own.
    /// </summary>
    private void OnProcessesChanged(CaptureProcessesDto processes)
    {
        CaptureTargetDto? follow = null;
        bool publish;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var availability = _source.Availability;

            if (availability.IsAvailable && _state == CaptureStates.Idle && _subscription is null
                && _target is not null && processes.Target?.ProcessId == _target.ProcessId)
            {
                follow = _target;
            }

            publish = availability.Reason != _publishedReason;
        }

        if (follow is not null)
        {
            _ = FollowTargetAsync(follow);
        }
        else if (publish)
        {
            Publish();
        }
    }

    /// <summary>The status. Called under the lock.</summary>
    private CaptureStatusDto Describe()
    {
        var settings = _settings.Current;
        double? elapsed = null;
        double? delayRemaining = null;

        if (_state == CaptureStates.Capturing)
        {
            elapsed = _time.GetElapsedTime(_startTimestamp).TotalSeconds;
        }
        else if (_state == CaptureStates.Delay)
        {
            delayRemaining = Math.Max(0, (_delayEndTimestamp - _time.GetTimestamp()) / (double)_time.TimestampFrequency);
        }

        var running = _state is CaptureStates.Delay or CaptureStates.Capturing or CaptureStates.Processing;

        return new CaptureStatusDto(
            _state,
            _source.Availability.IsAvailable,
            _source.Availability.Reason,
            $"{_source.Info.Name} {_source.Info.Version}".Trim(),
            running ? _captureTarget : _target,
            running ? _definedSeconds : settings.CaptureTimeSeconds,
            elapsed,
            delayRemaining,
            running && _run > 0 ? _run : null,
            settings.HistoryRuns,
            _time.GetUtcNow(),
            _message);
    }

    private void Publish()
    {
        CaptureStatusDto status;

        lock (_gate)
        {
            status = Describe();
            _publishedReason = status.UnavailableReason;
        }

        StatusChanged?.Invoke(status);
        _events.Publish(BridgeEventTypes.CaptureStatusChanged, status);
    }

    /// <summary>Adds a log line. Called under the lock.</summary>
    private void AddLog(string text, string level)
    {
        _log.AddLast(new CaptureLogEntryDto(_time.GetUtcNow(), text, level));

        while (_log.Count > LogLength)
        {
            _log.RemoveFirst();
        }
    }

    private void AddLogLocked(string text)
    {
        lock (_gate)
        {
            AddLog(text, "info");
        }
    }

    private double Seconds(long timestamp) => timestamp / (double)_time.TimestampFrequency;

    private static string Seconds(double seconds) => seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";

    private sealed class Subscription(IFrameSubscription inner) : IAsyncDisposable
    {
        private readonly CancellationTokenSource _cancellation = new();

        public IFrameSubscription Inner { get; } = inner;

        public int ProcessId => Inner.ProcessId;

        public CancellationToken Cancellation => _cancellation.Token;

        public Task Pump { get; set; } = Task.CompletedTask;

        public async ValueTask DisposeAsync()
        {
            await _cancellation.CancelAsync();
            await Inner.DisposeAsync();

            try
            {
                await Pump;
            }
            catch (OperationCanceledException)
            {
                // Expected.
            }

            _cancellation.Dispose();
        }
    }

    private sealed class Removal(Action remove) : IDisposable
    {
        private Action? _remove = remove;

        public void Dispose() => Interlocked.Exchange(ref _remove, null)?.Invoke();
    }
}
