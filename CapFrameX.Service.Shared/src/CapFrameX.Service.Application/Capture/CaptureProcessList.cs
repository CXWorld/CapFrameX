using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// The presenting processes, the ignore list applied to them, and the target a capture records.
/// </summary>
/// <remarks>
/// <para>
/// On demand: the frame source runs, and the list is polled once per second, only while something
/// holds <see cref="DemandKeys.ProcessList"/> - the capture view through the API, an open live
/// stream, a registered capture hotkey. Without a lease there is no PresentMon process and no
/// timer.
/// </para>
/// <para>
/// The target is the process the user pinned while it is listed, otherwise the one
/// <see cref="CaptureTargetResolver"/> chooses among the processes that are not ignored, as
/// CapFrameX 1.x chooses it. Pinning never touches the ignore list. While a capture runs the target
/// holds, so a second process that appears cannot take a capture over halfway through.
/// </para>
/// <para>
/// The service's own process is never listed: its overlay window above a game presents as well, and once the game had ended
/// it was the only process left and became the target (until 2026-12-23).
/// </para>
/// <para>
/// A frame source that is gone for a while (<see cref="IFrameSource.Availability"/>) empties the list. What the user pinned
/// survives that: it is pinned again as soon as it presents again.
/// </para>
/// </remarks>
public sealed class CaptureProcessList : IAsyncDisposable
{
    /// <summary>How often the list is refreshed while it is watched.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    /// <summary>How long a read through the API keeps the list watched.</summary>
    public static readonly TimeSpan ViewLease = TimeSpan.FromSeconds(30);

    /// <summary>How long a pinned process may take to be listed again after the frame source came back.</summary>
    public static readonly TimeSpan PinSurvives = TimeSpan.FromSeconds(10);

    private readonly IFrameSource _source;
    private readonly CaptureIgnoreList _ignore;
    private readonly ProcessCatalog _catalog;
    private readonly DemandRegistry _demand;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _refresh = new(1, 1);

    private IAsyncDisposable? _watch;
    private ITimer? _timer;
    private ITimer? _retry;
    private bool _wanted;
    private bool _watching;
    private int _pinnedProcessId;
    private long? _sourceGoneAt;
    private int _lastTargetProcessId;
    private bool _holdTarget;
    private string _lastTargetLog = string.Empty;
    private CaptureProcessesDto _current = new([], null, [], false);

    private IDisposable? _viewLease;
    private ITimer? _viewLeaseTimer;
    private bool _disposed;

    /// <summary>Creates the list; it stays idle until something demands it.</summary>
    public CaptureProcessList(
        IFrameSource source,
        CaptureIgnoreList ignore,
        ProcessCatalog catalog,
        DemandRegistry demand,
        TimeProvider? time = null,
        ILogger<CaptureProcessList>? logger = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _ignore = ignore ?? throw new ArgumentNullException(nameof(ignore));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _demand = demand ?? throw new ArgumentNullException(nameof(demand));
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<CaptureProcessList>.Instance;

        _demand.Changed += OnDemandChanged;
    }

    /// <summary>The list as it was last refreshed.</summary>
    public CaptureProcessesDto Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <summary>The target as it is now; <c>null</c> without one.</summary>
    public CaptureTargetDto? Target => Current.Target;

    /// <summary>Whether the frame source is being watched.</summary>
    public bool Watching
    {
        get
        {
            lock (_gate)
            {
                return _watching;
            }
        }
    }

    /// <summary>Raised after every refresh, outside the lock.</summary>
    public event Action<CaptureProcessesDto>? Changed;

    /// <summary>Raised when the target becomes another process or none, outside the lock.</summary>
    public event Action<CaptureTargetDto?>? TargetChanged;

    /// <summary>Keeps the list watched until the lease is disposed.</summary>
    public IDisposable Acquire() => _demand.Acquire(DemandKeys.ProcessList);

    /// <summary>
    /// Keeps the list watched for <see cref="ViewLease"/> from now: a view that reads it through the
    /// API keeps it alive by reading it, and lets it go by closing.
    /// </summary>
    public void Touch()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _viewLease ??= _demand.Acquire(DemandKeys.ProcessList);
            _viewLeaseTimer ??= _time.CreateTimer(_ => ReleaseViewLease(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _viewLeaseTimer.Change(ViewLease, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Holds the target while a capture runs, and lets it follow the list again afterwards.</summary>
    /// <param name="hold">Whether to hold it.</param>
    public void HoldTarget(bool hold)
    {
        lock (_gate)
        {
            _holdTarget = hold;
        }
    }

    /// <summary>Pins a listed process as the target.</summary>
    /// <param name="processId">The process.</param>
    /// <returns>Whether it is listed and is now the target.</returns>
    public async Task<bool> PinAsync(int processId, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_current.Processes.All(process => process.ProcessId != processId))
            {
                return false;
            }

            _pinnedProcessId = processId;
        }

        await RefreshAsync(cancellationToken);

        return Target?.ProcessId == processId;
    }

    /// <summary>Lets the automatic selection choose again.</summary>
    public Task UnpinAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _pinnedProcessId = 0;
        }

