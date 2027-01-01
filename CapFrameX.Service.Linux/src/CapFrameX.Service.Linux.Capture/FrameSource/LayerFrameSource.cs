using System.Threading.Channels;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Frames;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Linux.Capture.FrameSource;

/// <summary>
/// The Linux frame source: the CapFrameX Vulkan layers inside the games, reached through an
/// <see cref="ILayerLink"/>, turned into the processes that present and the frames of each.
/// </summary>
/// <remarks>
/// Everything here is independent of the transport, which is the link's business alone.
/// <list type="bullet">
/// <item>The link runs while at least one watch or subscription is alive and stops with the last
/// one: no capture view, no hotkey, no connection.</item>
/// <item>While it runs, the source asks for the frames of every process the link announces. Only
/// frames tell that a process presents - the layer is loaded into every Vulkan process - and the
/// statistics of the process list need them.</item>
/// <item>A process is listed from its first frame until it exits. The link reports an exit - the
/// daemon tells its client of every layer that disconnects - and as a safety net for what a link
/// may miss, once per second the source asks the operating system about each process that
/// presented nothing since the last pass; frames are proof enough for the others.</item>
/// <item>Each process' statistics come from <see cref="PresentActivityTracker"/>, which the Windows
/// source shares, so presents per second mean the same on both.</item>
/// <item>Frames of a subscribed process go to its subscribers through unbounded channels: a capture
/// must not lose a frame because its reader was late, and the link's reader must never wait - a
/// stalled reader would hold back the layer inside the game. A subscription ends when its process
/// exits.</item>
/// <item>A lost link ends every subscription and empties the list, and the source tries the link
/// again with every pass while something still watches it.</item>
/// <item>An optional metric - the display times, the CPU busy time, the swap chain, the present
/// mode - counts as available once the layer of a listed process claimed it and a frame carried
/// it: the claim alone only says what the layer's frames have room for.</item>
/// <item>The graphics API of a process is what its engine name says: the Direct3D translations
/// name themselves, everything else is Vulkan (<see cref="GraphicsApiOf"/>).</item>
/// </list>
/// </remarks>
public sealed class LayerFrameSource : IFrameSource
{
    /// <summary>The name written into every record (architecture plan 3.3).</summary>
    public const string SourceName = "CXVulkanLayer";

    /// <summary>The graphics API of a process a Vulkan layer reports, unless its engine says more.</summary>
    public const string GraphicsApi = "Vulkan";

    /// <summary>The graphics API of a game that renders Direct3D 12 through vkd3d or vkd3d-proton.</summary>
    public const string GraphicsApiVkd3d = "D3D12 (vkd3d)";

    /// <summary>
    /// The graphics API of a game that renders Direct3D 8 to 11 through DXVK, which does not say
    /// which of them.
    /// </summary>
    public const string GraphicsApiDxvk = "DXVK";

    /// <summary>
    /// How often the source counts a pass, checks which processes still run and, without a link,
    /// tries to start it.
    /// </summary>
    public static readonly TimeSpan PassInterval = TimeSpan.FromSeconds(1);

    private readonly ILayerLink _link;
    private readonly IProcessInspector _inspector;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly PresentActivityTracker _activity = new() { TracksGpuBusy = false };
    private readonly Dictionary<int, Announced> _processes = [];
    private readonly Dictionary<int, List<Channel<FrameSample>>> _subscribers = [];
    private readonly HashSet<int> _asked = [];
    private readonly Lock _gate = new();

    private int _users;
    private bool _watched;
    private ITimer? _passes;
    private Session? _session;
    private string? _lastLoss;

    /// <summary>Creates the source; nothing starts until it is watched.</summary>
    /// <param name="link">The transport to the layers.</param>
    /// <param name="inspector">Answers whether a process runs and where its executable is.</param>
    /// <param name="time">The clock of the one-second pass; the system clock by default.</param>
    /// <param name="logger">Receives the source's log lines.</param>
    public LayerFrameSource(
        ILayerLink link,
        IProcessInspector inspector,
        TimeProvider? time = null,
        ILogger<LayerFrameSource>? logger = null)
    {
        _link = link ?? throw new ArgumentNullException(nameof(link));
        _inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<LayerFrameSource>.Instance;
    }

