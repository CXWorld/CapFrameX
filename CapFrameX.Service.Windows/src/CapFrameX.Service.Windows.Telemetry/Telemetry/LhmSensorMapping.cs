using System.Globalization;
using System.Text.RegularExpressions;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Monitoring.Hardware;

namespace CapFrameX.Service.Monitoring.Telemetry;

/// <summary>What the mapping needs to know about one LibreHardwareMonitor sensor.</summary>
/// <param name="HardwareType">The class of the hardware the sensor belongs to.</param>
/// <param name="HardwareId">The hardware's identifier, for example <c>/gpu-nvidia/0</c>.</param>
/// <param name="HardwareName">The hardware's name, for example <c>NVIDIA GeForce RTX 5090</c>.</param>
/// <param name="SensorType">What the sensor measures.</param>
/// <param name="SensorId">The sensor's identifier, for example <c>/gpu-nvidia/0/temperature/0</c>.</param>
/// <param name="SensorName">The sensor's name, for example <c>GPU Core</c>.</param>
public readonly record struct LhmSensorInfo(
    HardwareType HardwareType,
    string HardwareId,
    string HardwareName,
    SensorType SensorType,
    string SensorId,
    string SensorName);

/// <summary>
/// Maps LibreHardwareMonitor's sensors onto the platform-neutral catalogue: the hardware kind, the
/// unit, the well-known metric a sensor serves, whether captures log it by default, and where a
/// per-core reading sits.
/// </summary>
/// <remarks>
/// Pure, so it is tested against the names the hardware classes give their sensors without any
/// hardware. Names are LibreHardwareMonitor's own and are the contract here: a renamed sensor in a
/// future LHM sync loses its metric key until this mapping follows, which the tests against the
/// simulated hardware then show.
/// </remarks>
public static partial class LhmSensorMapping
{
    /// <summary>Describes one sensor.</summary>
    /// <param name="sensor">The sensor as the hardware classes report it.</param>
    public static SensorDescriptor Describe(LhmSensorInfo sensor) =>
        new(sensor.SensorId, sensor.SensorName, sensor.HardwareName, Unit(sensor.SensorType), MetricKey(sensor))
        {
            HardwareId = sensor.HardwareId,
            HardwareKind = Kind(sensor.HardwareType),
            Type = sensor.SensorType.ToString().ToLowerInvariant(),
            LoggedByDefault = IsLoggedByDefault(sensor),
            // Reaching a register of the mainboard's controller is a write while the firmware uses it.
            OnlyWhenChosen = sensor.HardwareType == HardwareType.EmbeddedController,
            Topology = Topology(sensor),
        };

    /// <summary>The kind of hardware, as the catalogue spells it.</summary>
    /// <param name="type">LibreHardwareMonitor's hardware class.</param>
    public static string Kind(HardwareType type) => type switch
    {
        HardwareType.Cpu => SensorHardwareKinds.Cpu,
        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => SensorHardwareKinds.Gpu,
        HardwareType.Memory => SensorHardwareKinds.Memory,
        HardwareType.Storage => SensorHardwareKinds.Storage,
        HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.EmbeddedController => SensorHardwareKinds.Motherboard,
        HardwareType.Network => SensorHardwareKinds.Network,
        HardwareType.Battery => SensorHardwareKinds.Battery,
        HardwareType.Psu => SensorHardwareKinds.Psu,
        _ => SensorHardwareKinds.Other,
    };

    /// <summary>The unit LibreHardwareMonitor reports a sensor type in.</summary>
    /// <param name="type">The sensor type.</param>
    public static string Unit(SensorType type) => type switch
    {
        SensorType.Voltage => "V",
        SensorType.Current => "A",
        SensorType.Power => "W",
        SensorType.Clock => "MHz",
        SensorType.Temperature => "°C",
        SensorType.Load or SensorType.Control or SensorType.Level or SensorType.Humidity => "%",
        SensorType.Frequency => "Hz",
        SensorType.Fan => "RPM",
        SensorType.Flow => "L/h",
        SensorType.Data => "GB",
        SensorType.SmallData => "MB",
        SensorType.Throughput => "B/s",
        SensorType.TimeSpan => "s",
        SensorType.Timing => "ns",
        SensorType.Energy => "mWh",
        SensorType.Noise => "dBA",
        SensorType.Conductivity => "µS/cm",
        SensorType.Latency => "ms",
        SensorType.DataRate => "MT/s",
        _ => string.Empty,
    };

