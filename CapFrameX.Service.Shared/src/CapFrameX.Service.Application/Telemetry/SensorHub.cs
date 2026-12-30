using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Application.Telemetry;

/// <summary>A lease, or why there is none.</summary>
/// <param name="Lease">The lease, when it was taken or renewed.</param>
/// <param name="Error">Why not, phrased for the user; <c>null</c> for a lease that has ended.</param>
/// <param name="Invalid">Whether the request itself was at fault, rather than the machine.</param>
public readonly record struct SensorLeaseResult(SensorLeaseDto? Lease, string? Error, bool Invalid = false);

/// <summary>One read of the hub: every sensor that is needed, read at one moment.</summary>
/// <param name="Timestamp">
/// When the values were read, as <see cref="TimeProvider.GetTimestamp"/> counts: the clock the frames
/// of a capture are timed on, which the wall clock of <paramref name="At"/> is not.
/// </param>
/// <param name="At">When the values were read, on the wall clock.</param>
/// <param name="Samples">What was read.</param>
public readonly record struct SensorReadings(long Timestamp, DateTimeOffset At, IReadOnlyList<SensorSample> Samples);

/// <summary>
/// Reads the sensors while somebody needs them, and not otherwise.
/// </summary>
/// <remarks>
/// <para>
/// Demand is per sensor, through the <see cref="DemandRegistry"/>: whatever needs a sensor - the
/// sensor view, a capture that logs it, later the overlay - holds a lease on
/// <see cref="DemandKeys.Sensor"/>, and the hub reads exactly the sensors that have one. Without a
/// single lease there is no timer and no read; the hardware is not touched (architecture plan 8.1).
/// </para>
/// <para>
/// A view cannot hold a registry lease across HTTP requests, so it holds one of the hub's own
/// (<see cref="Acquire"/>), which holds the registry leases for it and ends by itself unless it is
/// renewed - a window that closed without saying so stops the reading too. While at least one such
/// lease is held the hub publishes <c>sensors.snapshot</c> on the event stream, no more often than
/// <see cref="SnapshotSpacing"/>, with the values and the statistics over each window a lease asked
/// for. It is made to be looked at: a value is the mean over <see cref="ValueSpan"/>, not the one
/// reading that happened to be the last. The statistics and the captures have every reading.
/// </para>
/// <para>
/// The readings are kept for <see cref="LongestWindow"/> while the sensors are read, so the
/// statistics and the charts of a window can be answered, and forgotten when the reading stops.
/// </para>
/// <para>
/// Who needs every reading rather than a window of them - a capture that logs its sensors, which
/// may run longer than the window - listens to the reads (<see cref="AddReadListener"/>) and keeps
/// its own.
/// </para>
/// </remarks>
public sealed class SensorHub : IAsyncDisposable
{
    /// <summary>How long a view's lease lasts without being renewed.</summary>
    public static readonly TimeSpan LeaseLifetime = TimeSpan.FromSeconds(30);

    /// <summary>The longest window a lease can ask for, and how far back readings are kept.</summary>
    public static readonly TimeSpan LongestWindow = TimeSpan.FromMinutes(10);

    /// <summary>The window a lease gets when it names none.</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The time between two snapshots, and between two points of <see cref="History"/>: as often as a
    /// number can change and still be read. Reading faster than this makes the statistics and what a
    /// capture logs finer, not the view faster.
    /// </summary>
    public static readonly TimeSpan SnapshotSpacing = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Over how long a shown value is the mean of the readings. A processor's power and load jump
    /// between two readings by more than they change in a minute; two seconds take half of that out
    /// and are still a second behind at most.
    /// </summary>
    public static readonly TimeSpan ValueSpan = TimeSpan.FromSeconds(2);

    /// <summary>The shortest polling interval the settings accept.</summary>
    public const int MinimumPollingIntervalMs = 100;

    /// <summary>The longest polling interval the settings accept.</summary>
    public const int MaximumPollingIntervalMs = 10_000;

    /// <summary>The polling interval CapFrameX 1.x reads sensors at.</summary>
    public const int DefaultPollingIntervalMs = 250;

