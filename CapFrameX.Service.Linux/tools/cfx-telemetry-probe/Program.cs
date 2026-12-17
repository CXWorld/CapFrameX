using System.Diagnostics;
using System.Globalization;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Telemetry;

// cfx-telemetry-probe: runs the Linux telemetry source by itself, so that what it lists and reads
// on a machine can be compared with other instruments and its cost can be measured, without the
// service around it (telemetry validation plan, 3.1).
//
//   cfx-telemetry-probe list
//       the readers' statuses and every sensor: id, name, hardware, type, unit, metric key
//   cfx-telemetry-probe read [--count N] [--interval MS] [--filter TEXT]... [--logged]
//       reads the chosen sensors N times and prints first, last, lowest, highest and mean value,
//       how often the value changed, how long a read of all of them took and what the reads cost
//       in processor time
//   cfx-telemetry-probe watch [--count N] [--interval MS] [--filter TEXT]... [--logged]
//       the same reads as lines of comma-separated values: seconds, milliseconds the read took, values
//   cfx-telemetry-probe cost [--count N] [--filter TEXT]... [--logged]
//       reads every chosen sensor alone N times and prints the time one read took
//
// A filter matches a part of a sensor's id, name or hardware name, case ignored; several filters
// choose the sensors that match any of them. --logged chooses the sensors a capture logs by default.

var arguments = new Arguments(args);
await using var source = new LinuxTelemetrySource();

var discovery = Stopwatch.StartNew();
var sensors = await source.GetSensorsAsync();
discovery.Stop();

switch (arguments.Command)
{
    case "list":
        List();
        return 0;

    case "read":
        await ReadAsync(asLines: false);
        return 0;

    case "watch":
        await ReadAsync(asLines: true);
        return 0;

    case "cost":
        await CostAsync();
        return 0;

    default:
        Console.Error.WriteLine("usage: cfx-telemetry-probe list | read | watch | cost [--count N] [--interval MS] [--filter TEXT]... [--logged]");
        return 2;
}

void List()
{
    Console.WriteLine($"source       {source.Description}");
    Console.WriteLine($"discovery    {discovery.Elapsed.TotalMilliseconds:F1} ms, {sensors.Count} sensors");
    Console.WriteLine($"low level    {Describe(source.LowLevelAvailability)}");
    Console.WriteLine();

    foreach (var reader in source.Readers)
    {
        Console.WriteLine($"reader       {reader.Reader,-10} {reader.Subject} [{reader.HardwareId ?? "-"}]: {Describe(reader.Availability)}");
    }

    foreach (var hardware in sensors.GroupBy(sensor => sensor.HardwareId))
    {
        Console.WriteLine();
        Console.WriteLine($"{hardware.Key}  {hardware.First().HardwareName}  ({hardware.First().HardwareKind})");

        foreach (var sensor in hardware)
        {
            Console.WriteLine(
                $"  {sensor.Id,-58} {sensor.Name,-28} {sensor.Unit,-4} {sensor.MetricKey ?? "-",-22}"
                + $"{(sensor.LoggedByDefault ? " logged" : string.Empty)}"
                + $"{(sensor.MinInterval is { } interval ? $" every {interval.TotalMilliseconds:F0} ms" : string.Empty)}");
        }
    }
}

async Task ReadAsync(bool asLines)
{
    var chosen = Choose();
    var ids = chosen.Select(sensor => sensor.Id).ToArray();
    var statistics = chosen.Select(_ => new Statistics()).ToArray();
    var durations = new List<double>(arguments.Count);
    var clock = Stopwatch.StartNew();

    // The first reads compile the code they run; the processor time is taken after them.
    var warmUp = Math.Min(40, arguments.Count / 2);
    var processor = TimeSpan.Zero;
    var processorFrom = TimeSpan.Zero;

    if (asLines)
    {
        Console.WriteLine("seconds,read ms," + string.Join(',', chosen.Select(sensor => $"{sensor.HardwareName} {sensor.Name} [{sensor.Unit}]".Replace(',', ' '))));
    }

    for (var pass = 0; pass < arguments.Count; pass++)
    {
        var due = TimeSpan.FromMilliseconds(arguments.IntervalMs * (double)pass);

        if (due > clock.Elapsed)
        {
            await Task.Delay(due - clock.Elapsed);
        }

        if (pass == warmUp)
        {
            processor = Process.GetCurrentProcess().TotalProcessorTime;
            processorFrom = clock.Elapsed;
        }

        var at = clock.Elapsed;
        var started = Stopwatch.GetTimestamp();
        var samples = await source.ReadAsync(ids);
        var took = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        durations.Add(took);

        for (var index = 0; index < samples.Count; index++)
        {
            statistics[index].Add(samples[index].Value);
        }

        if (asLines)
        {
            Console.WriteLine(
                $"{at.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture)},{took.ToString("F3", CultureInfo.InvariantCulture)},"
                + string.Join(',', samples.Select(sample => sample.Value?.ToString("0.###", CultureInfo.InvariantCulture) ?? string.Empty)));
        }
    }

    if (asLines)
    {
        return;
    }

    // What the reads cost is the processor time of the whole process over the run: the time a
    // read takes on the clock also holds the waking of a thread and of an idle processor.
    var spent = Process.GetCurrentProcess().TotalProcessorTime - processor;
    var measured = arguments.Count - warmUp;

    Console.WriteLine($"{chosen.Count} sensors, {arguments.Count} reads every {arguments.IntervalMs} ms");
    Console.WriteLine($"a read of all took {Percentile(durations, 0.5):F3} ms (median), {Percentile(durations, 0.99):F3} ms (99 %), {durations.Max():F3} ms (longest), first {durations[0]:F3} ms");
    Console.WriteLine($"processor time {spent.TotalMilliseconds / measured:F3} ms per read, {spent.TotalMilliseconds / (clock.Elapsed - processorFrom).TotalMilliseconds * 100:F2} % of one processor (after {warmUp} reads to warm up)");
    Console.WriteLine();
    Console.WriteLine($"{"sensor",-58} {"name",-26} {"first",9} {"last",9} {"low",9} {"high",9} {"mean",9} {"changes",7} {"empty",5}");

    for (var index = 0; index < chosen.Count; index++)
    {
        var sensor = chosen[index];
        var values = statistics[index];

        Console.WriteLine(
            $"{sensor.Id,-58} {Shorten(sensor.Name, 26),-26} {Number(values.First),9} {Number(values.Last),9} {Number(values.Low),9} "
            + $"{Number(values.High),9} {Number(values.Mean),9} {values.Changes,7} {values.Empty,5}  {sensor.Unit}");
    }
}