    /// <summary>
    /// The well-known metric a sensor serves, or <c>null</c>. The names are the ones CapFrameX 1.x
    /// reads its capture summary from (<c>SessionSensorData2</c>), so a tile shows what a 1.x
    /// capture of the same machine summarises.
    /// </summary>
    /// <param name="sensor">The sensor.</param>
    public static string? MetricKey(LhmSensorInfo sensor)
    {
        var name = sensor.SensorName;
        var isGpu = Kind(sensor.HardwareType) == SensorHardwareKinds.Gpu;

        switch (sensor.HardwareType, sensor.SensorType)
        {
            case (HardwareType.Cpu, SensorType.Load) when name == "CPU Total":
                return WellKnownMetrics.CpuLoad;
            case (HardwareType.Cpu, SensorType.Power) when name == "CPU Package":
                return WellKnownMetrics.CpuPower;
            case (HardwareType.Cpu, SensorType.Temperature) when name is "CPU Package" or "CPU Package (Tctl/Tdie)" or "Core (Tctl/Tdie)":
                return WellKnownMetrics.CpuTemperature;
            case (HardwareType.Cpu, SensorType.Clock) when name == "CPU Max":
                return WellKnownMetrics.CpuClock;
            case (HardwareType.Memory, SensorType.Data) when name == "RAM Used":
                return WellKnownMetrics.RamUsed;
        }

        if (sensor.HardwareType == HardwareType.Cpu && Topology(sensor) is { Thread: null } core)
        {
            // A per-core reading. A per-thread one has no counterpart: the vocabulary counts cores.
            if (sensor.SensorType == SensorType.Load)
            {
                return WellKnownMetrics.CpuCoreLoad(core.Core - 1);
            }

            if (sensor.SensorType == SensorType.Clock)
            {
                return WellKnownMetrics.CpuCoreClock(core.Core - 1);
            }
        }

        if (!isGpu)
        {
            return null;
        }

        return (sensor.SensorType, name) switch
        {
            (SensorType.Load, "GPU Core") => WellKnownMetrics.GpuLoad,
            (SensorType.Temperature, "GPU Core") => WellKnownMetrics.GpuTemperature,
            (SensorType.Temperature, "GPU Hot Spot") => WellKnownMetrics.GpuHotSpot,
            (SensorType.Clock, "GPU Core") => WellKnownMetrics.GpuClock,
            (SensorType.Power, "GPU Power" or "GPU TBP" or "GPU Total") => WellKnownMetrics.GpuPower,
            (SensorType.Data, "GPU Memory Dedicated") => WellKnownMetrics.GpuVramUsed,
            (SensorType.Data, "GPU Memory Total") => WellKnownMetrics.GpuVramTotal,
            _ => null,
        };
    }

    /// <summary>
    /// Whether captures log a sensor until the user says otherwise: exactly the sensors CapFrameX
    /// 1.x switches on by default (<c>SensorEntryProvider.GetIsDefaultActiveSensor</c>), so a first
    /// capture with 2.0 carries what one with 1.x did.
    /// </summary>
    /// <param name="sensor">The sensor.</param>
    public static bool IsLoggedByDefault(LhmSensorInfo sensor)
    {
        var hardware = sensor.HardwareType;
        var type = sensor.SensorType;

        return sensor.SensorName switch
        {
            "CPU Total" => hardware == HardwareType.Cpu,
            "CPU Max" => hardware == HardwareType.Cpu,
            "CPU Max Clock" => type == SensorType.Clock,
            "CPU Package" => type is SensorType.Power or SensorType.Temperature,
            "CPU Package (Tctl/Tdie)" => type == SensorType.Temperature,
            "GPU Core" => type is SensorType.Load or SensorType.Temperature or SensorType.Clock,
            "GPU Power" => hardware == HardwareType.GpuNvidia && type == SensorType.Power,
            "GPU Power Limit" => hardware == HardwareType.GpuNvidia,
            "GPU Total" => hardware == HardwareType.GpuAmd,
            "GPU TBP" => hardware is HardwareType.GpuAmd or HardwareType.GpuIntel,
            "GPU TDP" => hardware == HardwareType.GpuIntel,
            "RAM Game Used" => hardware == HardwareType.Memory,
            "GPU Memory Dedicated" or "GPU Memory Allocated" or "GPU Memory Dedicated Game" => type == SensorType.Data,
            _ => false,
        };
    }

    /// <summary>
    /// Where a per-core or per-thread CPU load or clock sits, from the name the CPU classes give
    /// it: <c>Core #3 P Thread #2</c>, <c>Core #9 E</c>, <c>Core #1</c>. The core type comes from
    /// the processor's topology, which those classes read from CPUID; nothing is guessed here.
    /// </summary>
    /// <param name="sensor">The sensor.</param>
    public static CpuTopology? Topology(LhmSensorInfo sensor)
    {
        if (sensor.HardwareType != HardwareType.Cpu || sensor.SensorType is not (SensorType.Load or SensorType.Clock))
        {
            return null;
        }

        var match = CoreName().Match(sensor.SensorName.Trim());

        if (!match.Success)
        {
            return null;
        }

        var core = int.Parse(match.Groups["core"].Value, CultureInfo.InvariantCulture);
        int? thread = match.Groups["thread"].Success ? int.Parse(match.Groups["thread"].Value, CultureInfo.InvariantCulture) : null;

        return new CpuTopology(match.Groups["type"].Success ? match.Groups["type"].Value : string.Empty, core, thread);
    }

    // The names GenericCpu, IntelCpu and Amd17Cpu give per-core readings; suffixed ones - effective
    // clocks, temperatures to TjMax - are other readings of the same core and stay out.
    [GeneratedRegex(@"^(?:CPU\s+)?Core\s+#(?<core>\d{1,5})(?:\s+(?<type>LPE|LP|P|E|D))?(?:\s+Thread\s+#(?<thread>\d{1,3}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex CoreName();
}
