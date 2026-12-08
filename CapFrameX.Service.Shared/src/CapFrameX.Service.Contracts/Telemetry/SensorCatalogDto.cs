namespace CapFrameX.Service.Contracts.Telemetry;

/// <summary>The kinds of hardware a sensor can belong to.</summary>
/// <remarks>
/// A short, platform-neutral vocabulary: the view picks an icon and an order by it, and neither
/// should depend on how a platform names its hardware classes.
/// </remarks>
public static class SensorHardwareKinds
{
    /// <summary>A processor.</summary>
    public const string Cpu = "cpu";

    /// <summary>A graphics card or an integrated GPU.</summary>
    public const string Gpu = "gpu";

    /// <summary>System memory.</summary>
    public const string Memory = "memory";

    /// <summary>A drive.</summary>
    public const string Storage = "storage";

    /// <summary>The mainboard, its Super I/O chip and embedded controller.</summary>
    public const string Motherboard = "motherboard";

    /// <summary>A network adapter.</summary>
    public const string Network = "network";

    /// <summary>A battery.</summary>
    public const string Battery = "battery";

    /// <summary>A power supply.</summary>
    public const string Psu = "psu";

    /// <summary>A fan or pump controller, and anything else.</summary>
    public const string Other = "other";

    /// <summary>The order the view lists hardware in: what a benchmark is about first.</summary>
    public static IReadOnlyList<string> Order { get; } =
        [Cpu, Gpu, Memory, Storage, Motherboard, Network, Battery, Psu, Other];
}

/// <summary>Whether something works on this machine, and if not, why.</summary>
/// <param name="State">One of the capability states: <c>available</c>, <c>unavailable</c>, <c>planned</c>.</param>
/// <param name="Reason">Why it is not available, phrased for a user; <c>null</c> when it is.</param>
public sealed record SensorAccessDto(string State, string? Reason = null);

/// <summary>One sensor of the catalogue.</summary>
/// <param name="Id">Platform-specific id; stable across starts of the same machine.</param>
/// <param name="Name">What the platform calls it, for example <c>GPU Core</c>.</param>
/// <param name="Type">What it measures, in lower case: <c>temperature</c>, <c>power</c>, <c>load</c>, ...</param>
/// <param name="Unit">The unit of its values, for example <c>°C</c>.</param>
/// <param name="MetricKey">The well-known metric it serves, if any (<see cref="WellKnownMetrics"/>).</param>
/// <param name="Logged">Whether it is written into captures.</param>
/// <param name="LoggedByDefault">Whether it would be without the user's changes.</param>
/// <param name="CoreType">
/// For a per-core or per-thread CPU reading, the core type: <c>P</c>, <c>E</c>, <c>LPE</c> on hybrid
/// Intel processors, <c>P</c>, <c>D</c>, <c>LP</c> on hybrid AMD ones, empty where all cores are alike.
/// <c>null</c> for every other sensor.
/// </param>
/// <param name="Core">For a per-core or per-thread CPU reading, the core's number, from 1.</param>
/// <param name="Thread">For a per-thread CPU reading, the thread's number within its core, from 1.</param>
public sealed record SensorDto(
    string Id,
    string Name,
    string Type,
    string Unit,
    string? MetricKey,
    bool Logged,
    bool LoggedByDefault,
    string? CoreType = null,
    int? Core = null,
    int? Thread = null);

/// <summary>One piece of hardware and its sensors.</summary>
/// <param name="Id">Platform-specific id of the hardware.</param>
/// <param name="Name">What it is called, for example <c>GeForce RTX 5090</c>.</param>
/// <param name="Kind">One of <see cref="SensorHardwareKinds"/>.</param>
/// <param name="Sensors">Its sensors, in the order the platform lists them.</param>
public sealed record SensorDeviceDto(string Id, string Name, string Kind, IReadOnlyList<SensorDto> Sensors);

/// <summary>Everything the sensor view lists: the hardware, its sensors and what is logged.</summary>
/// <param name="Telemetry">Whether sensors can be read at all.</param>
/// <param name="LowLevel">
/// Whether the privileged hardware access works that some sensors need - PawnIO on Windows, the
/// privileged helper on Linux. Without it those sensors are missing, the rest still read.
/// </param>
/// <param name="Source">What reads the sensors, for the footer: <c>PawnIO 2.2 · modules 0.2.12</c>.</param>
/// <param name="PollingIntervalMs">How often the sensors are read while something needs them.</param>
/// <param name="Devices">The hardware, in <see cref="SensorHardwareKinds.Order"/>.</param>
public sealed record SensorsResponse(
    SensorAccessDto Telemetry,
    SensorAccessDto LowLevel,
    string? Source,
    int PollingIntervalMs,
    IReadOnlyList<SensorDeviceDto> Devices);
