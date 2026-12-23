using System.Globalization;
using System.Text.RegularExpressions;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>What a key of a design reads.</summary>
public enum OverlaySourceKind
{
    /// <summary>A number about the target's frames (<see cref="OverlayFrameMetrics"/>).</summary>
    Frames,

    /// <summary>Something about the target, the capture or the system, asked at every refresh.</summary>
    Session,

    /// <summary>A text that does not change while the binding lasts.</summary>
    Text,

    /// <summary>The latest reading of a sensor.</summary>
    Sensor,

    /// <summary>The mean of a sensor over the last seconds.</summary>
    SensorAverage,
}

/// <summary>What one key reads.</summary>
/// <param name="Kind">What kind of source it is.</param>
/// <param name="Value">The key, the text, or the sensor's id.</param>
/// <param name="Seconds">How far an average reaches back.</param>
public readonly record struct OverlaySource(OverlaySourceKind Kind, string Value, int Seconds = 0);

/// <summary>
/// The keys of a design, each with what it reads on this machine: a design names its readings by
/// meaning ("gpuLoad"), so it fits any PC.
/// </summary>
/// <remarks>
/// <para>
/// The names are those of CapFrameX 1.x's designs (<c>OverlaySemanticKeys</c>). A hardware reading is
/// the sensor with the well-known metric the key stands for, else the first sensor of the names 1.x
/// looks for; both platforms' sources use those names. That vocabulary is 2.0's as well: a design of 1.x
/// works unchanged, also one its editor saved, whose keys name a source (<see cref="SavedOverlayKeys"/>).
/// </para>
/// <para>
/// With two GPUs the design shows the one the target presents on. 1.x leaves such a reading empty;
/// here the frame source names the GPU, and where it does not, the first one of the catalogue is
/// taken. Every reading is of that one GPU: what it does not report stays empty rather than being
/// another card's under its name.
/// </para>
/// <para>
/// A group of CPU cores (<c>role:cpu-loads|P/3</c>: the third P-core thread) is bound member by
/// member. How many members it has is settled before (<see cref="OverlayShownDesigns"/>).
/// </para>
/// </remarks>
public sealed partial class OverlayBinding
{
    private sealed record SensorRule(string Key, string? Metric, string Kind, string Type, params string[] Names);

    private static readonly SensorRule[] Rules =
    [
        new("gpuLoad", WellKnownMetrics.GpuLoad, SensorHardwareKinds.Gpu, "load", "GPU Core"),
        new("gpuTemp", WellKnownMetrics.GpuTemperature, SensorHardwareKinds.Gpu, "temperature", "GPU Core"),
        new("gpuPower", WellKnownMetrics.GpuPower, SensorHardwareKinds.Gpu, "power", "GPU TBP", "GPU Power", "GPU Total", "GPU TDP"),
        new("gpuClock", WellKnownMetrics.GpuClock, SensorHardwareKinds.Gpu, "clock", "GPU Core"),
        new("gpuHotSpot", WellKnownMetrics.GpuHotSpot, SensorHardwareKinds.Gpu, "temperature", "GPU Hot Spot"),
        new("gpuMemoryClock", null, SensorHardwareKinds.Gpu, "clock", "GPU Memory"),
        new("gpuFan", null, SensorHardwareKinds.Gpu, "fan", "GPU Fan", "GPU Fan 1", "GPU"),
        new("gpuFanPercent", null, SensorHardwareKinds.Gpu, "control", "GPU Fan", "GPU Fan 1", "GPU"),
        new("vramUsed", WellKnownMetrics.GpuVramUsed, SensorHardwareKinds.Gpu, "data", "GPU Memory Dedicated", "GPU Memory Used", "GPU Memory Allocated"),
        new("vramTotal", WellKnownMetrics.GpuVramTotal, SensorHardwareKinds.Gpu, "data", "GPU Memory Total"),
        new("vramLoad", null, SensorHardwareKinds.Gpu, "load", "GPU Memory"),
        new("vramTemp", null, SensorHardwareKinds.Gpu, "temperature", "GPU Memory Junction", "GPU Memory"),
        new("vramTempSpread", null, SensorHardwareKinds.Gpu, "temperature", "GPU Memory Temperature Spread"),
        new("cpuLoad", WellKnownMetrics.CpuLoad, SensorHardwareKinds.Cpu, "load", "CPU Total"),
        new("cpuTemp", WellKnownMetrics.CpuTemperature, SensorHardwareKinds.Cpu, "temperature", "CPU Package (Tctl/Tdie)", "CPU Package", "CPU Max Core Temp"),
        new("cpuPower", WellKnownMetrics.CpuPower, SensorHardwareKinds.Cpu, "power", "CPU Package"),
        new("cpuClock", WellKnownMetrics.CpuClock, SensorHardwareKinds.Cpu, "clock", "CPU Clock", "CPU Max", "CPU Max Clock"),
        new("cpuPCoreClock", null, SensorHardwareKinds.Cpu, "clock", "CPU P Max"),
        new("cpuECoreClock", null, SensorHardwareKinds.Cpu, "clock", "CPU E Max"),
        new("ramUsed", WellKnownMetrics.RamUsed, SensorHardwareKinds.Memory, "data", "RAM Used", "Memory Used"),
        new("ramTotal", WellKnownMetrics.RamTotal, SensorHardwareKinds.Memory, "data", "RAM Total", "Memory Total"),
        new("ramLoad", null, SensorHardwareKinds.Memory, "load", "RAM Usage", "RAM", "Memory"),
        new("batteryLevel", null, SensorHardwareKinds.Battery, "level", "Charge Level"),
    ];

