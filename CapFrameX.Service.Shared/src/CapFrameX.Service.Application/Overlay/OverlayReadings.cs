using System.Text;
using System.Text.Json;
using CapFrameX.Service.Application.Telemetry;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>
/// The sensor readings a binding needs - the latest of each, and the means its averaged keys show -
/// and the values of a refresh made from everything a binding reads. Thread-safe.
/// </summary>
public sealed class OverlayReadings
{
    private readonly long _frequency;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, double?> _latest = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Queue<(long At, double Value)>> _history;

    private readonly int _longestAverage;

    /// <summary>Begins without a reading, or with those of a binding before this one that read the same sensors.</summary>
    /// <param name="binding">What the keys read.</param>
    /// <param name="frequency">Ticks per second of the timestamps the readings come with.</param>
    /// <param name="before">The readings this one takes the place of: what they know stays, so nothing goes out until the next read.</param>
    public OverlayReadings(OverlayBinding binding, long frequency, OverlayReadings? before = null)
    {
        Binding = binding;
        _frequency = frequency;
        _history = binding.Sources.Values
            .Where(source => source.Kind == OverlaySourceKind.SensorAverage)
            .Select(source => source.Value)
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(id => id, _ => new Queue<(long, double)>(), StringComparer.Ordinal);
        _longestAverage = binding.Sources.Values.Select(source => source.Seconds).DefaultIfEmpty().Max();

        if (before is null)
        {
            return;
        }

        lock (before._gate)
        {
            foreach (var id in binding.SensorIds)
            {
                if (before._latest.TryGetValue(id, out var latest))
                {
                    _latest[id] = latest;
                }

                if (_history.ContainsKey(id) && before._history.TryGetValue(id, out var history))
                {
                    _history[id] = new Queue<(long, double)>(history);
                }
            }
        }
    }

    /// <summary>The binding the readings are for.</summary>
    public OverlayBinding Binding { get; }

    /// <summary>Takes a read of the hub; readings of other sensors are passed over.</summary>
    /// <param name="readings">The read.</param>
    public void Take(SensorReadings readings)
    {
        lock (_gate)
        {
            foreach (var sample in readings.Samples)
            {
                // A sensor that fails once has no reading now; the last one would be a lie.
                _latest[sample.SensorId] = sample.Value is { } value && double.IsFinite(value) ? value : null;

                if (_history.TryGetValue(sample.SensorId, out var history))
                {
                    if (sample.Value is { } reading && double.IsFinite(reading))
                    {
                        history.Enqueue((readings.Timestamp, reading));
                    }

                    while (history.Count > 0 && readings.Timestamp - history.Peek().At > _longestAverage * _frequency)
                    {
                        history.Dequeue();
                    }
                }
            }
        }
    }

    /// <summary>The values of every key that has one now, as the renderer takes them.</summary>
    /// <param name="frames">The numbers about the target's frames.</param>
    /// <param name="session">What the session keys say; a text, a number or nothing.</param>
    /// <param name="now">The moment, on the clock of the readings.</param>
    public string Compose(IReadOnlyDictionary<string, double> frames, Func<string, object?> session, long now)
    {
        using var buffer = new MemoryStream();
        using var writer = new Utf8JsonWriter(buffer);

        writer.WriteStartObject();

        foreach (var (key, value) in Values(frames, session, now))
        {
            if (value is string text)
            {
                writer.WriteString(key, text);
            }
            else
            {
                writer.WriteNumber(key, (double)value);
            }
        }

        writer.WriteEndObject();
        writer.Flush();

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>The same values by key: a text or a number each.</summary>
    /// <param name="frames">The numbers about the target's frames.</param>
    /// <param name="session">What the session keys say; a text, a number or nothing.</param>
    /// <param name="now">The moment, on the clock of the readings.</param>
    public Dictionary<string, object> Values(IReadOnlyDictionary<string, double> frames, Func<string, object?> session, long now)
    {
        var values = new Dictionary<string, object>(StringComparer.Ordinal);

        lock (_gate)
        {
            foreach (var (key, source) in Binding.Sources)
            {
                object? found = source.Kind switch
                {
                    OverlaySourceKind.Frames => frames.TryGetValue(source.Value, out var number) ? OverlayFrameMetrics.Reading(source.Value, number) : null,
                    OverlaySourceKind.Session => session(source.Value),
                    OverlaySourceKind.Text => source.Value,
                    OverlaySourceKind.Sensor => _latest.GetValueOrDefault(source.Value),
                    OverlaySourceKind.SensorAverage => Average(source, now),
                    _ => null,
                };

                if (found is string)
                {
                    values[key] = found;
                }
                else if (found is double value && double.IsFinite(value))
                {
                    // More digits than a design shows would make every refresh look like news.
                    values[key] = Math.Round(value, 3);
                }
            }
        }

        return values;
    }

    private double? Average(OverlaySource source, long now)
    {
        var from = now - (source.Seconds * _frequency);
        var sum = 0.0;
        var count = 0;

        foreach (var (at, value) in _history[source.Value])
        {
            if (at >= from)
            {
                sum += value;
                count++;
            }
        }

        return count > 0 ? sum / count : null;
    }
}