    /// <summary>
    /// How much earlier than it is due a read may come and still be published. Timers fire a little
    /// early now and then, and a read takes longer one time than the next; without this such a
    /// snapshot would wait for the read after it. Less than the shortest polling interval.
    /// </summary>
    private static readonly TimeSpan SnapshotTolerance = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// The kind of sensor whose value is a state or a ratio in steps, such as whether a power limit
    /// holds the processor back. The mean of two states is none, so these are shown as last read.
    /// </summary>
    private const string StateSensorType = "factor";

    private readonly ITelemetrySource _source;
    private readonly DemandRegistry _demand;
    private readonly IBridgeEventPublisher _events;
    private readonly Func<SensorSettingsDto> _settings;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _catalogGate = new(1, 1);
    private readonly CancellationTokenSource _stopping = new();
    private readonly SensorHistory _history = new(LongestWindow);
    private readonly Dictionary<string, ViewLease> _leases = new(StringComparer.Ordinal);
    private readonly List<Action<SensorReadings>> _readListeners = [];
    private Action<SensorReadings>[] _readListenerSnapshot = [];

    private IReadOnlyList<SensorDescriptor>? _catalog;
    private HashSet<string> _states = new(StringComparer.Ordinal);
    private string? _catalogError;
    private HashSet<string> _active = new(StringComparer.Ordinal);
    private ITimer? _timer;
    private TimeSpan _interval;
    private DateTimeOffset _snapshotDue = DateTimeOffset.MinValue;
    private int _reading;
    private bool _readFailed;
    private bool _disposed;

    /// <summary>Creates the hub.</summary>
    /// <param name="source">The platform's sensors.</param>
    /// <param name="demand">Who needs which sensor.</param>
    /// <param name="events">Where snapshots go.</param>
    /// <param name="settings">The user's sensor settings as they are at the moment of asking.</param>
    /// <param name="time">The clock, so the polling and the leases are testable.</param>
    /// <param name="logger">Records failed reads.</param>
    public SensorHub(
        ITelemetrySource source,
        DemandRegistry demand,
        IBridgeEventPublisher events,
        Func<SensorSettingsDto> settings,
        TimeProvider? time = null,
        ILogger<SensorHub>? logger = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _demand = demand ?? throw new ArgumentNullException(nameof(demand));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;

        _demand.Changed += OnDemandChanged;
    }

    /// <summary>Whether the sensors are being read.</summary>
    public bool IsPolling
    {
        get
        {
            lock (_gate)
            {
                return _timer is not null;
            }
        }
    }

    /// <summary>The sensors being read.</summary>
    public IReadOnlyCollection<string> ActiveSensorIds
    {
        get
        {
            lock (_gate)
            {
                return [.. _active];
            }
        }
    }

    /// <summary>How often the sensors are read at the moment; <c>null</c> while they are not.</summary>
    public TimeSpan? PollingInterval
    {
        get
        {
            lock (_gate)
            {
                return _timer is null ? null : _interval;
            }
        }
    }

    /// <summary>The catalogue: the hardware, its sensors and what is logged.</summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    public async Task<SensorsResponse> GetCatalogAsync(CancellationToken cancellationToken = default)
    {
        var sensors = await LoadCatalogAsync(refresh: false, cancellationToken);

        return Describe(sensors);
    }

    /// <summary>Asks the source for its hardware again: after a device was plugged in, or a driver changed.</summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    public async Task<SensorsResponse> RefreshAsync(CancellationToken cancellationToken = default)
    {
        var sensors = await LoadCatalogAsync(refresh: true, cancellationToken);
        var catalog = Describe(sensors);

        _events.Publish(BridgeEventTypes.SensorsDeviceChanged, catalog);

        return catalog;
    }

    /// <summary>Every sensor of this machine, in the catalogue's order; none where the source offers none.</summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    public Task<IReadOnlyList<SensorDescriptor>> GetSensorsAsync(CancellationToken cancellationToken = default) =>
        LoadCatalogAsync(refresh: false, cancellationToken);

    /// <summary>The sensors, where they have been looked for already; <c>null</c> before that. Asks no hardware.</summary>
    public IReadOnlyList<SensorDescriptor>? KnownSensors => Volatile.Read(ref _catalog);