    internal static readonly string[] CoreTypes = ["P", "E", "LPE", "D", "LP"];

    // The groups of CPU cores 1.x's editor offers, each with the type of its sensors and what follows
    // the core in their names.
    private static readonly Dictionary<string, (string Type, string Suffix)> CoreFamilies = new(StringComparer.Ordinal)
    {
        ["cpu-loads"] = ("load", ""),
        ["cpu-clocks"] = ("clock", ""),
        ["cpu-effective-clocks"] = ("clock", "(Effective)"),
        ["cpu-temperatures"] = ("temperature", ""),
        ["cpu-thermal-headroom"] = ("temperature", "Distance to TjMax"),
        ["cpu-core-power"] = ("power", "(SMU)"),
        ["cpu-core-vid"] = ("voltage", "VID"),
    };

    /// <summary>Keys asked of the target, the capture and the system at every refresh.</summary>
    internal static readonly string[] SessionKeys =
    [
        "processName", "graphicsApi", "presentMode", "gpuDriver", "resolution", "hookStatus",
        "captureStatus", "captureTimer",
        "runHistory", "runCount", "runAggregation", "runOutlierCount", "runHistoryTable",
        "systemTime", "osVersion", "mainboardName", "ramDescription",
    ];

    private OverlayBinding(IReadOnlyDictionary<string, OverlaySource> sources, IReadOnlyList<string> unbound, string? gpuId)
    {
        Sources = sources;
        UnboundKeys = unbound;
        GpuId = gpuId;
        SensorIds = [.. sources.Values
            .Where(source => source.Kind is OverlaySourceKind.Sensor or OverlaySourceKind.SensorAverage)
            .Select(source => source.Value)
            .Distinct(StringComparer.Ordinal)];
    }

    /// <summary>What each bound key reads.</summary>
    public IReadOnlyDictionary<string, OverlaySource> Sources { get; }

    /// <summary>The sensors the design needs, each once.</summary>
    public IReadOnlyList<string> SensorIds { get; }

    /// <summary>Keys nothing on this machine reads; the design shows them as not available.</summary>
    public IReadOnlyList<string> UnboundKeys { get; }

    /// <summary>The GPU the design's readings are of; <c>null</c> without one.</summary>
    public string? GpuId { get; }

    /// <summary>Binds the keys of a design.</summary>
    /// <param name="keys">The keys.</param>
    /// <param name="sensors">The sensors of this machine.</param>
    /// <param name="frames">What the frame source delivers.</param>
    /// <param name="targetGpu">The GPU the target presents on, as its driver names it; <c>null</c> while unknown.</param>
    /// <param name="game">The keys the overlay's backend reads in the game (<see cref="IOverlayBackend.GameReadings"/>).</param>
    public static OverlayBinding Create(
        IEnumerable<string> keys,
        IReadOnlyList<SensorDescriptor> sensors,
        FrameMetrics frames,
        string? targetGpu,
        IReadOnlyCollection<string>? game = null)
    {
        var gpu = SelectGpu(sensors, targetGpu);
        var sources = new Dictionary<string, OverlaySource>(StringComparer.Ordinal);
        var unbound = new List<string>();

        foreach (var key in keys)
        {
            if (Bind(key, sensors, gpu, frames, game ?? []) is { } source)
            {
                sources[key] = source;
            }
            else
            {
                unbound.Add(key);
            }
        }

        return new OverlayBinding(sources, unbound, gpu?.Id);
    }

