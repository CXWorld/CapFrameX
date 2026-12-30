using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Telemetry;

/// <summary>What one sensor read over a window.</summary>
/// <param name="Now">The latest reading, or <c>null</c> when the sensor gave nothing last time.</param>
/// <param name="Minimum">The lowest reading in the window.</param>
/// <param name="Average">The mean of the readings in the window.</param>
/// <param name="Maximum">The highest reading in the window.</param>
/// <param name="Count">How many readings the window held.</param>
public readonly record struct SensorStatistics(double? Now, double? Minimum, double? Average, double? Maximum, int Count)
{
    /// <summary>A sensor without a single reading.</summary>
    public static SensorStatistics Empty { get; } = new(null, null, null, null, 0);
}

/// <summary>
/// The readings of the sensors that are being read, for as far back as the longest window.
/// </summary>
/// <remarks>
/// <para>
/// One time line for all sensors - every read of the hub is one tick, taken at one moment - and
/// beside it one ring of values per sensor, index for index. A sensor that gave nothing at a tick,
/// or that was not yet being read, holds <see cref="double.NaN"/> there, so the rings never have
/// to be realigned.
/// </para>
/// <para>
/// The statistics are the plain mean, minimum and maximum of the readings in the window, as
/// CapFrameX 1.x reports a capture's sensors. Readings come at the polling interval, so a plain
/// mean is the time-weighted one as long as the interval does not change inside the window.
/// </para>
/// <para>Not thread-safe; the hub reads and writes it under its own lock.</para>
/// </remarks>
/// <param name="maxAge">How far back readings are kept.</param>
public sealed class SensorHistory(TimeSpan maxAge)
{
    private const int InitialCapacity = 64;

    private long[] _times = new long[InitialCapacity];
    private readonly Dictionary<string, double[]> _values = new(StringComparer.Ordinal);
    private int _start;
    private int _count;

    /// <summary>How far back readings are kept.</summary>
    public TimeSpan MaxAge { get; } = maxAge;

    /// <summary>How many ticks are kept.</summary>
    public int Count => _count;

    /// <summary>The sensors that have a ring.</summary>
    public IReadOnlyCollection<string> SensorIds => _values.Keys;

    /// <summary>When the latest tick was taken, if there is one.</summary>
    public DateTimeOffset? Latest => _count == 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(_times[Index(_count - 1)]);

    /// <summary>Adds one tick, and forgets the ticks that are older than <see cref="MaxAge"/> now.</summary>
    /// <param name="at">When the values were read.</param>
    /// <param name="samples">What was read.</param>
    public void Append(DateTimeOffset at, IReadOnlyList<SensorSample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);

        var time = at.ToUnixTimeMilliseconds();
        Evict(time - (long)MaxAge.TotalMilliseconds);

        if (_count == _times.Length)
        {
            Grow();
        }

        var slot = Index(_count);
        _times[slot] = time;
        _count++;

        foreach (var ring in _values.Values)
        {
            ring[slot] = double.NaN;
        }

