namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// One sensor a telemetry source offers. <see cref="Id"/> stays platform-specific;
/// <see cref="MetricKey"/> is how the sensor joins the platform-neutral vocabulary, and is
/// <c>null</c> for sensors that have no counterpart there.
/// </summary>
/// <param name="Id">Stable, platform-specific sensor id.</param>
/// <param name="Name">Display name.</param>
/// <param name="HardwareName">Hardware the sensor belongs to.</param>
/// <param name="Unit">Unit of the values, for example <c>%</c>, <c>W</c> or <c>°C</c>.</param>
/// <param name="MetricKey">Well-known metric key, when this sensor serves one.</param>
/// <param name="MinInterval">Shortest interval at which the value actually changes.</param>
public sealed record SensorDescriptor(
    string Id,
    string Name,
    string HardwareName,
    string Unit,
    string? MetricKey = null,
    TimeSpan? MinInterval = null)
{
    /// <summary>
    /// Id of the hardware the sensor belongs to. Two cards of the same model have the same name
    /// and different ids, so this is what sensors are grouped by.
    /// </summary>
    public string HardwareId { get; init; } = HardwareName;

    /// <summary>What kind of hardware it is, one of the <c>SensorHardwareKinds</c> of the contracts.</summary>
    public string HardwareKind { get; init; } = "other";

    /// <summary>The version of the driver the hardware runs with, where the source knows it: a graphics card's.</summary>
    public string? HardwareDriver { get; init; }

    /// <summary>
    /// Whether the hardware is a part of the processor, as an integrated GPU is. Of several GPUs a game mostly runs on one that is not.
    /// </summary>
    public bool IsIntegrated { get; init; }

    /// <summary>What the sensor measures, in lower case: <c>temperature</c>, <c>power</c>, <c>load</c>, ...</summary>
    public string Type { get; init; } = string.Empty;

    /// <summary>
    /// Whether captures log it until the user says otherwise. The source decides, because the
    /// defaults are a platform's names: on Windows they are the sensors CapFrameX 1.x logged.
    /// </summary>
    public bool LoggedByDefault { get; init; }

    /// <summary>
    /// Whether the sensor is read only for somebody who names it, and not for those who want every sensor: a
    /// mainboard's embedded controller, whose registers are reached by writing to it while the firmware uses it.
    /// </summary>
    public bool OnlyWhenChosen { get; init; }

    /// <summary>
    /// Where a per-core or per-thread CPU reading sits, so its readings can be grouped by core
    /// type; <c>null</c> for every other sensor.
    /// </summary>
    public CpuTopology? Topology { get; init; }
}

/// <summary>Where a per-core or per-thread CPU reading sits.</summary>
/// <param name="CoreType">
/// The core type as the processor reports it: <c>P</c>, <c>E</c>, <c>LPE</c> on hybrid Intel
/// processors, <c>P</c>, <c>D</c>, <c>LP</c> on hybrid AMD ones, empty where all cores are alike.
/// </param>
/// <param name="Core">The core's number, from 1.</param>
/// <param name="Thread">The thread's number within its core, from 1, or <c>null</c> for a per-core reading.</param>
public sealed record CpuTopology(string CoreType, int Core, int? Thread = null);
