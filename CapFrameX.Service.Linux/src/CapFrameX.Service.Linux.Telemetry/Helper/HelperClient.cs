using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Helper;

/// <summary>
/// The service's connection to one telemetry helper: connected with the first read of a value that
/// needs it, closed when no such value was read for a grace period.
/// </summary>
/// <remarks>
/// <para>
/// <b>Reading.</b> The helper sends the averages of the subscribed values once per interval, on its
/// own timer. The client does not wait for them: a read takes what arrived since the previous read
/// - one message, or several when the helper's interval is shorter - and hands out their mean,
/// weighted by the time each covers, so a value is the mean since the previous read as the other
/// powers and loads of the source are. When nothing arrived since, the last value stands, for at
/// most a few intervals. The subscription follows the reads: its interval is the time between them
/// (never under the helper's 100 ms), and a value that was not read for the grace period is
/// dropped from it.
/// </para>
/// <para>
/// <b>Failures.</b> A helper that is not installed, that refuses the connection, does not answer
/// within <see cref="HelloTimeout"/>, closes the connection or sends anything the protocol does not
/// have, costs no read more than the attempt: the values read <c>null</c>, <see cref="State"/> and
/// <see cref="Problem"/> say why, and the next attempt waits <see cref="RetryAfterFailure"/>. A
/// connection the helper closed is tried again at once the first time - the helper was restarted -
/// and like a failure after that.
/// </para>
/// <para>
/// A connection blocks the read that makes it until the catalogue arrived: systemd starts the
/// helper first, which takes milliseconds. Everything else does not wait.
/// </para>
/// </remarks>
internal sealed class HelperClient : ILinuxTelemetryHelper
{
    /// <summary>How long the helper may take to start and send its catalogue.</summary>
    public static readonly TimeSpan HelloTimeout = TimeSpan.FromSeconds(2);

    /// <summary>How long to leave a helper alone that failed.</summary>
    public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The shortest grace period: a value not read for this long, at least, leaves the subscription,
    /// and a connection none of whose values was read is closed. Short, because the sensor hub has a
    /// grace period of its own (it reads on for 5 s after the last lease is gone) and the helper
    /// stays 10 s after its last client: the helper leaves about 11 s after the last read.
    /// </summary>
    public static readonly TimeSpan MinimumGracePeriod = TimeSpan.FromSeconds(1);

    /// <summary>How often an open connection looks whether it is still read.</summary>
    public static readonly TimeSpan IdleCheck = TimeSpan.FromMilliseconds(500);

    /// <summary>The interval asked for before the reads have shown theirs: the sensor hub's default.</summary>
    public const int DefaultIntervalMs = 250;

    /// <summary>The longest interval asked for: a slower reader gets the mean of several messages.</summary>
    public const int MaximumIntervalMs = 2000;

    private const int SpacingSamples = 4;

    private readonly Lock _lock = new();
    private readonly IHelperTransport _transport;
    private readonly TimeProvider _time;
    private readonly Dictionary<HelperValueKey, Handle> _handles = [];
    private readonly Dictionary<uint, Handle> _subscribed = [];
    private readonly byte[] _buffer = new byte[HelperProtocol.MaxMessage + 1];
    private readonly Queue<TimeSpan> _spacings = new();

    private IHelperConnection? _connection;
    private Dictionary<HelperValueKey, HelperValueInfo>? _catalogue;
    private ITimer? _idleTimer;
    private HelperState? _state;
    private string? _problem;
    private uint _access;
    private int _intervalMs;
    private int _grantedMs;
    private long? _failedAt;
    private long? _lostAt;
    private long _lastReadAt;
    private object? _lastPass;
    private long _lastPassAt;

