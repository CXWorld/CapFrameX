using CapFrameX.Service.Contracts.Telemetry;

namespace CapFrameX.Service.Linux.Telemetry.Sensors;

/// <summary>
/// What a sensor measures. The names are LibreHardwareMonitor's sensor types, because their lower
/// case form is the type string of the catalogue and of a capture's sensor data on both platforms.
/// </summary>
internal enum SensorKind
{
    Voltage,
    Current,
    Power,
    Clock,
    Temperature,
    Load,
    Fan,
    Control,
    Data,

    /// <summary>A share that is no load: a battery's charge.</summary>
    Level,

    /// <summary>A number without a unit; 1 or 0 for a condition that holds or does not, as the GPU's limits.</summary>
    Factor,
}

/// <summary>
/// The class of hardware a sensor belongs to. The GPU vendors are told apart as the Windows source
/// tells them apart, because the defaults of CapFrameX 1.x depend on them.
/// </summary>
internal enum HardwareClass
{
    Cpu,
    GpuAmd,
    GpuIntel,
    GpuNvidia,
    GpuOther,
    Memory,
    Storage,
    Motherboard,
    Network,
    Battery,
    Psu,
    Other,
}

/// <summary>One piece of hardware the catalogue groups sensors by.</summary>
/// <param name="Id">
/// Its id, <c>/{hardware}/{index}</c>: the sensor ids without their last two parts, which is how
/// the shared sensor statistics find a capture's hardware again.
/// </param>
/// <param name="Name">What it is called.</param>
/// <param name="Class">What it is.</param>
internal sealed record HardwareInfo(string Id, string Name, HardwareClass Class)
{
    /// <summary>The kind as the contracts spell it.</summary>
    public string Kind => Class switch
    {
        HardwareClass.Cpu => SensorHardwareKinds.Cpu,
        HardwareClass.GpuAmd or HardwareClass.GpuIntel or HardwareClass.GpuNvidia or HardwareClass.GpuOther => SensorHardwareKinds.Gpu,
        HardwareClass.Memory => SensorHardwareKinds.Memory,
        HardwareClass.Storage => SensorHardwareKinds.Storage,
        HardwareClass.Motherboard => SensorHardwareKinds.Motherboard,
        HardwareClass.Network => SensorHardwareKinds.Network,
        HardwareClass.Battery => SensorHardwareKinds.Battery,
        HardwareClass.Psu => SensorHardwareKinds.Psu,
        _ => SensorHardwareKinds.Other,
    };

    /// <summary>Whether it is a graphics card or an integrated GPU.</summary>
    public bool IsGpu => Class is HardwareClass.GpuAmd or HardwareClass.GpuIntel or HardwareClass.GpuNvidia or HardwareClass.GpuOther;
}