    /// <summary>The sensors captures log, by id, in the catalogue's order.</summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    public async Task<IReadOnlyList<string>> GetLoggedSensorIdsAsync(CancellationToken cancellationToken = default) =>
        [.. (await GetLoggedSensorsAsync(cancellationToken)).Select(sensor => sensor.Id)];

    /// <summary>The sensors captures log, in the catalogue's order.</summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    public async Task<IReadOnlyList<SensorDescriptor>> GetLoggedSensorsAsync(CancellationToken cancellationToken = default)
    {
        var sensors = await LoadCatalogAsync(refresh: false, cancellationToken);
        var logged = _settings().Logged;

        return [.. sensors.Where(sensor => SensorCatalog.IsLogged(sensor, logged))];
    }

    /// <summary>
    /// Why no sensor can be read, phrased for the user: the machine has no source, or its hardware
    /// could not be enumerated the last time it was asked. <c>null</c> when sensors can be read.
    /// </summary>
    public string? ReadProblem =>
        _source.Availability.IsAvailable
            ? _catalogError
            : _source.Availability.Reason ?? "Sensors cannot be read on this machine.";

    /// <summary>
    /// Hands every read to a listener until the returned handle is disposed: all sensors that are
    /// being read, not only the listener's. Listening is no demand - the listener holds its leases
    /// on <see cref="DemandKeys.Sensor"/> itself. Called on the thread that read, one read at a
    /// time; keep it short.
    /// </summary>
    /// <param name="listener">Receives each read.</param>
    public IDisposable AddReadListener(Action<SensorReadings> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);

        lock (_gate)
        {
            _readListeners.Add(listener);
            _readListenerSnapshot = [.. _readListeners];
        }