async Task CostAsync()
{
    var chosen = Choose();

    Console.WriteLine($"{chosen.Count} sensors, each read alone {arguments.Count} times; microseconds per read");
    Console.WriteLine($"{"sensor",-58} {"name",-26} {"median",9} {"99 %",9} {"longest",9}");

    foreach (var sensor in chosen)
    {
        string[] id = [sensor.Id];
        var durations = new List<double>(arguments.Count);

        for (var pass = 0; pass < arguments.Count; pass++)
        {
            var started = Stopwatch.GetTimestamp();
            await source.ReadAsync(id);
            durations.Add(Stopwatch.GetElapsedTime(started).TotalMicroseconds);
        }

        Console.WriteLine($"{sensor.Id,-58} {Shorten(sensor.Name, 26),-26} {Percentile(durations, 0.5),9:F1} {Percentile(durations, 0.99),9:F1} {durations.Max(),9:F1}");
    }
}

IReadOnlyList<SensorDescriptor> Choose()
{
    var chosen = sensors
        .Where(sensor => !arguments.LoggedOnly || sensor.LoggedByDefault)
        .Where(sensor => arguments.Filters.Count == 0 || arguments.Filters.Any(filter =>
            sensor.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || sensor.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || sensor.HardwareName.Contains(filter, StringComparison.OrdinalIgnoreCase)))
        .ToArray();

    if (chosen.Length == 0)
    {
        Console.Error.WriteLine("No sensor matches.");
        Environment.Exit(1);
    }

    return chosen;
}

static string Describe(PlatformAvailability availability) =>
    availability.IsAvailable ? "available" : $"unavailable - {availability.Reason}";

static string Number(double? value) => value?.ToString("0.###", CultureInfo.InvariantCulture) ?? "-";

static string Shorten(string text, int length) => text.Length <= length ? text : text[..(length - 1)] + "…";

static double Percentile(List<double> values, double share)
{
    var sorted = values.Order().ToArray();

    return sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(share * sorted.Length) - 1 < 0 ? 0 : (int)Math.Ceiling(share * sorted.Length) - 1)];
}

internal sealed class Statistics
{
    private double _sum;
    private int _count;

    public double? First { get; private set; }

    public double? Last { get; private set; }

    public double? Low { get; private set; }

    public double? High { get; private set; }

    public double? Mean => _count == 0 ? null : _sum / _count;

    public int Changes { get; private set; }

    public int Empty { get; private set; }

    public void Add(double? value)
    {
        if (value is not { } number)
        {
            Empty++;
            return;
        }

        if (_count > 0 && Last != number)
        {
            Changes++;
        }

        First ??= number;
        Last = number;
        Low = Low is { } low ? Math.Min(low, number) : number;
        High = High is { } high ? Math.Max(high, number) : number;
        _sum += number;
        _count++;
    }
}

internal sealed class Arguments
{
    public Arguments(string[] args)
    {
        Command = args.Length > 0 ? args[0] : string.Empty;

        for (var index = 1; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--count" when index + 1 < args.Length:
                    Count = Math.Max(1, int.Parse(args[++index], CultureInfo.InvariantCulture));
                    break;
                case "--interval" when index + 1 < args.Length:
                    IntervalMs = Math.Max(0, int.Parse(args[++index], CultureInfo.InvariantCulture));
                    break;
                case "--filter" when index + 1 < args.Length:
                    Filters.Add(args[++index]);
                    break;
                case "--logged":
                    LoggedOnly = true;
                    break;
                default:
                    Command = string.Empty;
                    break;
            }
        }
    }

    public string Command { get; }

    public int Count { get; } = 20;

    public int IntervalMs { get; } = 250;

    public List<string> Filters { get; } = [];

    public bool LoggedOnly { get; }
}
