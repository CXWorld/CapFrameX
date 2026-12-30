using CapFrameX.Service.Application.Power;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>The hardware of this PC, as a design can read it.</summary>
/// <param name="Sensors">Its sensors.</param>
/// <param name="Frames">What its frame source delivers.</param>
/// <param name="Groups">The groups of CPU readings it has.</param>
/// <param name="Game">The keys its overlay reads in the game.</param>
public sealed record OverlayHardware(IReadOnlyList<SensorDescriptor> Sensors, FrameMetrics Frames, IReadOnlyList<OverlaySourceGroupDto> Groups, IReadOnlyCollection<string>? Game = null);

/// <summary>
/// What a tile of a design can read: the readings every PC has by their meaning ("gpuTemp"), and this PC's sensors one
/// by one.
/// </summary>
/// <remarks>
/// <para>
/// A design that reads by meaning fits any PC, so these come first and an editor offers them before the sensor behind
/// them. 1.x's designer writes the source it found instead; both programs read both.
/// </para>
/// <para>
/// A single sensor is named as 1.x names it, by device, type and sensor, so a design goes back and forth between the
/// two. Only where a machine has such a sensor twice its id here is added.
/// </para>
/// <para>
/// Whoever looks for a sensor by the name it has here chooses a reading for this PC alone, mostly without wanting to. So a sensor
/// that a meaning reads here says which, and an editor writes that (<see cref="OverlaySourceDto.Meaning"/>), as the import of a
/// design does. A meaning is of the graphics card the game runs on: with two of them here a sensor of one is that of the one.
/// </para>
/// </remarks>
/// <param name="sensors">Asks for the sensors of this machine. The first answer may take seconds.</param>
/// <param name="frames">What the frame source delivers.</param>
/// <param name="game">The keys the overlay's backend reads in the game.</param>
public sealed class OverlaySources(
    Func<CancellationToken, Task<IReadOnlyList<SensorDescriptor>>> sensors, Func<FrameMetrics> frames, Func<IReadOnlyCollection<string>>? game = null)
{
    private const string Frames = "Frames";
    private const string Game = "Game and capture";
    private const string Gpu = "GPU";
    private const string Cpu = "CPU";
    private const string Memory = "Memory";
    private const string Pc = "System";

    private sealed record Meaning(string Key, string Name, string Unit, string Category, bool IsText = false);

    private static readonly Meaning[] Meanings =
    [
        new("fpsCurrent", "Frame rate", "FPS", Frames),
        new("fps", "Average frame rate", "FPS", Frames),
        new("fps1pctLow", "1 % low", "FPS", Frames),
        new("fps0dot1pctLow", "0.1 % low", "FPS", Frames),
        new("fps0dot2pctLow", "0.2 % low", "FPS", Frames),
        new("fpsP1", "P1", "FPS", Frames),
        new("fpsP0dot1", "P0.1", "FPS", Frames),
        new("fpsP0dot2", "P0.2", "FPS", Frames),
        new("frametimeCurrent", "Frame time", "ms", Frames),
        new("frametime", "Average frame time", "ms", Frames),
        new("displayTime", "Display time", "ms", Frames),
        new("stuttering", "Stutter", "%", Frames),
        new("gpuActiveTime", "GPU busy", "ms", Frames),
        new("gpuActiveDeviation", "GPU busy deviation", "%", Frames),
        new("cpuActiveTime", "CPU busy", "ms", Frames),
        new("pcLatency", "PC latency", "ms", Frames),
        new("animationError", "Animation error", "ms", Frames),
        new("processName", "Game", "", Game, IsText: true),
        new("graphicsApi", "Graphics API", "", Game, IsText: true),
        new("presentMode", "Present mode", "", Game, IsText: true),
        new("frameWarp", "Reflex Frame Warp", "", Game, IsText: true),
        new("resolution", "Resolution", "", Game, IsText: true),
        new(OverlayGameKeys.UpscalerVersion, "Upscaler", "", Game, IsText: true),
        new(OverlayGameKeys.FrameGenerationTechnology, "Frame generation", "", Game, IsText: true),
        new(OverlayGameKeys.FrameGenerationStatus, "Frame generation status", "", Game, IsText: true),
        new(OverlayGameKeys.FrameGenerationVersion, "Frame generation version", "", Game, IsText: true),
        new(OverlayGameKeys.FrameGenerationFactor, "Frame generation factor", "", Game, IsText: true),
        new("captureStatus", "Capture status", "", Game, IsText: true),
        new("captureTimer", "Capture timer", "s", Game),
        new("runHistory", "Runs", "", Game, IsText: true),
        new("runAggregation", "Result of the runs", "", Game, IsText: true),
        new("runCount", "Number of runs", "", Game),
        new("runOutlierCount", "Number of outliers", "", Game),
        new("gpuNameShort", "GPU name, short", "", Gpu, IsText: true),
        new("gpuName", "GPU name", "", Gpu, IsText: true),
        new("gpuLoad", "GPU load", "%", Gpu),
        new("gpuTemp", "GPU temperature", "°C", Gpu),
        new("gpuHotSpot", "GPU hot spot", "°C", Gpu),
        new("gpuPower", "GPU power", "W", Gpu),
        new("gpuClock", "GPU clock", "MHz", Gpu),
        new("gpuMemoryClock", "GPU memory clock", "MHz", Gpu),
        new("gpuFan", "GPU fan", "RPM", Gpu),
        new("gpuFanPercent", "GPU fan, percent", "%", Gpu),
        new("vramUsed", "VRAM used", "GB", Gpu),
        new("vramTotal", "VRAM", "GB", Gpu),
        new("vramLoad", "VRAM load", "%", Gpu),
        new("vramTemp", "VRAM temperature", "°C", Gpu),
        new("vramTempSpread", "VRAM temperature spread", "°C", Gpu),
        new("gpuDriver", "GPU driver", "", Gpu, IsText: true),
        new("cpuNameShort", "CPU name, short", "", Cpu, IsText: true),
        new("cpuName", "CPU name", "", Cpu, IsText: true),
        new("cpuLoad", "CPU load", "%", Cpu),
        new("cpuTemp", "CPU temperature", "°C", Cpu),
        new("cpuPower", "CPU power", "W", Cpu),
        new("cpuClock", "CPU clock", "MHz", Cpu),
        new("cpuPCoreClock", "P-core clock", "MHz", Cpu),
        new("cpuECoreClock", "E-core clock", "MHz", Cpu),
        new("ramUsed", "RAM used", "GB", Memory),
        new("ramTotal", "RAM", "GB", Memory),
        new("ramLoad", "RAM load", "%", Memory),
        new("ramDescription", "Memory modules", "", Memory, IsText: true),
        new("batteryLevel", "Battery", "%", Pc),
        new("pmdGpuPower", "GPU power, measured", "W", Pc),
        new("pmdCpuPower", "CPU power, measured", "W", Pc),
        new("pmdSystemPower", "System power, measured", "W", Pc),
        new("systemTime", "Time", "", Pc, IsText: true),
        new("osVersion", "Operating system", "", Pc, IsText: true),
        new("mainboardName", "Mainboard", "", Pc, IsText: true),
        new("hookStatus", "Overlay status", "", Pc, IsText: true),
    ];

    // The families of OverlayBinding, under 1.x's names for them.
    private static readonly (string Family, string Name)[] CoreGroups =
    [
        ("cpu-loads", "CPU core / thread loads"),
        ("cpu-clocks", "CPU core clocks"),
        ("cpu-effective-clocks", "CPU effective clocks"),
        ("cpu-temperatures", "CPU core temperatures"),
        ("cpu-thermal-headroom", "CPU thermal headroom"),
        ("cpu-core-power", "CPU core power"),
        ("cpu-core-vid", "CPU core VID"),
    ];

    // How the names of mainboard sensors begin that nothing else in the PC has.
    private static readonly string[] DistinctMainboardNames = ["VRM", "Chipset", "T Sensor", "Water", "+"];

    /// <summary>What this service has no reading for, but a design of 1.x may name.</summary>
    private static readonly Dictionary<string, string> OtherNames = new(StringComparer.Ordinal)
    {
        ["runHistoryTable"] = "Run history",
        ["appCpuLoad"] = "CPU load of CapFrameX",
        ["batteryRemaining"] = "Battery time",
        ["ping"] = "Ping",
        ["frametimes"] = "Frame times",
        ["displaytimes"] = "Display times",
        ["framerates"] = "Frame rates",
        ["framespersecond"] = "Counted frame rate",
    };

    /// <summary>Everything a tile can read here, with what this PC does not have marked so.</summary>
    /// <param name="cancellationToken">Cancels the question.</param>
    public async Task<OverlaySourcesResponse> GetAsync(CancellationToken cancellationToken = default)
    {
        var found = await sensors(cancellationToken);

        return new OverlaySourcesResponse(List(found, frames(), game?.Invoke()), Groups(found));
    }

    /// <summary>The sensors of this PC, for somebody who fits a design to them.</summary>
    /// <param name="cancellationToken">Cancels the question.</param>
    public async Task<OverlayHardware> HardwareAsync(CancellationToken cancellationToken = default)
    {
        var found = await sensors(cancellationToken);

        return new OverlayHardware(found, frames(), Groups(found), game?.Invoke());
    }

    /// <summary>The meaning or the sensor a key stands for, spelled in one way.</summary>
    /// <param name="key">The key of a design.</param>
    public static string Canonical(string key) =>
        SavedOverlayKeys.Meaning(key)
        ?? (SavedOverlayKeys.TryReadSensor(key, out var names, out _) && names is not null ? SavedOverlayKeys.SensorKey(names) : key);

    /// <summary>What a key is called, on any PC.</summary>
    /// <param name="key">The key of a design.</param>
    public static string NameOf(string key)
    {
        var meaning = Canonical(key);

        if (Meanings.FirstOrDefault(known => known.Key == meaning) is { } found)
        {
            return found.Name;
        }

        if (OtherNames.TryGetValue(meaning, out var name))
        {
            return name;
        }

        if (meaning.StartsWith("vramChipTemp", StringComparison.Ordinal))
        {
            return $"Memory module {meaning["vramChipTemp".Length..]}";
        }

        // "role:cpu-loads|P/3", whichever processor it is.
        if (meaning.StartsWith("role:", StringComparison.Ordinal) && meaning.Split('/') is [var group, var place])
        {
            return group.Split('|') is [_, var type] ? $"No. {place} of the {CoresName(type)}" : $"No. {place}";
        }

        // "AMD Ryzen 7 9800X3D/temperature/CPU Package (Tctl/Tdie)": the sensor comes last, and may have a slash itself.
        return !SavedOverlayKeys.TryReadSensor(key, out var names, out var id) ? key
            : names is not null && DesignHardware.TryRead(names, out _, out _, out var sensor) ? sensor
            : (names ?? id)!.Split('/')[^1];
    }

    /// <summary>
    /// What a tile is labelled with for a sensor: its name, and for one of the mainboard the short one of 1.x's overlay
    /// ("VRM", "CPU Fan"). What the processor or the memory could have too keeps a prefix ("MB CPU").
    /// </summary>
    /// <param name="sensorName">The sensor's name.</param>
    public static string LabelOf(string sensorName)
    {
        const string prefix = "Mainboard ";

        ArgumentNullException.ThrowIfNull(sensorName);

        if (!sensorName.StartsWith(prefix, StringComparison.Ordinal))
        {
            return sensorName;
        }

        var name = SensorIdentity.WithoutNote(sensorName)[prefix.Length..];
        var isDistinct = name.Contains("Fan", StringComparison.Ordinal) || name.Contains("Pump", StringComparison.Ordinal)
            || DistinctMainboardNames.Any(start => name.StartsWith(start, StringComparison.Ordinal));

        return isDistinct ? name : "MB " + name;
    }

    /// <summary>The unit of a reading, where it has one of its own on any PC.</summary>
    /// <param name="key">The key of a design.</param>
    public static string? UnitOf(string key) => Canonical(key) is var meaning && Meanings.FirstOrDefault(known => known.Key == meaning) is { Unit.Length: > 0 } found ? found.Unit : null;

    /// <summary>What the readings of a group tile are called, also of one that 1.x bound to the sensors of a PC.</summary>
    /// <param name="key">What the design writes for them: <c>role:cpu-loads|P</c>, or <c>device:…/cpu-loads|%|P</c>.</param>
    public static string GroupNameOf(string key)
    {
        // 1.x writes device, family, unit and perhaps the type of the cores: "device:…|device:…/cpu-loads|%|P".
        var parts = key.Split('|');
        var name = CoreGroups.FirstOrDefault(group => parts.Any(part => part[(part.LastIndexOfAny(['/', ':']) + 1)..] == group.Family)).Name ?? "Readings";

        return parts.Length > 1 && OverlayBinding.CoreTypes.Contains(parts[^1]) ? GroupName(name, parts[^1]) : name;
    }

    /// <summary>Whether this service could read a key, given the hardware. What it does not know, 1.x may.</summary>
    /// <param name="key">The key of a design.</param>
    /// <param name="game">The keys the overlay's backend reads in the game.</param>
    public static bool IsKnown(string key, IReadOnlyCollection<string>? game) => Canonical(key) is var meaning
        && ((!OverlayGameKeys.All.Contains(meaning) && !PowerMeasurement.OverlayKeys.Contains(meaning)) || game?.Contains(meaning) == true)
        && (!OtherNames.ContainsKey(meaning) || OverlayBinding.SessionKeys.Contains(meaning, StringComparer.Ordinal));

    /// <summary>Whether a key reads a text.</summary>
    /// <param name="key">The key of a design.</param>
    public static bool IsText(string key) => Canonical(key) is var meaning && Meanings.Any(known => known.Key == meaning && known.IsText);

    /// <summary>The groups of CPU readings this PC has: of every core, and of each type where it has several.</summary>
    internal static IReadOnlyList<OverlaySourceGroupDto> Groups(IReadOnlyList<SensorDescriptor> sensors)
    {
        var groups = new List<OverlaySourceGroupDto>();

        foreach (var (family, name) in CoreGroups)
        {
            var readings = OverlayBinding.CoresOf(family, sensors);
            var types = readings.Select(reading => reading.Core.CoreType ?? string.Empty).Where(type => type.Length > 0).Distinct().ToArray();

            Add($"role:{family}", name, readings);

            foreach (var type in types.Length > 1 ? types : [])
            {
                Add($"role:{family}|{type}", GroupName(name, type), [.. readings.Where(reading => reading.Core.CoreType == type)]);
            }
        }

        return groups;

        void Add(string key, string name, IReadOnlyList<(SensorDescriptor Sensor, CpuTopology Core)> readings)
        {
            // One reading is no group, as in 1.x.
            if (readings.Count > 1)
            {
                groups.Add(new OverlaySourceGroupDto(key, name, readings[0].Sensor.Unit, [.. readings.Select((reading, index) =>
                    new OverlaySourceGroupMemberDto(
                        $"{key}/{index + 1}",
                        reading.Sensor.Name,
                        string.IsNullOrEmpty(reading.Core.CoreType) ? null : reading.Core.CoreType,
                        reading.Core.Core,
                        reading.Core.Thread))]));
            }
        }
    }

    internal static IReadOnlyList<OverlaySourceDto> List(IReadOnlyList<SensorDescriptor> sensors, FrameMetrics frames, IReadOnlyCollection<string>? game = null)
    {
        var modules = Enumerable.Range(1, 48).Select(module => $"vramChipTemp{module}").ToArray();
        var bound = OverlayBinding.Create([.. Meanings.Select(meaning => meaning.Key), .. modules], sensors, frames, targetGpu: null, game).Sources;

        var sources = Meanings
            .Select(meaning => new OverlaySourceDto(meaning.Key, meaning.Name, meaning.Unit, meaning.Category, null, meaning.IsText, bound.ContainsKey(meaning.Key)))
            .ToList();

        var meanings = new Dictionary<string, OverlaySourceDto>(StringComparer.Ordinal);

        sources.AddRange(modules.Where(bound.ContainsKey).Select(key => new OverlaySourceDto(key, NameOf(key), "°C", Gpu, null, false, true)));

        foreach (var source in sources)
        {
            if (bound.TryGetValue(source.Key, out var reads) && reads.Kind == OverlaySourceKind.Sensor)
            {
                meanings.TryAdd(reads.Value, source);
            }
        }

        var cards = sensors.Where(sensor => sensor.HardwareKind == SensorHardwareKinds.Gpu).Select(sensor => sensor.HardwareId).Distinct(StringComparer.Ordinal).Count();
        var devices = sensors
            .GroupBy(sensor => sensor.HardwareName, StringComparer.Ordinal)
            .ToDictionary(device => device.Key, device => device.Select(sensor => sensor.HardwareId).Distinct(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);

        foreach (var named in sensors.GroupBy(SensorIdentity.Names, StringComparer.Ordinal))
        {
            foreach (var sensor in named)
            {
                var twins = devices[sensor.HardwareName];

                sources.Add(new OverlaySourceDto(
                    SavedOverlayKeys.SensorKey(named.Key, named.Count() > 1 ? sensor.Id : null),
                    sensor.Name,
                    sensor.Unit,
                    TypeName(sensor.Type),
                    twins.Count > 1 ? $"{sensor.HardwareName} #{twins.IndexOf(sensor.HardwareId) + 1}" : sensor.HardwareName,
                    false,
                    true,
                    MeaningOf(sensor)));
            }
        }

        return sources;

        // In another unit it would stand beside a wrong one.
        string? MeaningOf(SensorDescriptor sensor) =>
            (sensor.HardwareKind != SensorHardwareKinds.Gpu || cards == 1) && meanings.TryGetValue(sensor.Id, out var meaning) && meaning.Unit == sensor.Unit ? meaning.Key : null;
    }

    private static string GroupName(string name, string type) => $"{name}, {CoresName(type)}";

    private static string CoresName(string type) => $"{(type == "LPE" ? "LP-E" : type)}-cores";

    private static string TypeName(string type) => type.ToLowerInvariant() switch
    {
        "clock" or "frequency" or "datarate" => "Clocks",
        "temperature" => "Temperatures",
        "power" or "energy" or "voltage" or "current" => "Power and voltage",
        "load" or "factor" or "level" => "Load",
        "data" or "smalldata" => "Capacity",
        "fan" or "control" or "flow" => "Cooling",
        "throughput" => "Throughput",
        _ => "Other",
    };
}