        return new Removal(() =>
        {
            lock (_gate)
            {
                _readListeners.Remove(listener);
                _readListenerSnapshot = [.. _readListeners];
            }
        });
    }

    /// <summary>
    /// Takes a lease for live values: the sensors are read from now on, and the event stream
    /// carries snapshots of them until the lease is released or runs out.
    /// </summary>
    /// <param name="request">Which sensors, and over which window the statistics run.</param>
    /// <param name="cancellationToken">Cancels the first read.</param>
    public async Task<SensorLeaseResult> Acquire(SensorLeaseRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryWindow(request.WindowSeconds, out var window, out var windowError))
        {
            return new SensorLeaseResult(null, windowError, Invalid: true);
        }

        if (!_source.Availability.IsAvailable)
        {
            return new SensorLeaseResult(null, _source.Availability.Reason ?? "Sensors cannot be read on this machine.");
        }

        var catalog = await LoadCatalogAsync(refresh: false, cancellationToken);

        if (_catalogError is { } error)
        {
            return new SensorLeaseResult(null, error);
        }

        var known = catalog.Select(sensor => sensor.Id).ToHashSet(StringComparer.Ordinal);

        // A sensor the catalogue does not know - one of a card that was taken out, say - would only
        // keep the timer running for a value that never comes.
        var named = request.SensorIds is { Count: > 0 } wanted
            ? wanted.Where(known.Contains).Distinct(StringComparer.Ordinal).ToArray()
            : null;

        // Who wants every sensor does not wake those that are read only when chosen. They are in the lease all the same:
        // while somebody else has one read, its value is in the snapshots of this one too.
        string[] ids = named ?? [.. known];
        var demanded = named ?? [.. catalog.Where(sensor => !sensor.OnlyWhenChosen).Select(sensor => sensor.Id).Distinct(StringComparer.Ordinal)];

        var lease = new ViewLease(Guid.NewGuid().ToString("N"), ids, window);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            lease.Expiry = _time.CreateTimer(
                static state => ((Action)state!)(),
                (Action)(() => Expire(lease.Id)),
                LeaseLifetime,
                Timeout.InfiniteTimeSpan);

            _leases.Add(lease.Id, lease);
        }

        // Outside the lock: the registry reports each new key back to this hub, synchronously.
        foreach (var id in demanded)
        {
            lease.Demand.Add(_demand.Acquire(DemandKeys.Sensor(id)));
        }

        // Read once at once, so the view has values now and not one interval from now.
        await ReadAsync(forceSnapshot: true);

        return new SensorLeaseResult(Describe(lease), null);
    }

    /// <summary>Keeps a lease alive, and changes its window if one is named.</summary>
    /// <param name="leaseId">The lease.</param>
    /// <param name="windowSeconds">The new window, or <c>null</c> to keep it.</param>
    /// <returns>The lease, or an error when it ran out or the window is not one the hub keeps.</returns>
    public SensorLeaseResult Renew(string leaseId, int? windowSeconds = null)
    {
        TimeSpan window = default;

        if (windowSeconds is not null && !TryWindow(windowSeconds, out window, out var windowError))
        {
            return new SensorLeaseResult(null, windowError, Invalid: true);
        }

        lock (_gate)
        {
            if (!_leases.TryGetValue(leaseId, out var lease))
            {
                return new SensorLeaseResult(null, null);
            }

            lease.Expiry?.Change(LeaseLifetime, Timeout.InfiniteTimeSpan);

            if (windowSeconds is not null)
            {
                lease.Window = window;
            }

            return new SensorLeaseResult(Describe(lease), null);
        }
    }

    /// <summary>Ends a lease. The sensors stop being read once nothing else needs them.</summary>
    /// <param name="leaseId">The lease.</param>
    /// <returns>Whether there was such a lease.</returns>
    public bool Release(string leaseId)
    {
        ViewLease? lease;

        lock (_gate)
        {
            if (!_leases.Remove(leaseId, out lease))
            {
                return false;
            }

            lease.Expiry?.Dispose();
        }

        foreach (var demand in lease.Demand)
        {
            demand.Dispose();
        }

        return true;
    }

    /// <summary>
    /// What the snapshots of a window back from the latest reading had, or would have had: a view that
    /// opens beside a running capture draws its past as it draws what comes.
    /// </summary>
    /// <param name="sensorIds">The sensors; <c>null</c> or empty for every sensor being read.</param>
    /// <param name="windowSeconds">How far back, in seconds; at most <see cref="LongestWindow"/>.</param>
    public SensorHistoryDto History(IReadOnlyCollection<string>? sensorIds, int windowSeconds)
    {
        var window = TimeSpan.FromSeconds(Math.Clamp(windowSeconds, 1, (int)LongestWindow.TotalSeconds));

        lock (_gate)
        {
            IReadOnlyCollection<string> ids = sensorIds is { Count: > 0 } ? sensorIds : [.. _active];
            var (times, series) = _history.Slice(ids, window, SnapshotSpacing, SnapshotTolerance, SpanOf);

            return new SensorHistoryDto(times, [.. series.Select(item => new SensorSeriesDto(item.Id, item.Values))]);
        }
    }

    /// <summary>What one sensor read over a window back from the latest reading.</summary>
    /// <param name="sensorId">The sensor.</param>
    /// <param name="window">How far back.</param>
    public SensorStatistics Statistics(string sensorId, TimeSpan window)
    {
        lock (_gate)
        {
            return _history.Statistics(sensorId, window);
        }
    }

    /// <summary>Reads the sensors being read once, now. The timer does this at every interval.</summary>
    public Task ReadNowAsync() => ReadAsync(forceSnapshot: false);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        ViewLease[] leases;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _timer?.Dispose();
            _timer = null;
            leases = [.. _leases.Values];
            _leases.Clear();
        }

        _demand.Changed -= OnDemandChanged;
        await _stopping.CancelAsync();

        foreach (var lease in leases)
        {
            lease.Expiry?.Dispose();

            foreach (var demand in lease.Demand)
            {
                demand.Dispose();
            }
        }

        _stopping.Dispose();
        _catalogGate.Dispose();
    }

    private async Task<IReadOnlyList<SensorDescriptor>> LoadCatalogAsync(bool refresh, CancellationToken cancellationToken)
    {
        if (!refresh && Volatile.Read(ref _catalog) is { } cached)
        {
            return cached;
        }

        if (!_source.Availability.IsAvailable)
        {
            return [];
        }

        await _catalogGate.WaitAsync(cancellationToken);

        try
        {
            if (!refresh && _catalog is { } loaded)
            {
                return loaded;
            }

            try
            {
                var sensors = await _source.GetSensorsAsync(cancellationToken);
                _catalogError = null;
                Volatile.Write(ref _states, sensors
                    .Where(sensor => string.Equals(sensor.Type, StateSensorType, StringComparison.OrdinalIgnoreCase))
                    .Select(sensor => sensor.Id)
                    .ToHashSet(StringComparer.Ordinal));
                Volatile.Write(ref _catalog, sensors);

                return sensors;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Not cached: a driver that was still starting may answer the next time.
                _logger.LogWarning(exception, "The sensors could not be enumerated.");
                _catalogError = $"The sensors could not be enumerated: {exception.Message}";

                return [];
            }
        }
        finally
        {
            _catalogGate.Release();
        }
    }

    private SensorsResponse Describe(IReadOnlyList<SensorDescriptor> sensors)
    {
        var availability = _catalogError is { } error && _source.Availability.IsAvailable
            ? PlatformAvailability.Unavailable(error)
            : _source.Availability;

        return SensorCatalog.Describe(sensors, _settings(), availability, _source.LowLevelAvailability, _source.Description);
    }

    private static SensorLeaseDto Describe(ViewLease lease) =>
        new(lease.Id, (int)LeaseLifetime.TotalMilliseconds, (int)lease.Window.TotalSeconds, lease.SensorIds.Count);

    private static bool TryWindow(int? seconds, out TimeSpan window, out string? error)
    {
        window = DefaultWindow;
        error = null;

        if (seconds is null)
        {
            return true;
        }

        if (seconds < 1 || seconds > LongestWindow.TotalSeconds)
        {
            error = $"windowSeconds has to be between 1 and {LongestWindow.TotalSeconds:0}.";

            return false;
        }

        window = TimeSpan.FromSeconds(seconds.Value);

        return true;
    }

    private void Expire(string leaseId)
    {
        if (Release(leaseId))
        {
            _logger.LogInformation("A sensor lease ran out without being renewed.");
        }
    }

    /// <summary>
    /// Follows the registry: the sensors with a lease are the ones read, and with none left the
    /// timer stops and the readings are forgotten.
    /// </summary>
    private void OnDemandChanged(DemandChange change)
    {
        if (!IsSensorKey(change.Key))
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _active = _demand.ActiveKeys
                .Where(IsSensorKey)
                .Select(key => key[SensorKeyPrefix.Length..^1])
                .ToHashSet(StringComparer.Ordinal);

            if (_active.Count == 0)
            {
                _timer?.Dispose();
                _timer = null;
                _history.Clear();
                _snapshotDue = DateTimeOffset.MinValue;

                return;
            }

            _history.Retain(_active);

            var interval = EffectiveInterval();

            if (_timer is null)
            {
                _interval = interval;
                _timer = _time.CreateTimer(
                    static state => ((SensorHub)state!).OnTimer(),
                    this,
                    interval,
                    interval);
            }
            else if (interval != _interval)
            {
                _interval = interval;
                _timer.Change(interval, interval);
            }
        }
    }

    private void OnTimer() => _ = ReadAsync(forceSnapshot: false);

    /// <summary>
    /// One read of every sensor that is needed. Never two at once: a read that takes longer than
    /// the interval - a slow driver, a GPU waking up - makes the next tick skip rather than queue
    /// up behind it.
    /// </summary>
    private async Task ReadAsync(bool forceSnapshot)
    {
        if (Interlocked.Exchange(ref _reading, 1) == 1)
        {
            return;
        }

        try
        {
            string[] ids;

            lock (_gate)
            {
                if (_disposed || _active.Count == 0)
                {
                    return;
                }

                ids = [.. _active];
            }

            var samples = await _source.ReadAsync(ids, _stopping.Token);
            var timestamp = _time.GetTimestamp();
            var now = _time.GetUtcNow();
            SensorSnapshotDto? snapshot = null;
            Action<SensorReadings>[] listeners;

            lock (_gate)
            {
                if (_disposed || _active.Count == 0)
                {
                    return;
                }

                _history.Append(now, samples);
                _readFailed = false;
                listeners = _readListenerSnapshot;

                // The settings may have changed since the last tick; the next one follows them.
                var interval = EffectiveInterval();

                if (_timer is not null && interval != _interval)
                {
                    _interval = interval;
                    _timer.Change(interval, interval);
                }

                if (_leases.Count > 0 && (forceSnapshot || now + SnapshotTolerance >= _snapshotDue))
                {
                    // Counted from when it was due, not from when it came, so one that came late
                    // does not push back all that follow and the view keeps its beat.
                    _snapshotDue = forceSnapshot || now - _snapshotDue >= SnapshotSpacing
                        ? now + SnapshotSpacing
                        : _snapshotDue + SnapshotSpacing;
                    snapshot = BuildSnapshot(now);
                }
            }

            foreach (var listener in listeners)
            {
                try
                {
                    listener(new SensorReadings(timestamp, now, samples));
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    _logger.LogWarning(exception, "A listener to the sensor reads failed.");
                }
            }

            if (snapshot is not null)
            {
                _events.Publish(BridgeEventTypes.SensorsSnapshot, snapshot);
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // Shutting down.
        }
        catch (Exception exception)
        {
            // Once per run of failures: a sensor that fails four times a second would otherwise
            // fill the log in minutes.
            if (!_readFailed)
            {
                _readFailed = true;
                _logger.LogWarning(exception, "The sensors could not be read.");
            }
        }
        finally
        {
            Volatile.Write(ref _reading, 0);
        }
    }

    private SensorSnapshotDto BuildSnapshot(DateTimeOffset now)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var windows = new SortedSet<int>();

        foreach (var lease in _leases.Values)
        {
            ids.UnionWith(lease.SensorIds);
            windows.Add((int)lease.Window.TotalSeconds);
        }

        var ordered = ids.Where(_active.Contains).Order(StringComparer.Ordinal).ToArray();
        var values = new List<SensorValueDto>(ordered.Length);
        var blocks = new List<SensorWindowDto>(windows.Count);

        foreach (var id in ordered)
        {
            values.Add(new SensorValueDto(id, _history.Mean(id, SpanOf(id))));
        }

        foreach (var seconds in windows)
        {
            var statistics = new List<SensorStatisticsDto>(ordered.Length);

            foreach (var id in ordered)
            {
                var result = _history.Statistics(id, TimeSpan.FromSeconds(seconds));
                statistics.Add(new SensorStatisticsDto(id, result.Minimum, result.Average, result.Maximum));
            }

            blocks.Add(new SensorWindowDto(seconds, statistics));
        }

        return new SensorSnapshotDto(now, (int)_interval.TotalMilliseconds, values, blocks);
    }

    /// <summary>Over how long a sensor's shown value is the mean of its readings.</summary>
    private TimeSpan SpanOf(string sensorId) =>
        Volatile.Read(ref _states).Contains(sensorId) ? TimeSpan.Zero : ValueSpan;

    /// <summary>
    /// The user's polling interval, unless a holder of a lease insists on a shorter one - the most
    /// demanding consumer wins, as in the registry.
    /// </summary>
    private TimeSpan EffectiveInterval()
    {
        var interval = TimeSpan.FromMilliseconds(
            Math.Clamp(_settings().PollingIntervalMs, MinimumPollingIntervalMs, MaximumPollingIntervalMs));

        foreach (var id in _active)
        {
            if (_demand.Interval(DemandKeys.Sensor(id)) is { } demanded && demanded < interval)
            {
                interval = demanded;
            }
        }

        return interval < TimeSpan.FromMilliseconds(MinimumPollingIntervalMs)
            ? TimeSpan.FromMilliseconds(MinimumPollingIntervalMs)
            : interval;
    }

    private const string SensorKeyPrefix = "sensor[";

    private static bool IsSensorKey(string key) =>
        key.StartsWith(SensorKeyPrefix, StringComparison.Ordinal) && key.EndsWith(']');

    private sealed class Removal(Action remove) : IDisposable
    {
        private Action? _remove = remove;

        public void Dispose() => Interlocked.Exchange(ref _remove, null)?.Invoke();
    }

    private sealed class ViewLease(string id, IReadOnlyCollection<string> sensorIds, TimeSpan window)
    {
        public string Id { get; } = id;

        public IReadOnlyCollection<string> SensorIds { get; } = sensorIds;

        public TimeSpan Window { get; set; } = window;

        public ITimer? Expiry { get; set; }

        public List<IDisposable> Demand { get; } = [];
    }
}
