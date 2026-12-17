using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Linux.Telemetry;

/// <summary>
/// What one of the source's readers found the last time the hardware was discovered: whether it
/// can read what it is for, and if not, why.
/// </summary>
/// <remarks>
/// The catalogue only lists sensors that exist, so hardware without any is invisible in it. This
/// is where such hardware shows: an NVIDIA card on the proprietary driver has no sensor the kernel
/// publishes, and its entry here says so and names what would read it.
/// </remarks>
/// <param name="Reader">
/// The reader: one of <see cref="TelemetryReaders"/>.
/// </param>
/// <param name="Subject">What it reads, by name: a processor, a graphics card, "CPU package power".</param>
/// <param name="HardwareId">The id the subject's sensors carry, or would carry if it had any; <c>null</c> for a reader without hardware of its own.</param>
/// <param name="Availability">Whether it can be read, with the reason when it cannot, phrased for a user.</param>
public sealed record TelemetryReaderStatus(
    string Reader,
    string Subject,
    string? HardwareId,
    PlatformAvailability Availability);

/// <summary>The readers of the Linux telemetry source, as <see cref="TelemetryReaderStatus.Reader"/> names them.</summary>
public static class TelemetryReaders
{
    /// <summary>Processor load, clocks and temperatures: <c>/proc/stat</c>, cpufreq, the CPU's hwmon driver.</summary>
    public const string Cpu = "cpu";

    /// <summary>
    /// CPU package power from the RAPL energy counters: under <c>/sys/class/powercap</c> where the
    /// service may read them, through the telemetry helper otherwise.
    /// </summary>
    public const string CpuPower = "cpu.power";

    /// <summary>The model-specific registers of an Intel processor, which the low-level telemetry helper reads.</summary>
    public const string CpuRegisters = "cpu.registers";

    /// <summary>System memory from <c>/proc/meminfo</c>.</summary>
    public const string Memory = "memory";

    /// <summary>A graphics card or an integrated GPU under <c>/sys/class/drm</c>.</summary>
    public const string Gpu = "gpu";

    /// <summary>
    /// What NVAPI adds to an NVIDIA card read through NVML, and what it cannot add for that card.
    /// Apart from <see cref="Gpu"/>, so a card whose NVML sensors work is never named as one
    /// without sensors.
    /// </summary>
    public const string GpuNvapi = "gpu.nvapi";

    /// <summary>A battery that powers the system, under <c>/sys/class/power_supply</c>.</summary>
    public const string Battery = "battery";

    /// <summary>Every other hwmon chip: drives, the mainboard, DIMMs, network adapters.</summary>
    public const string Hwmon = "hwmon";
}
