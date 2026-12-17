using CapFrameX.Data.Session.Classes;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Telemetry;

/// <summary>
/// Turns the reads taken during a capture into the sensor data of a run, in the record format of
/// CapFrameX 1.x (<c>SessionSensorData2</c>), so 1.9.x reads the sensors of a 2.0 capture like its own.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Time is the run's: a read counts from the run's first frame, and only the reads taken
/// between its first and its last frame are kept. 1.x counted from the start of its sensor logging
/// and kept a read from after the stop; its sensor time line ran a little ahead of its frames.</item>
/// <item><c>MeasureTime</c> is when each read was taken and <c>BetweenMeasureTime</c> the time since
/// the read before it, the first one since the first frame, as in 1.x. Chaining the runs of an
/// aggregated record adds up the latter.</item>
/// <item>A sensor is stored under its id with its name, its type as LibreHardwareMonitor spells it
/// (1.x picks a capture's GPU load by <c>Type == "Load"</c>) and the hardware-independent identifier
/// 1.x matches sensors by when it aggregates. A read at which it gave nothing holds NaN, so every
/// series stays index for index with the times; a sensor that gave nothing at all is left out.</item>
/// <item>Of several GPUs the one with the highest mean load comes first. 1.x, and the report here,
/// take a capture's GPU load, clock, temperature and power from the first sensor of that name, and a
/// notebook has "GPU Core" twice: the game's card has to be the one they find.</item>
/// </list>
/// </remarks>
public static class CaptureSensorData
{
    /// <summary>The places times and values are stored with: a tenth of a millisecond, and more than any reading resolves.</summary>
    public const int Digits = 4;

    private const string GpuLoadName = "GPU Core";

    private static readonly Dictionary<string, string> TypeNames = new[]
    {
        "Voltage", "Current", "Power", "Clock", "Temperature", "Load", "Frequency", "Fan", "Flow", "Control",
        "Level", "Factor", "Data", "SmallData", "Throughput", "TimeSpan", "Timing", "Energy", "Noise",
        "Conductivity", "Humidity", "Latency", "DataRate",
    }.ToDictionary(name => name, StringComparer.OrdinalIgnoreCase);

    /// <summary>One read of the sensors.</summary>
    /// <param name="Seconds">When it was taken, on the frames' clock.</param>
    /// <param name="Values">What each sensor gave, index for index with the sensors; NaN for nothing.</param>
    public readonly record struct Tick(double Seconds, double[] Values);

    /// <summary>Builds the sensor data of a run.</summary>
    /// <param name="sensors">The sensors that were logged, in the catalogue's order.</param>
    /// <param name="ticks">The reads, oldest first.</param>
    /// <param name="window">The run.</param>
    /// <returns>The sensor data, or <c>null</c> when no sensor was read during the run.</returns>
    public static SessionSensorData2? Build(
        IReadOnlyList<SensorDescriptor> sensors,
        IReadOnlyList<Tick> ticks,
        CaptureSensorWindow window)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(ticks);

        var kept = new List<(double Time, double[] Values)>(ticks.Count);
        var duration = Round(window.DurationSeconds);

        foreach (var tick in ticks)
        {
            // Compared as it is stored: a read at the first or the last frame belongs to the run
            // whatever the last bits of two large timestamps make of their difference.
            var time = Round(tick.Seconds - window.StartSeconds);

            if (time >= 0 && time <= duration)
            {
                kept.Add((time, tick.Values));
            }
        }

        var order = Order(sensors, kept);

        if (order.Count == 0)
        {
            return null;
        }

        var data = new SessionSensorData2();
        var previous = 0d;

        foreach (var (time, _) in kept)
        {
            data.MeasureTime.Values.AddLast(time);
            data.BetweenMeasureTime.Values.AddLast(Round(time - previous));
            previous = time;
        }

        foreach (var index in order)
        {
            var sensor = sensors[index];
            var entry = new SessionSensorEntry(sensor.Name, TypeName(sensor.Type))
            {
                StableIdentifier = StableIdentifier(sensor),
            };

            foreach (var (_, values) in kept)
            {
                entry.Values.AddLast(Value(values, index) is { } value ? Round(value) : double.NaN);
            }

            data.TryAdd(sensor.Id, entry);
        }

        return data;
    }

    /// <summary>A sensor type as LibreHardwareMonitor spells it, which is how a record stores it.</summary>
    /// <param name="type">The type in any case, as the catalogue has it in lower case.</param>
    public static string TypeName(string? type)
    {
        if (string.IsNullOrEmpty(type))
        {
            return string.Empty;
        }

        return TypeNames.TryGetValue(type, out var name) ? name : char.ToUpperInvariant(type[0]) + type[1..];
    }

    /// <summary>
    /// The identifier 1.x matches a sensor by across machines and driver versions:
    /// <c>{hardware name}/{type}/{sensor name}</c> (<c>SensorIdentifierHelper.BuildStableIdentifier</c>).
    /// </summary>
    /// <param name="sensor">The sensor.</param>
    public static string? StableIdentifier(SensorDescriptor sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);

        return string.IsNullOrEmpty(sensor.HardwareName)
            ? null
            : $"{sensor.HardwareName}/{sensor.Type.ToLowerInvariant()}/{sensor.Name}";
    }

    /// <summary>
    /// The sensors that gave at least one value, hardware by hardware in the catalogue's order, the
    /// GPUs among themselves by their load.
    /// </summary>
    private static List<int> Order(IReadOnlyList<SensorDescriptor> sensors, List<(double Time, double[] Values)> kept)
    {
        var read = new List<int>(sensors.Count);

        for (var index = 0; index < sensors.Count; index++)
        {
            if (kept.Any(tick => Value(tick.Values, index) is not null))
            {
                read.Add(index);
            }
        }

        var hardware = new List<string>();

        foreach (var index in read)
        {
            if (!hardware.Contains(sensors[index].HardwareId, StringComparer.Ordinal))
            {
                hardware.Add(sensors[index].HardwareId);
            }
        }

        bool IsGpu(string id) => read.Any(index =>
            sensors[index].HardwareId == id && sensors[index].HardwareKind == SensorHardwareKinds.Gpu);

        double MeanLoad(string id)
        {
            var load = read.FindIndex(index =>
                sensors[index].HardwareId == id &&
                string.Equals(sensors[index].Type, "load", StringComparison.OrdinalIgnoreCase) &&
                sensors[index].Name == GpuLoadName);

            return load < 0
                ? double.NegativeInfinity
                : kept.Select(tick => Value(tick.Values, read[load])).OfType<double>().Average();
        }

        var gpus = hardware.Where(IsGpu).ToList();

        if (gpus.Count > 1)
        {
            // A stable sort: cards that worked alike, or whose load was not logged, keep their order.
            var ranked = gpus.OrderByDescending(MeanLoad).ToList();
            var next = 0;

            for (var slot = 0; slot < hardware.Count; slot++)
            {
                if (gpus.Contains(hardware[slot], StringComparer.Ordinal))
                {
                    hardware[slot] = ranked[next++];
                }
            }
        }

        return [.. hardware.SelectMany(id => read.Where(index => sensors[index].HardwareId == id))];
    }

    private static double? Value(double[] values, int index) =>
        index < values.Length && double.IsFinite(values[index]) ? values[index] : null;

    /// <summary>Rounds to the stored places; a value that rounds to nothing is 0 and not -0.</summary>
    private static double Round(double value) => Math.Round(value, Digits, MidpointRounding.AwayFromZero) + 0d;
}