    private static OverlaySource? Bind(
        string key, IReadOnlyList<SensorDescriptor> sensors, Device? gpu, FrameMetrics frames, IReadOnlyCollection<string> game)
    {
        if (SavedOverlayKeys.Meaning(key) is { } meaning)
        {
            return Bind(meaning, sensors, gpu, frames, game);
        }

        if (OverlayFrameMetrics.Serves(key, frames))
        {
            return new OverlaySource(OverlaySourceKind.Frames, key);
        }

        if (SessionKeys.Contains(key, StringComparer.Ordinal) || game.Contains(key))
        {
            return new OverlaySource(OverlaySourceKind.Session, key);
        }

        switch (key)
        {
            case "gpuName":
                return Named(gpu?.Name, name => name);
            case "gpuNameShort":
                return Named(gpu?.Name, HardwareShortNames.Gpu);
            case "cpuName":
                return Named(CpuName(sensors), name => name);
            case "cpuNameShort":
                return Named(CpuName(sensors), HardwareShortNames.Cpu);
        }

        // avg:{seconds}:{key}: the mean of a reading, what the heatmaps show.
        if (AverageKey().Match(key) is { Success: true } average
            && int.TryParse(average.Groups["seconds"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && seconds is >= 1 and <= 600)
        {
            return Bind(average.Groups["key"].Value, sensors, gpu, frames, game) is { Kind: OverlaySourceKind.Sensor } averaged
                ? averaged with { Kind = OverlaySourceKind.SensorAverage, Seconds = seconds }
                : null;
        }

        if (RoleKey().Match(key) is { Success: true } role)
        {
            return BindCore(role, sensors);
        }

        if (Rules.FirstOrDefault(rule => rule.Key == key) is { } found)
        {
            return Find(found, found.Kind == SensorHardwareKinds.Gpu
                ? gpu?.Sensors ?? []
                : [.. sensors.Where(sensor => sensor.HardwareKind == found.Kind)]);
        }

        // NVIDIA's memory modules one by one.
        if (MemoryModuleKey().Match(key) is { Success: true } module)
        {
            return Find(ModuleRule(module), gpu?.Sensors ?? []);
        }

        // One sensor of one model by its names, which is how 1.x's designer saves a reading, or by
        // the id it has here.
        var sensor = SavedOverlayKeys.TryReadSensor(key, out var names, out var id)
            ? FindSaved(names, id, sensors, gpu?.Id)
            : sensors.FirstOrDefault(sensor => sensor.Id == key);

        return sensor is null ? null : new OverlaySource(OverlaySourceKind.Sensor, sensor.Id);
    }

    /// <summary>
    /// The sensor a saved design names. Of two cards of one model it is the one with the saved id,
    /// else the one the target presents on.
    /// </summary>
    internal static SensorDescriptor? FindSaved(string? names, string? id, IReadOnlyList<SensorDescriptor> sensors, string? gpuId)
    {
        if (names is null)
        {
            return sensors.FirstOrDefault(sensor => sensor.Id == id);
        }

        var named = sensors
            .Where(sensor => $"{sensor.HardwareName}/{sensor.Type.ToLowerInvariant()}/{sensor.Name}" == names)
            .ToArray();

        return named.FirstOrDefault(sensor => sensor.Id == id)
            ?? named.FirstOrDefault(sensor => sensor.HardwareId == gpuId)
            ?? named.FirstOrDefault();
    }

    /// <summary>The meaning of a sensor that another PC reports, by the names it has there; <c>null</c> where it has none.</summary>
    /// <param name="kind">What kind of hardware it is of.</param>
    /// <param name="type">What it measures, in lower case.</param>
    /// <param name="sensor">Its name.</param>
    internal static string? MeaningOf(string kind, string type, string sensor) =>
        Rules.FirstOrDefault(rule => rule.Kind == kind && rule.Type == type && rule.Names.Contains(sensor, StringComparer.Ordinal)) is { } found ? found.Key
        : kind == SensorHardwareKinds.Gpu && type == "temperature" && ModuleName().Match(sensor) is { Success: true } module ? $"vramChipTemp{module.Groups["module"].Value}"
        : null;

    /// <summary>The sensor of one device that a meaning reads.</summary>
    /// <param name="meaning">The meaning.</param>
    /// <param name="device">The device's sensors.</param>
    internal static SensorDescriptor? Read(string meaning, IReadOnlyList<SensorDescriptor> device)
    {
        var source = Rules.FirstOrDefault(rule => rule.Key == meaning) is { } rule ? Find(rule, device)
            : MemoryModuleKey().Match(meaning) is { Success: true } module ? Find(ModuleRule(module), device)
            : null;

        return source is { Value: var id } ? device.First(sensor => sensor.Id == id) : null;
    }

    private static SensorRule ModuleRule(Match module) =>
        new(module.Value, null, SensorHardwareKinds.Gpu, "temperature", "GPU Memory Temperature #" + module.Groups["module"].Value);

    private static OverlaySource? Find(SensorRule rule, IReadOnlyList<SensorDescriptor> sensors)
    {
        var sensor = rule.Metric is { } metric ? sensors.FirstOrDefault(candidate => candidate.MetricKey == metric) : null;

        foreach (var name in rule.Names)
        {
            sensor ??= sensors.FirstOrDefault(candidate =>
                candidate.Name == name && string.Equals(candidate.Type, rule.Type, StringComparison.OrdinalIgnoreCase));
        }

        return sensor is null ? null : new OverlaySource(OverlaySourceKind.Sensor, sensor.Id);
    }

    private static OverlaySource? BindCore(Match role, IReadOnlyList<SensorDescriptor> sensors)
    {
        if (!int.TryParse(role.Groups["member"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var member))
        {
            return null;
        }

        var coreType = role.Groups["type"].Value;
        var members = CoresOf(role.Groups["family"].Value, sensors).Where(reading => coreType.Length == 0 || reading.Core.CoreType == coreType).ToArray();

        return member >= 1 && member <= members.Length
            ? new OverlaySource(OverlaySourceKind.Sensor, members[member - 1].Sensor.Id)
            : null;
    }

    /// <summary>The readings of a group of CPU cores on this PC, in the order the group shows them.</summary>
    /// <param name="name">The family: <c>cpu-loads</c>.</param>
    /// <param name="sensors">The sensors of this machine.</param>
    internal static IReadOnlyList<(SensorDescriptor Sensor, CpuTopology Core)> CoresOf(string name, IReadOnlyList<SensorDescriptor> sensors)
    {
        if (!CoreFamilies.TryGetValue(name, out var family))
        {
            return [];
        }

        var readings = sensors
            .Where(sensor => sensor.HardwareKind == SensorHardwareKinds.Cpu
                && string.Equals(sensor.Type, family.Type, StringComparison.OrdinalIgnoreCase))
            .Select(sensor => (Sensor: sensor, Core: CoreOf(sensor, family.Suffix)!))
            .Where(reading => reading.Core is not null)
            .ToArray();

        // A core that reports its threads may report itself as well: then its threads stand for it. One with a single
        // thread, as an E-core beside P-cores with two, reports only itself.
        var threaded = readings.Where(reading => reading.Core.Thread is not null).Select(reading => (reading.Core.CoreType, reading.Core.Core)).ToHashSet();

        return
        [
            .. readings
                .Where(reading => reading.Core.Thread is not null || !threaded.Contains((reading.Core.CoreType, reading.Core.Core)))
                .OrderBy(reading => Array.IndexOf(CoreTypes, reading.Core.CoreType) is >= 0 and var order ? order : CoreTypes.Length)
                .ThenBy(reading => reading.Core.Core)
                .ThenBy(reading => reading.Core.Thread ?? 0),
        ];
    }

    /// <summary>
    /// The core a reading is of, when it is the reading the suffix stands for: the source says so for a
    /// core's load, clock and VID, the name for the others ("Core #3 P Thread #1 (Effective)").
    /// </summary>
    private static CpuTopology? CoreOf(SensorDescriptor sensor, string suffix)
    {
        if (sensor.Topology is { } topology && suffix is "" or "VID")
        {
            return topology;
        }

        return CoreNamed(sensor.Name) is { } named && named.Suffix == suffix ? named.Core : null;
    }

    /// <summary>The core in the name of a sensor, and what the name says behind it; <c>null</c> for a sensor of no core.</summary>
    /// <param name="sensor">The sensor's name.</param>
    internal static (CpuTopology Core, string Suffix)? CoreNamed(string sensor)
    {
        var name = CoreName().Match(sensor.Trim());

        return name.Success
            ? (new CpuTopology(
                name.Groups["type"].Value,
                int.Parse(name.Groups["core"].Value, CultureInfo.InvariantCulture),
                name.Groups["thread"].Success ? int.Parse(name.Groups["thread"].Value, CultureInfo.InvariantCulture) : null), name.Groups["suffix"].Value)
            : null;
    }

    /// <summary>The group of CPU cores a sensor belongs to on the PC that names it so; <c>null</c> for one of no group.</summary>
    /// <param name="type">What it measures, in lower case.</param>
    /// <param name="sensor">Its name.</param>
    internal static (string Family, CpuTopology Core)? CoreFamilyOf(string type, string sensor) =>
        CoreNamed(sensor) is { } named && CoreFamilies.FirstOrDefault(family => family.Value == (type, named.Suffix)).Key is { } name ? (name, named.Core) : null;

    private static OverlaySource? Named(string? name, Func<string, string> shorten) =>
        string.IsNullOrWhiteSpace(name) ? null : new OverlaySource(OverlaySourceKind.Text, shorten(name));

    /// <summary>The processor, as the sensors' source names it.</summary>
    internal static string? CpuName(IReadOnlyList<SensorDescriptor> sensors) =>
        sensors.FirstOrDefault(sensor => sensor.HardwareKind == SensorHardwareKinds.Cpu)?.HardwareName;

    /// <summary>The GPU a game presents on, by the rule the readings of a design follow, and its driver.</summary>
    /// <param name="sensors">The sensors of this machine.</param>
    /// <param name="targetGpu">The GPU as the game's driver names it; <c>null</c> while unknown.</param>
    internal static (string Name, string? Driver)? GpuOf(IReadOnlyList<SensorDescriptor> sensors, string? targetGpu) =>
        SelectGpu(sensors, targetGpu) is { } gpu ? (gpu.Name, gpu.Sensors[0].HardwareDriver) : null;

    private sealed record Device(string Id, string Name, IReadOnlyList<SensorDescriptor> Sensors);

    /// <summary>
    /// The GPU the target presents on. While that is unknown it is the first one that is a card of its own, as in 1.x, else the
    /// first one.
    /// </summary>
    private static Device? SelectGpu(IReadOnlyList<SensorDescriptor> sensors, string? targetGpu)
    {
        var gpus = sensors
            .Where(sensor => sensor.HardwareKind == SensorHardwareKinds.Gpu)
            .GroupBy(sensor => sensor.HardwareId, StringComparer.Ordinal)
            .Select(group => new Device(group.Key, group.First().HardwareName, [.. group]))
            .ToList();

        var usual = gpus.FirstOrDefault(gpu => !gpu.Sensors[0].IsIntegrated) ?? gpus.FirstOrDefault();

        if (string.IsNullOrWhiteSpace(targetGpu))
        {
            return usual;
        }

        var target = gpus.FirstOrDefault(gpu => string.Equals(gpu.Name, targetGpu, StringComparison.OrdinalIgnoreCase));

        // A Vulkan driver and a telemetry source do not name every GPU alike ("Intel(R) UHD Graphics
        // (ADL-S GT1)", "Intel UHD Graphics 770"): then the only one of that vendor is it.
        if (target is null && Vendor(targetGpu) is { } vendor)
        {
            var ofVendor = gpus.Where(gpu => Vendor(gpu.Name) == vendor).ToArray();
            target = ofVendor.Length == 1 ? ofVendor[0] : null;
        }

        return target ?? usual;
    }

    private static string? Vendor(string name) =>
        name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || name.Contains("GeForce", StringComparison.OrdinalIgnoreCase) ? "nvidia"
        : name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ? "amd"
        : name.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "intel"
        : null;

    [GeneratedRegex(@"^avg:(?<seconds>\d{1,3}):(?<key>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex AverageKey();

    [GeneratedRegex(@"^role:(?<family>[a-z-]+)(?:\|(?<type>[A-Z]+))?/(?<member>\d{1,3})$", RegexOptions.CultureInvariant)]
    private static partial Regex RoleKey();

    // The names 1.x's CPU classes give the readings of a core.
    [GeneratedRegex(@"^(?:CPU\s+)?Core\s+#(?<core>\d{1,5})(?:\s+(?<type>LPE|LP|P|E|D))?(?:\s+Thread\s+#(?<thread>\d{1,3}))?\s*(?<suffix>\(Effective\)|Distance to TjMax|\(SMU\)|VID)?$", RegexOptions.CultureInvariant)]
    private static partial Regex CoreName();

    [GeneratedRegex(@"^vramChipTemp(?<module>\d{1,2})$", RegexOptions.CultureInvariant)]
    private static partial Regex MemoryModuleKey();

    [GeneratedRegex(@"^GPU Memory Temperature #(?<module>\d{1,2})$", RegexOptions.CultureInvariant)]
    private static partial Regex ModuleName();
}
