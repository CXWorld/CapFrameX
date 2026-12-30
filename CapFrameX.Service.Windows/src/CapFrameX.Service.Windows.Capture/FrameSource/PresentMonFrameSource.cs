using System.Globalization;
using System.Threading.Channels;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Frames;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Capture.FrameSource;

/// <summary>
/// The Windows frame source: PresentMon, started on demand, its output turned into the processes
/// that present and the frames of each.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>PresentMon runs while at least one watch or subscription is alive and stops with the last
/// one (architecture plan 8.1): no capture view, no hotkey, no PresentMon.</item>
/// <item>A process is listed when its first frame arrives and Windows says it runs, and dropped once
/// per second when it no longer does: PresentMon reports frames after their process exited (1.x
/// saw one nine seconds late), and such a process must not stand beside the game.</item>
/// <item>Each process' statistics come from <see cref="PresentActivityTracker"/>, which the Linux
/// source shares, so presents per second mean the same on both.</item>
/// <item>Frames of a subscribed process go to its subscribers through unbounded channels: a capture
/// must not lose a frame because its reader was late. A subscription ends when the process exits.</item>
/// <item>PresentMon can end without the source: another program ends its session, or somebody kills it. Then every
/// subscription ends and the list is empty, as with a lost link on Linux; <see cref="Availability"/> says why, and the source
/// starts it again for as long as somebody needs frames, after the pauses of <see cref="Pauses"/>. Before 2026-12-23 nobody
/// noticed: the capture stayed armed on a source that was gone, until the service was started anew.</item>
/// <item>PresentMon can run and get no frames, because the trace session of a crashed Intel service blocks it
/// (<see cref="IntelTraceSession"/>). The sign is that Windows drops PresentMon's events. Missing frames are none: maybe nothing
/// is drawn, and a few still get through. <see cref="Availability"/> says so; PresentMon needs no new start afterwards.</item>
/// </list>
/// </remarks>
public sealed class PresentMonFrameSource : IFrameSource
{
    /// <summary>How often the source counts a pass and checks which processes still run.</summary>
    public static readonly TimeSpan PassInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long the source waits before it starts PresentMon again: longer with every end that follows on the one before, and
    /// the last of them from then on. It never gives up, since then only a new start of the service would bring frames back,
    /// and it takes nothing from anybody: the session it starts has a name of its own.
    /// </summary>
    public static readonly IReadOnlyList<TimeSpan> Pauses =
    [
        TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5),
    ];

    /// <summary>How long PresentMon has to run before its next end counts as the first again.</summary>
    public static readonly TimeSpan SteadyAfter = TimeSpan.FromMinutes(2);

    /// <summary>How long it has to run to count as back where nothing presents that would show it.</summary>
    public static readonly TimeSpan BackAfter = TimeSpan.FromSeconds(3);

    /// <summary>How often the source asks whether Windows drops PresentMon's events.</summary>
    public static readonly TimeSpan DeliveryCheckInterval = TimeSpan.FromSeconds(5);

    /// <summary>Checks in a row that decide, for the start of a blockade as for its end.</summary>
    internal const int DecidingChecks = 2;

    private readonly IPresentMonLauncher _launcher;
    private readonly IProcessInspector _inspector;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly PresentMonOutputParser _parser = new();
    private readonly PresentActivityTracker _activity = new();
    private readonly Dictionary<int, Listed> _processes = [];
    private readonly Dictionary<int, List<Channel<FrameSample>>> _subscribers = [];
    private readonly Lock _gate = new();

    // Held while PresentMon is started or stopped, which takes a while and is not done under the gate its lines are read
    // under. One after the other, so that a start never overtakes the stop before it.
    private readonly Lock _transition = new();

    private int _users;
    private ITimer? _passes;
    private bool _running;
    private bool _disposed;
    private int _run;
    private long _startedAt;
    private int _endsInARow;
    private string? _outage;
    private bool _blocked;
    private uint? _lostEvents;
    private int _differingChecks;
    private long _checkedAt;
    private ITimer? _pause;

    /// <summary>Creates the source; nothing starts until it is watched.</summary>
    public PresentMonFrameSource(
        IPresentMonLauncher launcher,
        IProcessInspector inspector,
        TimeProvider? time = null,
        ILogger<PresentMonFrameSource>? logger = null)
    {
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<PresentMonFrameSource>.Instance;
    }

    /// <inheritdoc />
    public FrameSourceInfo Info
    {
        get
        {
            lock (_gate)
            {
                return new FrameSourceInfo("PresentMon", _launcher.Version, _parser.AvailableMetrics);
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>Unavailable while PresentMon is gone without the source having stopped it, or gets no frames.</remarks>
    public PlatformAvailability Availability
    {
        get
        {
            var installed = _launcher.Availability;

            lock (_gate)
            {
                return installed.IsAvailable && (_outage ?? (_blocked ? IntelTraceSession.Reason : null)) is { } problem
                    ? PlatformAvailability.Unavailable(problem)
                    : installed;
            }
        }
    }

    /// <summary>Whether PresentMon runs; for tests and diagnostics.</summary>
    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _running;
            }
        }
    }

    /// <inheritdoc />
    public ValueTask<IAsyncDisposable> WatchAsync(CancellationToken cancellationToken = default)
    {
        Retain();

        return ValueTask.FromResult<IAsyncDisposable>(new Release(this));
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<PresentingProcess>> GetPresentingProcessesAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            IReadOnlyList<PresentingProcess> processes = [.. _processes.Select(entry => new PresentingProcess(
                entry.Key,
                entry.Value.Name,
                entry.Value.Runtime)
            {
                ExecutablePath = entry.Value.Path,
                Activity = _activity.Get(entry.Key),
            })];

            return ValueTask.FromResult(processes);
        }
    }

    /// <inheritdoc />
    public ValueTask<IFrameSubscription> SubscribeAsync(int processId, CancellationToken cancellationToken = default)
    {
        var channel = Channel.CreateUnbounded<FrameSample>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });

        lock (_gate)
        {
            if (!_subscribers.TryGetValue(processId, out var list))
            {
                list = [];
                _subscribers.Add(processId, list);
            }

            list.Add(channel);
        }

        Retain();

        return ValueTask.FromResult<IFrameSubscription>(new Subscription(this, processId, channel));
    }

    /// <summary>Reads one line of PresentMon's output; public for tests that replay recorded output.</summary>
    /// <param name="line">The line.</param>
    public void OnLine(string line) => OnLine(null, line);

    /// <summary>Counts a pass and drops what exited; public for tests that drive the clock.</summary>
    public void CompletePass()
    {
        lock (_gate)
        {
            if (!_running)
            {
                return;
            }

            var ran = _time.GetElapsedTime(_startedAt);

            if (ran >= BackAfter)
            {
                EndOutageLocked();
            }

            if (ran >= SteadyAfter)
            {
                _endsInARow = 0;
            }

            _activity.CompletePass();

            foreach (var processId in _processes.Keys.ToList())
            {
                if (_inspector.IsAlive(processId))
                {
                    continue;
                }

                _processes.Remove(processId);
                _activity.Forget(processId);

                if (_subscribers.TryGetValue(processId, out var channels))
                {
                    foreach (var channel in channels)
                    {
                        channel.Writer.TryComplete();
                    }
                }

                _logger.LogDebug("PresentMon: PID {ProcessId} exited and is no longer listed.", processId);
            }
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            _disposed = true;
        }

        Settle();

        return ValueTask.CompletedTask;
    }

    private void OnPass()
    {
        CompletePass();
        CheckDelivery();
    }

    /// <summary>Notices that a session blocks PresentMon, and that it no longer does.</summary>
    private void CheckDelivery()
    {
        lock (_gate)
        {
            if (!_running || _time.GetElapsedTime(_checkedAt) < DeliveryCheckInterval)
            {
                return;
            }

            _checkedAt = _time.GetTimestamp();
        }

        // Windows is asked outside the gate the frames come in under.
        var lost = _launcher.LostEvents;
        bool losing;

        lock (_gate)
        {
            losing = lost > _lostEvents;
            _lostEvents = lost;
            _differingChecks = losing == _blocked ? 0 : _differingChecks + 1;

            if (!_running || _differingChecks < DecidingChecks)
            {
                return;
            }

            _differingChecks = 0;
        }

        // Looked up last: events get lost without the session as well, in a very fast game for example.
        var blocked = losing && _launcher.IsIntelSessionOrphaned;

        lock (_gate)
        {
            if (!_running || blocked == _blocked)
            {
                return;
            }

            _blocked = blocked;
        }

        if (blocked)
        {
            _logger.LogWarning("No frames: {Reason}", IntelTraceSession.Reason);
        }
        else
        {
            _logger.LogInformation("PresentMon gets its frames again.");
        }
    }

    /// <summary>Reads a line of one run of PresentMon; those of a run before arrive late and say nothing any more.</summary>
    private void OnLine(int? run, string line)
    {
        lock (_gate)
        {
            if (!_running || (run is not null && run != _run) || !_parser.TryParse(line, out var name, out var frame))
            {
                return;
            }

            // A frame is proof enough.
            EndOutageLocked();

            if (!_processes.TryGetValue(frame.ProcessId, out var listed))
            {
                // Only a process that runs is listed; PresentMon reports rows after an exit.
                if (!_inspector.IsAlive(frame.ProcessId))
                {
                    return;
                }

                listed = new Listed(name, _inspector.ExecutablePath(frame.ProcessId));
                _processes.Add(frame.ProcessId, listed);
                _logger.LogDebug("PresentMon: {Name} (PID {ProcessId}) presents.", name, frame.ProcessId);
            }

            if (frame.Runtime is { } runtime)
            {
                listed.Runtime = runtime;
            }

            _activity.Observe(frame);

            if (_subscribers.TryGetValue(frame.ProcessId, out var channels))
            {
                foreach (var channel in channels)
                {
                    channel.Writer.TryWrite(frame);
                }
            }
        }
    }

    private void Retain()
    {
        lock (_gate)
        {
            _users++;
        }

        Settle();
    }

    private void Unretain()
    {
        lock (_gate)
        {
            if (_users == 0 || --_users > 0)
            {
                return;
            }

            // Nobody waits for it to come back; the next one who needs frames starts anew.
            _pause?.Dispose();
            _pause = null;
            _outage = null;
            _endsInARow = 0;
        }

        Settle();
    }

    /// <summary>Starts PresentMon where it is needed and not there, and stops it where nobody needs it.</summary>
    private void Settle()
    {
        lock (_transition)
        {
            int run;

            lock (_gate)
            {
                var wanted = _users > 0 && !_disposed && _pause is null;

                if (_disposed)
                {
                    _pause?.Dispose();
                    _pause = null;
                }

                if (wanted == _running)
                {
                    return;
                }

                if (!wanted)
                {
                    ForgetLocked();
                    run = 0;
                }
                else if (!_launcher.Availability.IsAvailable)
                {
                    // Says why by itself. It may be back later: a virus scanner's quarantine, a repaired installation.
                    PauseLocked(Pauses[^1]);

                    return;
                }
                else
                {
                    _running = true;
                    _startedAt = _checkedAt = _time.GetTimestamp();
                    _passes = _time.CreateTimer(_ => OnPass(), null, PassInterval, PassInterval);
                    run = ++_run;
                }
            }

            // Outside the gate: the launcher waits for PresentMon to end a stale session.
            if (run == 0)
            {
                _launcher.Stop();
            }
            else if (!_launcher.Start(line => OnLine(run, line), reason => OnEnded(run, reason)))
            {
                OnEnded(run, null);
            }
        }
    }

    /// <summary>PresentMon is gone, and not because the source stopped it.</summary>
    /// <param name="run">The run that ended.</param>
    /// <param name="reason">What is known about it; <c>null</c> where it did not start at all.</param>
    private void OnEnded(int run, string? reason)
    {
        lock (_gate)
        {
            if (!_running || run != _run)
            {
                return;
            }

            ForgetLocked();

            var pause = Pauses[Math.Min(_endsInARow++, Pauses.Count - 1)];
            var what = reason is null ? "PresentMon could not be started" : $"PresentMon ended unexpectedly ({reason})";

            _outage = _endsInARow < Pauses.Count
                ? $"{what}, so there are no frames. CapFrameX starts it again by itself."
                : $"{what}, for the {_endsInARow.ToString(CultureInfo.InvariantCulture)}th time in a row, so there are no frames. "
                    + $"CapFrameX tries again every {Pauses[^1].TotalMinutes.ToString("0", CultureInfo.InvariantCulture)} minutes.";

            _logger.LogWarning("No frames: {Reason} Next start in {Seconds} s.", _outage, pause.TotalSeconds);
            PauseLocked(pause);
        }
    }

    private void PauseLocked(TimeSpan pause)
    {
        _pause?.Dispose();
        _pause = _users == 0 || _disposed ? null : _time.CreateTimer(_ => Resume(), null, pause, Timeout.InfiniteTimeSpan);
    }

    private void Resume()
    {
        lock (_gate)
        {
            if (_pause is null)
            {
                return;
            }

            _pause.Dispose();
            _pause = null;
        }

        Settle();
    }

    private void EndOutageLocked()
    {
        if (_outage is not null)
        {
            _outage = null;
            _logger.LogInformation("PresentMon runs again.");
        }
    }

    /// <summary>Forgets everything about the run that is over, and ends whoever reads its frames.</summary>
    private void ForgetLocked()
    {
        _running = false;
        _passes?.Dispose();
        _passes = null;
        _blocked = false;
        _lostEvents = null;
        _differingChecks = 0;
        _processes.Clear();
        _activity.Clear();

        foreach (var channel in _subscribers.Values.SelectMany(list => list))
        {
            channel.Writer.TryComplete();
        }

        _subscribers.Clear();
    }

    private void Unsubscribe(int processId, Channel<FrameSample> channel)
    {
        lock (_gate)
        {
            if (_subscribers.TryGetValue(processId, out var list) && list.Remove(channel) && list.Count == 0)
            {
                _subscribers.Remove(processId);
            }
        }

        channel.Writer.TryComplete();
        Unretain();
    }

    private sealed class Listed(string name, string? path)
    {
        public string Name { get; } = name;

        public string? Path { get; } = path;

        public string? Runtime { get; set; }
    }

    private sealed class Release(PresentMonFrameSource source) : IAsyncDisposable
    {
        private int _released;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                source.Unretain();
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class Subscription(PresentMonFrameSource source, int processId, Channel<FrameSample> channel) : IFrameSubscription
    {
        private int _disposed;

        public int ProcessId { get; } = processId;

        public IAsyncEnumerable<FrameSample> Frames => channel.Reader.ReadAllAsync();

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                source.Unsubscribe(ProcessId, channel);
            }

            return ValueTask.CompletedTask;
        }
    }
}