    /// <summary>Creates the client; connects to nothing.</summary>
    /// <param name="socketPath">The helper's socket.</param>
    /// <param name="transport">How sockets are reached.</param>
    /// <param name="time">The clock of the grace period and the retries.</param>
    public HelperClient(string socketPath, IHelperTransport? transport = null, TimeProvider? time = null)
    {
        SocketPath = socketPath;
        _transport = transport ?? new UnixSeqpacketTransport();
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The helper's socket.</summary>
    public string SocketPath { get; }

    /// <summary>Whether a connection is open now.</summary>
    public bool IsConnected
    {
        get
        {
            lock (_lock)
            {
                return _connection is not null;
            }
        }
    }

    /// <summary>The interval of the subscription, in milliseconds; 0 without one.</summary>
    public int SubscribedIntervalMs
    {
        get
        {
            lock (_lock)
            {
                return _subscribed.Count > 0 ? _intervalMs : 0;
            }
        }
    }

    /// <inheritdoc />
    public bool IsInstalled => _transport.Exists(SocketPath);

    /// <inheritdoc />
    public HelperState State
    {
        get
        {
            lock (_lock)
            {
                return _state ?? (IsInstalled ? HelperState.Installed : HelperState.NotInstalled);
            }
        }
    }

    /// <inheritdoc />
    public string? Problem
    {
        get
        {
            lock (_lock)
            {
                return _state == HelperState.Failed ? _problem : null;
            }
        }
    }

    /// <inheritdoc />
    public uint Access
    {
        get
        {
            lock (_lock)
            {
                return _access;
            }
        }
    }

    /// <summary>The grace period now: a few times the time between reads, so a slow reader keeps its connection.</summary>
    public TimeSpan GracePeriod
    {
        get
        {
            lock (_lock)
            {
                return Grace();
            }
        }
    }

    /// <inheritdoc />
    public double? Read(ReadPass pass, HelperValueKey key)
    {
        Handle handle;

        lock (_lock)
        {
            if (!_handles.TryGetValue(key, out handle!))
            {
                handle = new Handle(key);
                _handles.Add(key, handle);
            }
        }

        return pass.Once(handle, current => ReadNow(current, handle));
    }

    /// <summary>
    /// Closes the connection when no value was read for the grace period. The timer of an open
    /// connection calls it every <see cref="IdleCheck"/>; tests call it themselves.
    /// </summary>
    public void CloseIfIdle()
    {
        lock (_lock)
        {
            if (_connection is not null && _time.GetElapsedTime(_lastReadAt) >= Grace())
            {
                Close();
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            Close();
        }
    }

    private double? ReadNow(ReadPass pass, Handle handle)
    {
        lock (_lock)
        {
            var now = _time.GetTimestamp();

            if (!ReferenceEquals(pass, _lastPass))
            {
                // The first value of a pass: the time since the previous pass is the time between reads.
                if (_lastPass is not null)
                {
                    _spacings.Enqueue(_time.GetElapsedTime(_lastPassAt, now));

                    while (_spacings.Count > SpacingSamples)
                    {
                        _spacings.Dequeue();
                    }
                }

                _lastPass = pass;
                _lastPassAt = now;
                Housekeeping(now);
            }

            _lastReadAt = now;
            handle.LastAskedAt = now;

            if (!EnsureConnected(now))
            {
                return null;
            }

            Drain();

            if (_connection is null || _catalogue is null)
            {
                return null;
            }

            if (!handle.Subscribed)
            {
                if (_catalogue.TryGetValue(handle.Key, out var info))
                {
                    handle.Subscribe(info);
                    _subscribed[info.Id] = handle;
                    SendSubscription();
                }

                return null;
            }

            return handle.Take(now, _time, Math.Max(_intervalMs, _grantedMs));
        }
    }

    /// <summary>Once per pass: the interval follows the reads, and values nobody reads leave.</summary>
    private void Housekeeping(long now)
    {
        if (_connection is null)
        {
            return;
        }

        var grace = Grace();
        var changed = false;

        foreach (var (id, handle) in _subscribed.ToArray())
        {
            if (_time.GetElapsedTime(handle.LastAskedAt, now) >= grace)
            {
                handle.Unsubscribe();
                _subscribed.Remove(id);
                changed = true;
            }
        }

        var desired = DesiredInterval();

        if (_subscribed.Count > 0 && Math.Abs(desired - _intervalMs) > _intervalMs / 4)
        {
            changed = true;
        }

        if (changed)
        {
            SendSubscription();
        }
    }

    private int DesiredInterval()
    {
        if (_spacings.Count < 2)
        {
            return _intervalMs > 0 ? _intervalMs : DefaultIntervalMs;
        }

        var sorted = _spacings.Order().ToArray();
        var median = sorted[sorted.Length / 2].TotalMilliseconds;

        // In steps of 50 ms: a sensor hub that reads every 250 ms does so give or take a few.
        var rounded = (int)(Math.Round(median / 50d, MidpointRounding.AwayFromZero) * 50);

        return Math.Clamp(rounded, HelperProtocol.MinIntervalMs, MaximumIntervalMs);
    }

    private TimeSpan Grace()
    {
        var spacing = _spacings.Count > 0 ? _spacings.Max() : TimeSpan.Zero;

        return spacing * 2 > MinimumGracePeriod ? spacing * 2 : MinimumGracePeriod;
    }

    private bool EnsureConnected(long now)
    {
        if (_connection is not null)
        {
            return true;
        }

        if (_failedAt is { } failed && _time.GetElapsedTime(failed, now) < RetryAfterFailure)
        {
            return false;
        }

        if (!_transport.Exists(SocketPath))
        {
            Fail(now, HelperState.NotInstalled, $"its socket {SocketPath} does not exist");
            return false;
        }

        IHelperConnection? connection = null;

        try
        {
            connection = _transport.Connect(SocketPath);
            connection.Send(HelperMessages.Hello());

            var (catalogue, access) = ReceiveCatalogue(connection, now);

            _connection = connection;
            _catalogue = catalogue;
            _access = access;
            _state = HelperState.Answering;
            _problem = null;
            _failedAt = null;
            _intervalMs = DesiredInterval();
            _idleTimer ??= _time.CreateTimer(static state => ((HelperClient)state!).CloseIfIdle(), this, IdleCheck, IdleCheck);

            // The values read lately are asked for again at once, so a helper that was restarted
            // does not cost them a read more than the new subscription needs.
            foreach (var handle in _handles.Values)
            {
                handle.Unsubscribe();

                if (_time.GetElapsedTime(handle.LastAskedAt, now) < Grace() && catalogue.TryGetValue(handle.Key, out var info))
                {
                    handle.Subscribe(info);
                    _subscribed[info.Id] = handle;
                }
            }

            if (_subscribed.Count > 0)
            {
                SendSubscription();
            }

            return _connection is not null;
        }
        catch (HelperUnreachableException exception)
        {
            connection?.Dispose();
            Fail(now, exception.Installed ? HelperState.Failed : HelperState.NotInstalled, exception.Message);
        }
        catch (HelperProtocolException exception)
        {
            connection?.Dispose();
            Fail(now, HelperState.Failed, $"it answered with something this version does not understand ({exception.Message})");
        }
        catch (TimeoutException)
        {
            connection?.Dispose();
            Fail(now, HelperState.Failed, $"it did not send its catalogue within {HelloTimeout.TotalSeconds:0} s");
        }
        catch (IOException exception)
        {
            connection?.Dispose();
            Fail(now, HelperState.Failed, $"the connection broke: {exception.Message}");
        }

        return false;
    }

    private (Dictionary<HelperValueKey, HelperValueInfo> Catalogue, uint Access) ReceiveCatalogue(IHelperConnection connection, long start)
    {
        var values = new List<HelperValueInfo>();
        int? total = null;
        uint access = 0;

        while (total is null || values.Count < total)
        {
            var left = HelloTimeout - _time.GetElapsedTime(start);

            if (left <= TimeSpan.Zero)
            {
                throw new TimeoutException();
            }

            var length = connection.Receive(_buffer, left);

            if (length < 0)
            {
                throw new TimeoutException();
            }

            if (length == 0)
            {
                throw new IOException("the helper closed the connection before it sent its catalogue");
            }

            var (type, payload) = HelperMessages.Split(_buffer.AsMemory(0, length));

            if (type != HelperMessageType.Catalog)
            {
                throw new HelperProtocolException($"message type {(uint)type:x} before the catalogue");
            }

            var part = HelperMessages.ParseCatalog(payload.Span);

            if (!part.Accepted)
            {
                throw new HelperProtocolException("the helper speaks another protocol version and refused this one");
            }

            if ((total is not null && part.Total != total) || part.First != values.Count)
            {
                throw new HelperProtocolException($"a catalogue part from {part.First} of {part.Total} where {values.Count} of {total} were expected");
            }

            total = part.Total;
            access = part.Access;
            values.AddRange(part.Values);
        }

        var catalogue = new Dictionary<HelperValueKey, HelperValueInfo>();

        foreach (var value in values)
        {
            if (value.Id >= values.Count)
            {
                throw new HelperProtocolException($"a value with id {value.Id} in a catalogue of {values.Count}");
            }

            catalogue.TryAdd(value.Key, value);
        }

        return (catalogue, access);
    }

    /// <summary>Takes in what the helper sent since the previous read.</summary>
    private void Drain()
    {
        while (_connection is { } connection)
        {
            int length;

            try
            {
                length = connection.Receive(_buffer, TimeSpan.Zero);
            }
            catch (IOException exception)
            {
                Lost($"the connection broke: {exception.Message}");
                return;
            }

            if (length < 0)
            {
                return;
            }

            if (length == 0)
            {
                Lost("the helper closed the connection");
                return;
            }

            try
            {
                var (type, payload) = HelperMessages.Split(_buffer.AsMemory(0, length));

                if (type != HelperMessageType.Values)
                {
                    throw new HelperProtocolException($"message type {(uint)type:x} where values were expected");
                }

                var message = HelperMessages.ParseValues(payload.Span);

                // What the helper grants may be longer than what was asked: registers once a second.
                _grantedMs = (int)Math.Min(message.IntervalMs, (uint)HelperProtocol.MaxIntervalMs);

                foreach (var reading in message.Readings)
                {
                    if (_subscribed.TryGetValue(reading.Id, out var handle))
                    {
                        handle.Apply(reading, message.IntervalNs, _time.GetTimestamp());
                    }
                }
            }
            catch (HelperProtocolException exception)
            {
                Close();
                Fail(_time.GetTimestamp(), HelperState.Failed, $"it answered with something this version does not understand ({exception.Message})");
                return;
            }
        }
    }

    private void SendSubscription()
    {
        if (_connection is null)
        {
            return;
        }

        _intervalMs = DesiredInterval();

        try
        {
            _connection.Send(HelperMessages.Subscribe((uint)_intervalMs, [.. _subscribed.Keys.Order()]));
        }
        catch (IOException exception)
        {
            Lost($"the connection broke: {exception.Message}");
        }
    }

    /// <summary>The helper closed the connection: a restart is taken in stride once, then it counts as a failure.</summary>
    private void Lost(string problem)
    {
        var now = _time.GetTimestamp();
        var again = _lostAt is { } lost && _time.GetElapsedTime(lost, now) < RetryAfterFailure;

        Close();
        _lostAt = now;

        if (again)
        {
            Fail(now, HelperState.Failed, problem);
        }
        else
        {
            _state = HelperState.Installed;
        }
    }

    private void Fail(long now, HelperState state, string problem)
    {
        _state = state;
        _problem = problem;
        _failedAt = now;
    }

    private void Close()
    {
        _idleTimer?.Dispose();
        _idleTimer = null;
        _connection?.Dispose();
        _connection = null;
        _catalogue = null;

        foreach (var handle in _handles.Values)
        {
            handle.Unsubscribe();
        }

        _subscribed.Clear();
    }

    /// <summary>One value as the readers ask for it, and what arrived for it since its previous read.</summary>
    private sealed class Handle(HelperValueKey key)
    {
        private double _weightedSum;
        private double _weight;
        private double? _flag;
        private double? _last;
        private long _lastAt;
        private bool _unavailable;

        public HelperValueKey Key { get; } = key;

        public HelperValueInfo? Info { get; private set; }

        public bool Subscribed => Info is not null;

        public long LastAskedAt { get; set; }

        public void Subscribe(HelperValueInfo info)
        {
            Info = info;
            Reset();
        }

        public void Unsubscribe()
        {
            Info = null;
            Reset();
        }

        public void Apply(HelperReading reading, ulong intervalNs, long now)
        {
            if (Info is not { } info)
            {
                return;
            }

            switch (reading.Status)
            {
                case HelperReadingStatus.Ok:
                    var value = HelperMessages.ToCatalogueUnit(info.Kind, reading.Value);

                    if (info.Kind == HelperValueKind.Flag)
                    {
                        _flag = Math.Max(_flag ?? 0d, value);
                    }
                    else
                    {
                        var weight = intervalNs > 0 ? intervalNs : 1d;
                        _weightedSum += value * weight;
                        _weight += weight;
                    }

                    _unavailable = false;
                    _lastAt = now;
                    break;

                case HelperReadingStatus.Unavailable:
                    _unavailable = true;
                    _last = null;
                    break;
            }
        }

        public double? Take(long now, TimeProvider time, int intervalMs)
        {
            if (Info is not { } info)
            {
                return null;
            }

            double? fresh = info.Kind == HelperValueKind.Flag
                ? _flag
                : _weight > 0 ? _weightedSum / _weight : null;

            if (fresh is { } value)
            {
                _weightedSum = 0;
                _weight = 0;
                _flag = null;
                _last = Numbers.Round(value, Digits(info.Kind));

                return _last;
            }

            if (_unavailable)
            {
                return null;
            }

            // Read faster than the helper samples: the last message stands, as long as it is recent.
            var stands = TimeSpan.FromMilliseconds((3 * Math.Max(intervalMs, HelperProtocol.MinIntervalMs)) + 1000);

            return _last is not null && time.GetElapsedTime(_lastAt, now) <= stands ? _last : null;
        }

        private void Reset()
        {
            _weightedSum = 0;
            _weight = 0;
            _flag = null;
            _last = null;
            _unavailable = false;
        }

        private static int Digits(HelperValueKind kind) => kind switch
        {
            HelperValueKind.Power => 2,
            HelperValueKind.Share => 1,
            HelperValueKind.Voltage => 3,
            _ => 0,
        };
    }
}