        return RefreshAsync(cancellationToken);
    }

    /// <summary>Puts a process name on the ignore list and applies it at once.</summary>
    /// <param name="processName">The executable name.</param>
    public Task IgnoreAsync(string processName, CancellationToken cancellationToken = default)
    {
        _ignore.Ignore(processName);

        return RefreshAsync(cancellationToken);
    }

    /// <summary>Takes a process name off the ignore list and applies it at once.</summary>
    /// <param name="processName">The executable name.</param>
    public Task UnignoreAsync(string processName, CancellationToken cancellationToken = default)
    {
        _ignore.Unignore(processName);

        return RefreshAsync(cancellationToken);
    }

    /// <summary>Asks the source who presents and chooses the target again.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        await _refresh.WaitAsync(cancellationToken);

        CaptureProcessesDto snapshot;
        CaptureTargetDto? changedTarget = null;
        var targetChanged = false;

        try
        {
            bool watching;

            lock (_gate)
            {
                watching = _watching;
            }

            var gone = watching && !_source.Availability.IsAvailable;
            IReadOnlyList<PresentingProcess> presenting = watching
                ? [.. (await _source.GetPresentingProcessesAsync(cancellationToken)).Where(process => process.ProcessId != Environment.ProcessId)]
                : [];

            lock (_gate)
            {
                if (gone)
                {
                    _sourceGoneAt = _time.GetTimestamp();
                }

                var previousTarget = _current.Target;
                snapshot = Build(presenting, watching);
                _current = snapshot;

                if (snapshot.Target?.ProcessId != previousTarget?.ProcessId)
                {
                    targetChanged = true;
                    changedTarget = snapshot.Target;
                    _lastTargetProcessId = snapshot.Target?.ProcessId ?? _lastTargetProcessId;
                }
            }
        }
        finally
        {
            _refresh.Release();
        }

        Changed?.Invoke(snapshot);

        if (targetChanged)
        {
            TargetChanged?.Invoke(changedTarget);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        IAsyncDisposable? watch;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _demand.Changed -= OnDemandChanged;
            _timer?.Dispose();
            _timer = null;
            _retry?.Dispose();
            _retry = null;
            _viewLeaseTimer?.Dispose();
            _viewLease?.Dispose();
            watch = _watch;
            _watch = null;
            _watching = false;
        }

        if (watch is not null)
        {
            await watch.DisposeAsync();
        }
    }

    /// <summary>Builds the list from what the source reported. Called under the lock.</summary>
    private CaptureProcessesDto Build(IReadOnlyList<PresentingProcess> presenting, bool watching)
    {
        var processes = presenting
            .Select(process => (Process: process, Ignored: _ignore.IsIgnored(process.ProcessName)))
            .ToList();

        var pinned = processes.FirstOrDefault(entry => entry.Process.ProcessId == _pinnedProcessId).Process;
        var pinSurvives = watching && _sourceGoneAt is { } goneAt && _time.GetElapsedTime(goneAt) < PinSurvives;

        // A pinned process that is gone frees the target for the automatic selection.
        if (_pinnedProcessId != 0 && pinned is null && !pinSurvives)
        {
            _logger.LogInformation("Capture target: pinned process {ProcessId} is no longer presenting.", _pinnedProcessId);
            _pinnedProcessId = 0;
        }

        var candidates = processes
            .Where(entry => !entry.Ignored)
            .Select(entry => new CaptureTargetCandidate(entry.Process.ProcessName, entry.Process.ProcessId)
            {
                Activity = entry.Process.Activity,
                IsKnownGame = _catalog.IsKnownGame(entry.Process.ProcessName),
                IsInGameLibrary = CaptureTargetResolver.IsGameLibraryPath(entry.Process.ExecutablePath),
            })
            .ToList();

        CaptureTargetDto? target;
        var held = _holdTarget ? _current.Target : null;

        if (held is not null && processes.Any(entry => entry.Process.ProcessId == held.ProcessId))
        {
            target = held with { Candidates = candidates.Count };
        }
        else if (_pinnedProcessId != 0)
        {
            target = pinned is null
                ? null
                : new CaptureTargetDto(pinned.ProcessId, pinned.ProcessName, true, "pinned", "chosen in the process list", candidates.Count);
        }
        else
        {
            var resolution = CaptureTargetResolver.Resolve(candidates, _lastTargetProcessId, captureRequest: false);
            target = resolution.Target is { } chosen
                ? new CaptureTargetDto(chosen.ProcessId, chosen.Name, false, Key(resolution.Reason), resolution.Detail, candidates.Count)
                : null;

            LogResolution(resolution, candidates);
        }

        var dtos = processes
            .Select(entry => Describe(entry.Process, entry.Ignored, entry.Process.ProcessId == target?.ProcessId))
            .OrderByDescending(process => process.IsTarget)
            .ThenBy(process => process.Ignored)
            .ThenByDescending(process => process.FramesPerSecond)
            .ThenBy(process => process.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new CaptureProcessesDto(dtos, target, _ignore.Names, watching);
    }

    private CaptureProcessDto Describe(PresentingProcess process, bool ignored, bool isTarget)
    {
        var activity = process.Activity;

        return new CaptureProcessDto(
            process.ProcessId,
            process.ProcessName,
            _catalog.GameName(process.ProcessName),
            process.GraphicsApi,
            activity?.DominantPresentMode ?? activity?.PresentMode,
            activity?.PresentsPerSecond ?? 0,
            activity?.GpuBusyShare,
            activity?.IdleSeconds ?? 0,
            activity?.HasGeneratedFrames ?? false,
            activity?.RecentFrameTimes ?? [],
            ignored,
            isTarget)
        {
            GpuName = process.GpuName,
            GpuDriver = process.GpuDriver,
        };
    }

    /// <summary>
    /// Logs a decision among several processes when it, or the field, changed: the material to
    /// calibrate the rules with, as 1.x logs it.
    /// </summary>
    private void LogResolution(CaptureTargetResolution resolution, IReadOnlyList<CaptureTargetCandidate> candidates)
    {
        if (candidates.Count < 2)
        {
            return;
        }

        var line = $"{resolution.Target?.Name ?? "none"} - {resolution.Reason}: {resolution.Detail}. Candidates: "
            + string.Join("; ", candidates.Select(CaptureTargetResolver.Describe));
        var key = $"{resolution.Target?.ProcessId}|{resolution.Reason}|{string.Join(',', candidates.Select(c => c.ProcessId))}";

        if (key != _lastTargetLog)
        {
            _lastTargetLog = key;
            _logger.LogInformation("Capture target: {Line}", line);
        }
    }

    private static string Key(CaptureTargetReason reason)
    {
        var name = reason.ToString();

        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    private void OnDemandChanged(DemandChange change)
    {
        if (change.Key != DemandKeys.ProcessList)
        {
            return;
        }

        if (change.Kind == DemandChangeKind.Activated)
        {
            lock (_gate)
            {
                _wanted = true;
            }

            _ = StartWatchingAsync();
        }
        else if (change.Kind == DemandChangeKind.Deactivated)
        {
            lock (_gate)
            {
                _wanted = false;
            }

            _ = StopWatchingAsync();
        }
    }

    private async Task StartWatchingAsync()
    {
        if (!_source.Availability.IsAvailable)
        {
            // What a source says about itself may change while the list is demanded: PresentMon is
            // either installed or not, but the Linux layers are reached through something that can
            // start after the capture view was opened. So the question is asked again with every
            // poll for as long as the demand lasts, instead of once.
            lock (_gate)
            {
                if (_wanted && !_disposed && !_watching)
                {
                    _retry ??= _time.CreateTimer(_ => _ = StartWatchingAsync(), null, PollInterval, PollInterval);
                }
            }

            return;
        }

        try
        {
            var watch = await _source.WatchAsync();

            lock (_gate)
            {
                if (_disposed || _watching || !_wanted)
                {
                    _ = watch.DisposeAsync();

                    return;
                }

                _retry?.Dispose();
                _retry = null;
                _watch = watch;
                _watching = true;
                _timer = _time.CreateTimer(_ => _ = PollAsync(), null, PollInterval, PollInterval);
            }

            _logger.LogInformation("Process list: watching {Source}.", _source.Info.Name);
            await RefreshAsync();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "Process list: the frame source could not be started.");
        }
    }

    private async Task StopWatchingAsync()
    {
        IAsyncDisposable? watch;

        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            _retry?.Dispose();
            _retry = null;
            watch = _watch;
            _watch = null;
            _watching = false;
        }

        if (watch is not null)
        {
            await watch.DisposeAsync();
            _logger.LogInformation("Process list: nothing demands it any more; {Source} stands down.", _source.Info.Name);
        }

        await RefreshAsync();
    }

    private async Task PollAsync()
    {
        try
        {
            await RefreshAsync();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "Process list: refresh failed.");
        }
    }

    private void ReleaseViewLease()
    {
        lock (_gate)
        {
            _viewLease?.Dispose();
            _viewLease = null;
        }
    }
}