        foreach (var sample in samples)
        {
            if (!_values.TryGetValue(sample.SensorId, out var ring))
            {
                ring = NewRing(_times.Length);
                _values.Add(sample.SensorId, ring);
            }

            ring[slot] = sample.Value is { } value && double.IsFinite(value) ? value : double.NaN;
        }
    }

    /// <summary>Drops the rings of sensors that are no longer read.</summary>
    /// <param name="sensorIds">The sensors that are still read.</param>
    public void Retain(IReadOnlySet<string> sensorIds)
    {
        ArgumentNullException.ThrowIfNull(sensorIds);

        foreach (var id in _values.Keys.Where(id => !sensorIds.Contains(id)).ToArray())
        {
            _values.Remove(id);
        }
    }

    /// <summary>Forgets everything.</summary>
    public void Clear()
    {
        _values.Clear();
        _times = new long[InitialCapacity];
        _start = 0;
        _count = 0;
    }

    /// <summary>What one sensor read over a window ending at the latest tick.</summary>
    /// <param name="sensorId">The sensor.</param>
    /// <param name="window">How far back from the latest tick.</param>
    public SensorStatistics Statistics(string sensorId, TimeSpan window)
    {
        if (_count == 0 || !_values.TryGetValue(sensorId, out var ring))
        {
            return SensorStatistics.Empty;
        }

        var newest = ring[Index(_count - 1)];
        var from = _times[Index(_count - 1)] - (long)window.TotalMilliseconds;
        var minimum = double.PositiveInfinity;
        var maximum = double.NegativeInfinity;
        var sum = 0d;
        var count = 0;

        for (var offset = _count - 1; offset >= 0; offset--)
        {
            var slot = Index(offset);

            if (_times[slot] < from)
            {
                break;
            }

            var value = ring[slot];

            if (double.IsNaN(value))
            {
                continue;
            }

            minimum = Math.Min(minimum, value);
            maximum = Math.Max(maximum, value);
            sum += value;
            count++;
        }

        return count == 0
            ? SensorStatistics.Empty with { Now = Value(newest) }
            : new SensorStatistics(Value(newest), minimum, sum / count, maximum, count);
    }

    /// <summary>
    /// The mean of a sensor's readings over the last moment, or <c>null</c> when it gave nothing at
    /// the latest tick.
    /// </summary>
    /// <param name="sensorId">The sensor.</param>
    /// <param name="span">How long the moment is; nothing takes the latest reading as it is.</param>
    public double? Mean(string sensorId, TimeSpan span) =>
        _count > 0 && _values.TryGetValue(sensorId, out var ring) ? Mean(ring, _count - 1, span) : null;

    /// <summary>The ticks of a window ending at the latest one, and what the sensors read at each.</summary>
    /// <param name="sensorIds">The sensors to include; one without a ring gets a series of nothing.</param>
    /// <param name="window">How far back from the latest tick.</param>
    /// <param name="spacing">
    /// How far apart the ticks are taken, counted back from the latest one; nothing takes them all.
    /// </param>
    /// <param name="tolerance">How much closer than <paramref name="spacing"/> two of them may be.</param>
    /// <param name="span">
    /// Over how long each sensor's value is the mean, as in <see cref="Mean(string, TimeSpan)"/>;
    /// <c>null</c> gives the readings as they are.
    /// </param>
    public (long[] Times, IReadOnlyList<(string Id, double?[] Values)> Series) Slice(
        IReadOnlyCollection<string> sensorIds,
        TimeSpan window,
        TimeSpan spacing = default,
        TimeSpan tolerance = default,
        Func<string, TimeSpan>? span = null)
    {
        ArgumentNullException.ThrowIfNull(sensorIds);

        var ticks = Ticks((long)window.TotalMilliseconds, (long)spacing.TotalMilliseconds, (long)tolerance.TotalMilliseconds);
        var times = ticks.Select(offset => _times[Index(offset)]).ToArray();
        var series = new List<(string, double?[])>(sensorIds.Count);

        foreach (var id in sensorIds)
        {
            var values = new double?[ticks.Count];

            if (_values.TryGetValue(id, out var ring))
            {
                var over = span?.Invoke(id) ?? TimeSpan.Zero;

                for (var index = 0; index < values.Length; index++)
                {
                    values[index] = Mean(ring, ticks[index], over);
                }
            }

            series.Add((id, values));
        }

        return (times, series);
    }

    /// <summary>The ticks of a window at least a spacing apart, oldest first, the latest always among them.</summary>
    private List<int> Ticks(long window, long spacing, long tolerance)
    {
        var ticks = new List<int>();

        if (_count == 0)
        {
            return ticks;
        }

        var due = _times[Index(_count - 1)];
        var from = due - window;

        for (var offset = _count - 1; offset >= 0; offset--)
        {
            var time = _times[Index(offset)];

            if (time < from)
            {
                break;
            }

            if (time > due + tolerance)
            {
                continue;
            }

            ticks.Add(offset);

            // Counted from the last due time, not from the tick, so a tick that came late does not
            // move all that follow. Where the ticks are further apart than the spacing, each counts.
            due = due - time >= spacing ? time - spacing : due - spacing;
        }

        ticks.Reverse();

        return ticks;
    }

    /// <summary>The mean of the readings up to a tick and less than <paramref name="span"/> before it.</summary>
    private double? Mean(double[] ring, int tick, TimeSpan span)
    {
        var sum = ring[Index(tick)];

        // A sensor that gives nothing now has no value now, whatever it read a moment ago.
        if (double.IsNaN(sum))
        {
            return null;
        }

        var after = _times[Index(tick)] - (long)span.TotalMilliseconds;
        var count = 1;

        for (var offset = tick - 1; offset >= 0 && _times[Index(offset)] > after; offset--)
        {
            var value = ring[Index(offset)];

            if (!double.IsNaN(value))
            {
                sum += value;
                count++;
            }
        }

        return sum / count;
    }

    private static double? Value(double value) => double.IsNaN(value) ? null : value;

    private int Index(int offset) => (_start + offset) % _times.Length;

    private void Evict(long oldest)
    {
        while (_count > 0 && _times[_start] < oldest)
        {
            _start = (_start + 1) % _times.Length;
            _count--;
        }

        if (_count == 0)
        {
            _start = 0;
        }
    }

    /// <summary>
    /// Doubles every ring, keeping the ticks in order from index zero. Growing rather than sizing
    /// for the shortest polling interval up front: a window of ten minutes at 250 ms is 2,400 ticks,
    /// at the shortest interval it would be six times that for every sensor.
    /// </summary>
    private void Grow()
    {
        var capacity = _times.Length * 2;
        _times = Unwrap(_times, capacity, 0L);

        foreach (var id in _values.Keys.ToArray())
        {
            _values[id] = Unwrap(_values[id], capacity, double.NaN);
        }

        _start = 0;
    }

    private T[] Unwrap<T>(T[] ring, int capacity, T fill)
    {
        var grown = new T[capacity];
        Array.Fill(grown, fill);

        for (var offset = 0; offset < _count; offset++)
        {
            grown[offset] = ring[(_start + offset) % ring.Length];
        }

        return grown;
    }

    private static double[] NewRing(int capacity)
    {
        var ring = new double[capacity];
        Array.Fill(ring, double.NaN);

        return ring;
    }
}
