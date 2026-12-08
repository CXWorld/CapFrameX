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
/// </list>
/// </remarks>
public sealed class PresentMonFrameSource : IFrameSource
{
    /// <summary>How often the source counts a pass and checks which processes still run.</summary>
    public static readonly TimeSpan PassInterval = TimeSpan.FromSeconds(1);

    private readonly IPresentMonLauncher _launcher;
    private readonly IProcessInspector _inspector;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly PresentMonOutputParser _parser = new();
    private readonly PresentActivityTracker _activity = new();
    private readonly Dictionary<int, Listed> _processes = [];
    private readonly Dictionary<int, List<Channel<FrameSample>>> _subscribers = [];
    private readonly Lock _gate = new();

    private int _users;
    private ITimer? _passes;
    private bool _running;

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
    public PlatformAvailability Availability => _launcher.Availability;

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
    public void OnLine(string line)
    {
        lock (_gate)
        {
            if (!_running || !_parser.TryParse(line, out var name, out var frame))
            {
                return;
            }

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

    /// <summary>Counts a pass and drops what exited; public for tests that drive the clock.</summary>
    public void CompletePass()
    {
        lock (_gate)
        {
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
            _users = 0;
            StopLocked();
        }

        return ValueTask.CompletedTask;
    }

    private void Retain()
    {
        lock (_gate)
        {
            if (++_users > 1 || _running)
            {
                return;
            }

            if (!_launcher.Availability.IsAvailable)
            {
                return;
            }

            _running = true;
            _passes = _time.CreateTimer(_ => CompletePass(), null, PassInterval, PassInterval);
        }

        // Outside the lock: the launcher waits for PresentMon to end a stale session.
        if (!_launcher.Start(OnLine))
        {
            lock (_gate)
            {
                StopLocked();
            }
        }
    }

    private void Unretain()
    {
        var stop = false;

        lock (_gate)
        {
            if (_users > 0 && --_users == 0)
            {
                stop = _running;
                StopLocked();
            }
        }

        if (stop)
        {
            _launcher.Stop();
        }
    }

    /// <summary>Forgets everything; called under the lock.</summary>
    private void StopLocked()
    {
        _running = false;
        _passes?.Dispose();
        _passes = null;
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