    /// <inheritdoc />
    public FrameSourceInfo Info
    {
        get
        {
            lock (_gate)
            {
                // What every frame of the link carries is there before a game runs; the rest once a
                // listed process claimed it and a frame carried it.
                var metrics = _link.Metrics;

                foreach (var process in _processes.Values)
                {
                    metrics |= process.Claimed & process.Delivered;
                }

                return new FrameSourceInfo(SourceName, _link.Version, metrics);
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Between a lost link and the next attempt the link itself calls its daemon worth trying. What the source says then is why the
    /// frames stopped: a capture that ran asks at that moment, and its game has not ended.
    /// </remarks>
    public PlatformAvailability Availability
    {
        get
        {
            lock (_gate)
            {
                if (_watched && _session is null && _lastLoss is { } reason)
                {
                    return PlatformAvailability.Unavailable(reason);
                }
            }

            return _link.Availability;
        }
    }

    /// <summary>Whether the link to the layers is started; for tests and diagnostics.</summary>
    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _session is not null;
            }
        }
    }

    /// <inheritdoc />
    public ValueTask<IAsyncDisposable> WatchAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            RetainLocked();
        }

        return ValueTask.FromResult<IAsyncDisposable>(new Release(this));
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<PresentingProcess>> GetPresentingProcessesAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var processes = new List<PresentingProcess>(_processes.Count);

            foreach (var (processId, process) in _processes)
            {
                // Announced is not presenting: the layer sits in every Vulkan process.
                if (!process.Presented)
                {
                    continue;
                }

                processes.Add(new PresentingProcess(processId, process.Name, process.Api)
                {
                    ExecutablePath = process.Path,
                    GpuName = process.Gpu,
                    GpuDriver = process.Driver,
                    Activity = _activity.Get(processId),
                });
            }

            return ValueTask.FromResult<IReadOnlyList<PresentingProcess>>(processes);
        }
    }

    /// <inheritdoc />
    public ValueTask<IFrameSubscription> SubscribeAsync(int processId, CancellationToken cancellationToken = default)
    {
        var channel = Channel.CreateUnbounded<FrameSample>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

        lock (_gate)
        {
            if (!_subscribers.TryGetValue(processId, out var list))
            {
                list = [];
                _subscribers.Add(processId, list);
            }

            list.Add(channel);
            RetainLocked();
            AskLocked(processId);
        }

        return ValueTask.FromResult<IFrameSubscription>(new Subscription(this, processId, channel));
    }

    /// <summary>
    /// The graphics API a process renders with, as far as the engine name of its Vulkan instance
    /// tells: under Wine and Proton a Direct3D game reaches Vulkan through a translation that puts
    /// its own name there. Any other engine, and none, is a Vulkan program.
    /// </summary>
    /// <param name="engine">The engine name as the layer read it; may be empty or <c>null</c>.</param>
    public static string GraphicsApiOf(string? engine)
    {
        if (string.Equals(engine, "vkd3d", StringComparison.OrdinalIgnoreCase))
        {
            return GraphicsApiVkd3d;
        }

        return string.Equals(engine, "DXVK", StringComparison.OrdinalIgnoreCase) ? GraphicsApiDxvk : GraphicsApi;
    }

    /// <summary>
    /// Counts a pass, drops what exited and, without a link, tries to start it; public for tests
    /// that drive the clock.
    /// </summary>
    public void CompletePass()
    {
        lock (_gate)
        {
            if (!_watched)
            {
                return;
            }

            _activity.CompletePass();

            if (_session is null)
            {
                StartLinkLocked();

                return;
            }

            List<int>? exited = null;

            foreach (var (processId, process) in _processes)
            {
                // Frames since the last pass are proof that it runs; nobody has to be asked.
                if (process.PresentedSincePass)
                {
                    process.PresentedSincePass = false;

                    continue;
                }

                if (!_inspector.IsAlive(processId))
                {
                    (exited ??= []).Add(processId);
                }
            }

            if (exited is null)
            {
                return;
            }

            foreach (var processId in exited)
            {
                RemoveLocked(processId);
                _logger.LogDebug("Vulkan layer: PID {ProcessId} exited and is no longer listed.", processId);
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

    private void OnProcessAppeared(Session session, LayerProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);

        lock (_gate)
        {
            if (!ReferenceEquals(session, _session) || process.ProcessId <= 0)
            {
                return;
            }

            // The link reports: whatever it lost before is over.
            _lastLoss = null;

            if (!_processes.TryGetValue(process.ProcessId, out var known))
            {
                known = new Announced();
                _processes.Add(process.ProcessId, known);
                _logger.LogDebug("Vulkan layer: loaded in {Name} (PID {ProcessId}).", process.Name, process.ProcessId);
            }

            known.Name = process.Name;
            known.Api = GraphicsApiOf(process.Engine);
            known.Gpu = process.GpuName is { Length: > 0 } gpu ? gpu : known.Gpu;
            known.Driver = process.GpuDriver ?? known.Driver;
            known.IsWine = process.IsWine;
            known.Claimed = process.Metrics;

            if (!string.IsNullOrEmpty(process.ExecutablePath))
            {
                known.Path = process.ExecutablePath;
            }

            AskLocked(process.ProcessId);
        }
    }

    private void OnProcessExited(Session session, int processId)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(session, _session))
            {
                return;
            }

            RemoveLocked(processId);
            _logger.LogDebug("Vulkan layer: PID {ProcessId} exited.", processId);
        }
    }

    private void OnFrames(Session session, ReadOnlySpan<FrameSample> frames)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(session, _session))
            {
                return;
            }

            foreach (ref readonly var frame in frames)
            {
                if (_processes.TryGetValue(frame.ProcessId, out var process))
                {
                    if (!process.Presented)
                    {
                        process.Presented = true;

                        // Not for a Windows program: its executable is Wine's loader, the same file
                        // for every game, and a link that names no path knows that.
                        if (!process.IsWine)
                        {
                            process.Path ??= _inspector.ExecutablePath(frame.ProcessId);
                        }

                        _logger.LogDebug("Vulkan layer: {Name} (PID {ProcessId}) presents.", process.Name, frame.ProcessId);
                    }

                    process.PresentedSincePass = true;
                    process.Delivered |= MetricsOf(frame);
                    _activity.Observe(frame);
                }

                // A process nobody announced is not listed, but whoever asked for its frames gets them.
                if (_subscribers.TryGetValue(frame.ProcessId, out var channels))
                {
                    // To the layer everything is Vulkan. The game's own interface is what the list shows and a record says.
                    var delivered = process is null ? frame : frame with { Runtime = process.Api };

                    foreach (var channel in channels)
                    {
                        channel.Writer.TryWrite(delivered);
                    }
                }
            }
        }
    }

    private void OnLinkLost(Session session, string reason)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(session, _session))
            {
                return;
            }

            _session = null;

            // The same reason comes back with every pass while nothing answers; it is said once.
            var isNew = !string.Equals(reason, _lastLoss, StringComparison.Ordinal);

            // Before the subscriptions end: whoever reads them asks why.
            _lastLoss = reason;
            ForgetLocked();

            if (isNew)
            {
                _logger.LogWarning("Vulkan layer: no frames - {Reason}", reason);
            }
        }
    }

    /// <summary>Counts a user and starts with the first. Called under the lock.</summary>
    private void RetainLocked()
    {
        if (++_users > 1 || _watched)
        {
            return;
        }

        _watched = true;
        _lastLoss = null;
        _passes = _time.CreateTimer(_ => CompletePass(), null, PassInterval, PassInterval);
        StartLinkLocked();
    }

    private void Unretain()
    {
        lock (_gate)
        {
            if (_users > 0 && --_users == 0)
            {
                StopLocked();
            }
        }
    }

    /// <summary>
    /// Starts the link and asks again for the frames of whoever is subscribed. Called under the lock;
    /// the link neither blocks nor calls back from here.
    /// </summary>
    private void StartLinkLocked()
    {
        if (_session is not null)
        {
            return;
        }

        var session = new Session(this);

        _session = session;
        _link.Start(session);

        foreach (var processId in _subscribers.Keys)
        {
            AskLocked(processId);
        }
    }

    /// <summary>Stops the link and forgets everything. Called under the lock.</summary>
    private void StopLocked()
    {
        _watched = false;
        _passes?.Dispose();
        _passes = null;

        if (_session is not null)
        {
            _session = null;
            _link.Stop();
        }

        ForgetLocked();
    }

    /// <summary>
    /// Forgets the processes and ends every subscription; the link has already forgotten what it
    /// was asked for. Called under the lock.
    /// </summary>
    private void ForgetLocked()
    {
        _processes.Clear();
        _activity.Clear();
        _asked.Clear();

        foreach (var channel in _subscribers.Values.SelectMany(list => list))
        {
            channel.Writer.TryComplete();
        }

        _subscribers.Clear();
    }

    /// <summary>Drops a process that exited and ends its subscriptions. Called under the lock.</summary>
    private void RemoveLocked(int processId)
    {
        _processes.Remove(processId);
        _activity.Forget(processId);

        if (_subscribers.Remove(processId, out var channels))
        {
            foreach (var channel in channels)
            {
                channel.Writer.TryComplete();
            }
        }

        ReleaseLocked(processId);
    }

    /// <summary>Asks the link for a process' frames unless it was asked already. Called under the lock.</summary>
    private void AskLocked(int processId)
    {
        if (_session is not null && _asked.Add(processId))
        {
            _link.RequestFrames(processId);
        }
    }

    /// <summary>Stops asking once neither the list nor a subscriber wants the frames. Called under the lock.</summary>
    private void ReleaseLocked(int processId)
    {
        if (_processes.ContainsKey(processId) || _subscribers.ContainsKey(processId))
        {
            return;
        }

        if (_asked.Remove(processId) && _session is not null)
        {
            _link.ReleaseFrames(processId);
        }
    }

    private void Unsubscribe(int processId, Channel<FrameSample> channel)
    {
        lock (_gate)
        {
            // Gone already when the process exited or the link was lost.
            if (_subscribers.TryGetValue(processId, out var list) && list.Remove(channel) && list.Count == 0)
            {
                _subscribers.Remove(processId);
                ReleaseLocked(processId);
            }
        }

        channel.Writer.TryComplete();
        Unretain();
    }

    /// <summary>The optional values one frame carries.</summary>
    private static FrameMetrics MetricsOf(in FrameSample frame)
    {
        var metrics = FrameMetrics.None;

        if (frame.MsBetweenDisplayChange is not null)
        {
            metrics |= FrameMetrics.DisplayChange;
        }

        if (frame.MsUntilRenderComplete is not null)
        {
            metrics |= FrameMetrics.RenderComplete;
        }

        if (frame.MsUntilDisplayed is not null)
        {
            metrics |= FrameMetrics.UntilDisplayed;
        }

        if (frame.MsCpuBusy is not null)
        {
            metrics |= FrameMetrics.CpuBusy;
        }

        if (frame.SwapChainId is not null)
        {
            metrics |= FrameMetrics.SwapChain;
        }

        if (frame.PresentMode is not null)
        {
            metrics |= FrameMetrics.PresentMode;
        }

        return metrics;
    }

    /// <summary>A process the link announced.</summary>
    private sealed class Announced
    {
        public string Name { get; set; } = string.Empty;

        public string Api { get; set; } = GraphicsApi;

        public string? Path { get; set; }

        /// <summary>The GPU of its newest swap chain; <c>null</c> before it created one.</summary>
        public string? Gpu { get; set; }

        /// <summary>The version of that GPU's driver.</summary>
        public string? Driver { get; set; }

        /// <summary>Whether it runs a Windows program, whose executable is Wine's and not its own.</summary>
        public bool IsWine { get; set; }

        /// <summary>What its layer says it delivers.</summary>
        public FrameMetrics Claimed { get; set; }

        /// <summary>What its frames carried so far.</summary>
        public FrameMetrics Delivered { get; set; }

        /// <summary>Whether a frame arrived at all: only then it is listed.</summary>
        public bool Presented { get; set; }

        public bool PresentedSincePass { get; set; }
    }

    /// <summary>
    /// One start of the link. What a stopped or lost link still reports arrives with its old session
    /// and is ignored.
    /// </summary>
    private sealed class Session(LayerFrameSource source) : ILayerLinkListener
    {
        public void OnProcessAppeared(LayerProcess process) => source.OnProcessAppeared(this, process);

        public void OnProcessExited(int processId) => source.OnProcessExited(this, processId);

        public void OnFrames(ReadOnlySpan<FrameSample> frames) => source.OnFrames(this, frames);

        public void OnLinkLost(string reason) => source.OnLinkLost(this, reason);
    }

    private sealed class Release(LayerFrameSource source) : IAsyncDisposable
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

    private sealed class Subscription(LayerFrameSource source, int processId, Channel<FrameSample> channel) : IFrameSubscription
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
