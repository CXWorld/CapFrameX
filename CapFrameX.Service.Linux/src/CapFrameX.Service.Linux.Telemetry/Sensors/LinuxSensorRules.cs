using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Linux.Telemetry.Sensors;

/// <summary>
/// The unit, the well-known metric and the logging default of a sensor, by the rules the Windows
/// source applies to LibreHardwareMonitor's sensors (<c>LhmSensorMapping</c>).
/// </summary>
/// <remarks>
/// <para>
/// The two sources share no code - a platform library never references the other platform - but
/// for the names of the mainboard's sensors (<c>CapFrameX.Service.Linux.Mainboard</c>), so this is
/// a copy of those rules, and the contract between them is the sensor names: a reading the
/// kernel offers under the name the Windows source gives its counterpart ("CPU Total", "CPU
/// Package", "GPU Core", ...) gets the same metric key and the same default here. That is also what
/// makes a capture from Linux readable by the shared report and sensor statistics, which find a
/// capture's sensors by those names.
/// </para>
/// <para>
/// When <c>LhmSensorMapping.MetricKey</c> or <c>IsLoggedByDefault</c> changes, this follows.
/// </para>
/// </remarks>
internal static class LinuxSensorRules
{
    /// <summary>The type string of the catalogue: the kind in lower case.</summary>
    public static string TypeName(SensorKind kind) => kind.ToString().ToLowerInvariant();

    /// <summary>
    /// The unit the Windows source reports a sensor type in; the readers convert the kernel's
    /// units to it (millidegrees, microwatts, kilohertz, bytes).
    /// </summary>
    public static string Unit(SensorKind kind) => kind switch
    {
        SensorKind.Voltage => "V",
        SensorKind.Current => "A",
        SensorKind.Power => "W",
        SensorKind.Clock => "MHz",
        SensorKind.Temperature => "°C",
        SensorKind.Load or SensorKind.Control or SensorKind.Level => "%",
        SensorKind.Fan => "RPM",
        SensorKind.Data => "GB",
        _ => string.Empty,
    };

    /// <summary>The well-known metric a sensor serves, or <c>null</c>.</summary>
    public static string? MetricKey(HardwareInfo hardware, SensorKind kind, string name, CpuTopology? topology)
    {
        switch (hardware.Class, kind)
        {
            case (HardwareClass.Cpu, SensorKind.Load) when name == "CPU Total":
                return WellKnownMetrics.CpuLoad;
            case (HardwareClass.Cpu, SensorKind.Power) when name == "CPU Package":
                return WellKnownMetrics.CpuPower;
            case (HardwareClass.Cpu, SensorKind.Temperature) when name is "CPU Package" or "CPU Package (Tctl/Tdie)" or "Core (Tctl/Tdie)":
                return WellKnownMetrics.CpuTemperature;
            case (HardwareClass.Cpu, SensorKind.Clock) when name == "CPU Max":
                return WellKnownMetrics.CpuClock;
            case (HardwareClass.Memory, SensorKind.Data) when name == "RAM Used":
                return WellKnownMetrics.RamUsed;
            case (HardwareClass.Memory, SensorKind.Data) when name == "RAM Total":
                // Without a counterpart on Windows, which has no such sensor.
                return WellKnownMetrics.RamTotal;
        }

        if (hardware.Class == HardwareClass.Cpu && topology is { Thread: null } core)
        {
            // A per-core reading. A per-thread one has no counterpart: the vocabulary counts cores.
            if (kind == SensorKind.Load)
            {
                return WellKnownMetrics.CpuCoreLoad(core.Core - 1);
            }

            if (kind == SensorKind.Clock)
            {
                return WellKnownMetrics.CpuCoreClock(core.Core - 1);
            }
        }

        if (!hardware.IsGpu)
        {
            return null;
        }

        return (kind, name) switch
        {
            (SensorKind.Load, "GPU Core") => WellKnownMetrics.GpuLoad,
            (SensorKind.Temperature, "GPU Core") => WellKnownMetrics.GpuTemperature,
            (SensorKind.Temperature, "GPU Hot Spot") => WellKnownMetrics.GpuHotSpot,
            (SensorKind.Clock, "GPU Core") => WellKnownMetrics.GpuClock,
            (SensorKind.Power, "GPU Power" or "GPU TBP" or "GPU Total") => WellKnownMetrics.GpuPower,
            (SensorKind.Data, "GPU Memory Dedicated") => WellKnownMetrics.GpuVramUsed,
            (SensorKind.Data, "GPU Memory Total") => WellKnownMetrics.GpuVramTotal,
            _ => null,
        };
    }

    /// <summary>
    /// Whether captures log a sensor until the user says otherwise: the sensors CapFrameX 1.x
    /// switches on by default, so a first capture on Linux carries what one on Windows does.
    /// </summary>
    public static bool IsLoggedByDefault(HardwareInfo hardware, SensorKind kind, string name) => name switch
    {
        "CPU Total" => hardware.Class == HardwareClass.Cpu,
        "CPU Max" => hardware.Class == HardwareClass.Cpu,
        "CPU Max Clock" => kind == SensorKind.Clock,
        "CPU Package" => kind is SensorKind.Power or SensorKind.Temperature,
        "CPU Package (Tctl/Tdie)" => kind == SensorKind.Temperature,
        "GPU Core" => kind is SensorKind.Load or SensorKind.Temperature or SensorKind.Clock,
        "GPU Power" => hardware.Class == HardwareClass.GpuNvidia && kind == SensorKind.Power,
        "GPU Power Limit" => hardware.Class == HardwareClass.GpuNvidia,
        "GPU Total" => hardware.Class == HardwareClass.GpuAmd,
        "GPU TBP" => hardware.Class is HardwareClass.GpuAmd or HardwareClass.GpuIntel,
        "GPU TDP" => hardware.Class == HardwareClass.GpuIntel,
        "RAM Game Used" => hardware.Class == HardwareClass.Memory,
        "GPU Memory Dedicated" or "GPU Memory Allocated" or "GPU Memory Dedicated Game" => kind == SensorKind.Data,
        _ => false,
    };
}
