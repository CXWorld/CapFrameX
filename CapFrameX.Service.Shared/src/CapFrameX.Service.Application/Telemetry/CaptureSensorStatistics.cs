using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Telemetry;

/// <summary>
/// The minimum, average and maximum of every sensor a capture logged, as CapFrameX 1.x reports
/// them (<c>SensorReport.GetFullReportFromSessionSensorData</c>).
/// </summary>
/// <remarks>
/// <para>
/// Over all runs, as one sequence; a sensor only some runs logged is left out, because its
/// statistics would describe part of the capture under the name of the whole. Readings that are
/// not numbers - a slot a sensor had no value for - count for nothing. The values are rounded to
/// the places 1.x rounds each kind of reading to.
/// </para>
/// <para>
/// A capture stores sensors by id and name, not by hardware. The hardware is the id without its
/// last two parts (<c>/gpu-nvidia/0/temperature/0</c> belongs to <c>/gpu-nvidia/0</c>), its kind
/// comes from the first part, and its name from the capture's system information where that
/// names it. Where it does not - a second GPU, a drive, a capture of 2.0, which has no system
/// information yet - the name is the one the sensors carry in their hardware-independent
/// identifier (<c>{hardware name}/{type}/{sensor name}</c>), and only without that the id.
/// </para>
/// </remarks>
public static class CaptureSensorStatistics
{
    private static readonly IReadOnlyDictionary<string, string> Units = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Voltage"] = "V",
        ["Current"] = "A",
        ["Power"] = "W",
        ["Clock"] = "MHz",
        ["Temperature"] = "°C",
        ["Load"] = "%",
        ["Frequency"] = "Hz",
        ["Fan"] = "RPM",
        ["Flow"] = "L/h",
        ["Control"] = "%",
        ["Level"] = "%",
        ["Factor"] = string.Empty,
        ["Data"] = "GB",
        ["SmallData"] = "MB",
        ["Throughput"] = "B/s",
        ["TimeSpan"] = "s",
        ["Timing"] = "ns",
        ["Energy"] = "mWh",
        ["Noise"] = "dBA",
        ["Conductivity"] = "µS/cm",
        ["Humidity"] = "%",
        ["Latency"] = "ms",
        ["DataRate"] = "MT/s",
    };

    // CapFrameX 1.x's SensorReport.roundingDictionary; a type it does not name rounds to whole numbers.
    private static readonly IReadOnlyDictionary<string, int> Digits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["Voltage"] = 3,
        ["Current"] = 1,
        ["Clock"] = 0,
        ["Temperature"] = 0,
        ["Load"] = 0,
        ["Frequency"] = 0,
        ["Fan"] = 0,
        ["Flow"] = 1,
        ["Control"] = 0,
        ["Level"] = 0,
        ["Power"] = 1,
        ["Data"] = 2,
        ["SmallData"] = 0,
        ["Throughput"] = 1,
        ["TimeSpan"] = 3,
        ["Timing"] = 1,
        ["Factor"] = 2,
        ["Energy"] = 1,
        ["Noise"] = 1,
        ["Conductivity"] = 1,
        ["Humidity"] = 0,
        ["Latency"] = 1,
        ["LoadLimit"] = 0,
        ["DataRate"] = 0,
    };

    /// <summary>The statistics of a capture's sensors.</summary>
    /// <param name="recordId">The record the capture belongs to.</param>
    /// <param name="session">The capture.</param>
    public static RecordSensorsResponse Describe(Guid recordId, ISession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var runs = session.Runs ?? [];
        var logged = runs.Select(run => run.SensorData2).ToArray();
        IReadOnlyList<RecordSensorDeviceDto> measured = Measured(runs) is { } meter ? [meter] : [];

        if (logged.Length == 0 || logged.Any(data => data is null))
        {
            return new RecordSensorsResponse(recordId, runs.Count, measured);
        }

        // Ids in the order the first run stores them, kept where every run has them.
        var ids = logged[0]!.Keys
            .Where(id => logged.All(data => data!.ContainsKey(id)))
            .Where(id => !string.Equals(logged[0]![id].Type, "Time", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var devices = new List<(string Id, string Kind, string? Named, List<RecordSensorStatisticsDto> Sensors)>();
        var gpuCount = 0;

        foreach (var id in ids)
        {
            var entry = logged[0]![id];
            var values = logged.SelectMany(data => data![id].Values).Where(double.IsFinite).ToArray();
            var hardware = HardwareOf(id);
            var device = devices.FindIndex(item => item.Id == hardware);

            if (device < 0)
            {
                devices.Add((hardware, KindOf(hardware), null, []));
                device = devices.Count - 1;
            }

            if (devices[device].Named is null && HardwareNameOf(entry) is { } named)
            {
                devices[device] = devices[device] with { Named = named };
            }

            Digits.TryGetValue(entry.Type ?? string.Empty, out var digits);

            devices[device].Sensors.Add(new RecordSensorStatisticsDto(
                id,
                entry.Name,
                (entry.Type ?? string.Empty).ToLowerInvariant(),
                Units.GetValueOrDefault(entry.Type ?? string.Empty, string.Empty),
                values.Length == 0 ? null : Round(values.Min(), digits),
                values.Length == 0 ? null : Round(values.Average(), digits),
                values.Length == 0 ? null : Round(values.Max(), digits),
                values.Length));
        }

        return new RecordSensorsResponse(
            recordId,
            runs.Count,
            [.. measured, .. devices
                .Select((device, seen) => (device, seen))
                .OrderBy(item => Rank(item.device.Kind))
                .ThenBy(item => item.seen)
                .Select(item => new RecordSensorDeviceDto(
                    item.device.Id,
                    NameOf(item.device.Id, item.device.Kind, item.device.Named, session.Info, ref gpuCount),
                    item.device.Kind,
                    item.device.Sensors))]);
    }

    /// <summary>What a power measurement device measured, where every run has it: as a device of its own, before all others.</summary>
    private static RecordSensorDeviceDto? Measured(IList<ISessionRun> runs)
    {
        (string Id, string Name, Func<ISessionRun, float[]?> Values)[] powers =
        [
            ("/pmd/gpu", "GPU power, measured", run => run.PmdGpuPower),
            ("/pmd/cpu", "CPU power, measured", run => run.PmdCpuPower),
            ("/pmd/system", "System power, measured", run => run.PmdSystemPower),
        ];

        var sensors = powers
            .Where(power => runs.Count > 0 && runs.All(run => power.Values(run) is { Length: > 0 }))
            .Select(power =>
            {
                var values = runs.SelectMany(run => power.Values(run)!).Where(float.IsFinite).Select(value => (double)value).ToArray();

                return new RecordSensorStatisticsDto(
                    power.Id, power.Name, "power", "W",
                    values.Length == 0 ? null : Round(values.Min(), 1), values.Length == 0 ? null : Round(values.Average(), 1), values.Length == 0 ? null : Round(values.Max(), 1),
                    values.Length);
            })
            .ToArray();

        return sensors.Length == 0 ? null : new RecordSensorDeviceDto("/pmd", "Power measurement device", SensorHardwareKinds.Psu, sensors);
    }

    /// <summary>The hardware a sensor id belongs to: the id without its last two parts.</summary>
    /// <param name="sensorId">The sensor's id, for example <c>/gpu-nvidia/0/temperature/0</c>.</param>
    public static string HardwareOf(string sensorId)
    {
        var parts = sensorId.Split('/', StringSplitOptions.RemoveEmptyEntries);

        return parts.Length < 3 ? sensorId : "/" + string.Join('/', parts[..^2]);
    }

    /// <summary>The kind of hardware, from the first part of its id.</summary>
    /// <param name="hardwareId">The hardware's id, for example <c>/intelcpu/0</c>.</param>
    public static string KindOf(string hardwareId)
    {
        var first = hardwareId.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant() ?? string.Empty;

        return first switch
        {
            _ when first.StartsWith("gpu", StringComparison.Ordinal) => SensorHardwareKinds.Gpu,
            _ when first.Contains("cpu", StringComparison.Ordinal) => SensorHardwareKinds.Cpu,
            "ram" or "memory" => SensorHardwareKinds.Memory,
            "nvme" or "hdd" or "ssd" or "storage" => SensorHardwareKinds.Storage,
            "lpc" or "motherboard" or "mainboard" or "ec" => SensorHardwareKinds.Motherboard,
            "nic" or "network" => SensorHardwareKinds.Network,
            "battery" => SensorHardwareKinds.Battery,
            "psu" => SensorHardwareKinds.Psu,
            _ => SensorHardwareKinds.Other,
        };
    }

    /// <summary>
    /// The hardware a sensor names in its hardware-independent identifier, which ends in the
    /// sensor's type and name; <c>null</c> for a sensor that carries none.
    /// </summary>
    /// <param name="entry">The sensor as the capture stores it.</param>
    public static string? HardwareNameOf(ISessionSensorEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var identifier = entry.StableIdentifier;
        // The identifier leaves out the note of an estimated name, the entry's own name has it.
        var suffix = SensorIdentity.Names(string.Empty, entry.Type ?? string.Empty, entry.Name ?? string.Empty);

        return !string.IsNullOrEmpty(identifier)
            && identifier.Length > suffix.Length
            && identifier.EndsWith(suffix, StringComparison.Ordinal)
            ? identifier[..^suffix.Length]
            : null;
    }

    private static string NameOf(string hardwareId, string kind, string? fromSensors, ISessionInfo? info, ref int gpuCount)
    {
        string? named = kind switch
        {
            SensorHardwareKinds.Cpu => info?.Processor,
            // The capture names the GPU it measured; that is the first one it logged.
            SensorHardwareKinds.Gpu when gpuCount++ == 0 => info?.GPU,
            SensorHardwareKinds.Memory => info?.SystemRam,
            SensorHardwareKinds.Motherboard => info?.Motherboard,
            _ => null,
        };

        if (string.IsNullOrWhiteSpace(named))
        {
            named = fromSensors;
        }

        return string.IsNullOrWhiteSpace(named) ? hardwareId.TrimStart('/') : named.Trim();
    }

    private static int Rank(string kind)
    {
        for (var rank = 0; rank < SensorHardwareKinds.Order.Count; rank++)
        {
            if (SensorHardwareKinds.Order[rank] == kind)
            {
                return rank;
            }
        }

        return int.MaxValue;
    }

    private static double Round(double value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero);
}
