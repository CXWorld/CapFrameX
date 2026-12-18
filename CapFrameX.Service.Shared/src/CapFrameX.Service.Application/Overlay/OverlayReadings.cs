using System.Text;
using System.Text.Json;
using CapFrameX.Service.Application.Telemetry;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>
/// The sensor readings a binding needs - the latest of each, and the means its averaged keys show -
/// and the values of a refresh made from everything a binding reads. Thread-safe.
/// </summary>
/// <param name="binding">What the keys read.</param>
/// <param name="frequency">Ticks per second of the timestamps the readings come with.</param>
public sealed class OverlayReadings(OverlayBinding binding, long frequency)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, double?> _latest = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Queue<(long At, double Value)>> _history = binding.Sources.Values
        .Where(source => source.Kind == OverlaySourceKind.SensorAverage)
        .Select(source => source.Value)
        .Distinct(StringComparer.Ordinal)
        .ToDictionary(id => id, _ => new Queue<(long, double)>(), StringComparer.Ordinal);

    private readonly int _longestAverage = binding.Sources.Values.Select(source => source.Seconds).DefaultIfEmpty().Max();

    /// <summary>The binding the readings are for.</summary>
    public OverlayBinding Binding { get; } = binding;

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

                    while (history.Count > 0 && readings.Timestamp - history.Peek().At > _longestAverage * frequency)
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

        lock (_gate)
        {
            foreach (var (key, source) in Binding.Sources)
            {
                switch (source.Kind)
                {
                    case OverlaySourceKind.Frames when frames.TryGetValue(source.Value, out var number):
                        Write(key, number);
                        break;

                    case OverlaySourceKind.Session:
                        if (session(source.Value) is { } value)
                        {
                            Write(key, value);
                        }

                        break;

                    case OverlaySourceKind.Text:
                        writer.WriteString(key, source.Value);
                        break;

                    case OverlaySourceKind.Sensor when _latest.GetValueOrDefault(source.Value) is { } reading:
                        Write(key, reading);
                        break;

                    case OverlaySourceKind.SensorAverage when Average(source, now) is { } mean:
                        Write(key, mean);
                        break;
                }
            }
        }

        writer.WriteEndObject();
        writer.Flush();

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);

        void Write(string key, object value)
        {
            if (value is string text)
            {
                writer.WriteString(key, text);
            }
            else if (value is double number && double.IsFinite(number))
            {
                // More digits than a design shows would make every refresh look like news.
                writer.WriteNumber(key, Math.Round(number, 3));
            }
        }
    }

    private double? Average(OverlaySource source, long now)
    {
        var from = now - (source.Seconds * frequency);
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
