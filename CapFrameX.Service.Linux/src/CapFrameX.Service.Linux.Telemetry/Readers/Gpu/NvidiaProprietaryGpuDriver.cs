using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu;

/// <summary>
/// NVIDIA cards on NVIDIA's own kernel driver, proprietary or open: found, named, and without a
/// single sensor.
/// </summary>
/// <remarks>
/// <para>
/// The driver registers no hwmon chip and adds no telemetry to the device's directory. Everything
/// it measures - load, clocks, temperature, power, memory, fans, the reasons it throttles - goes
/// through its user-space library NVML (<c>libnvidia-ml.so.1</c>), which ships with the driver and
/// needs no privilege (validation plan, 1.2). Reading it means calling into a native library that
/// is not on the machine this was written on, so it is left for the round that can run it.
/// </para>
/// <para>
/// Until then the card is not passed over in silence. It has no sensors, so it cannot appear in
/// the catalogue, which lists hardware by its sensors; it appears among the source's reader
/// statuses as unavailable with the reason below, and in the source's description, the line the
/// sensor view shows under its list.
/// </para>
/// <para>
/// The NVML reader belongs here: an <see cref="IGpuDriver"/> for the same cards whose sensors ask
/// the library, under the names NvidiaGpu uses on Windows ("GPU Core", "GPU Hot Spot", "GPU
/// Power", "GPU Memory Dedicated", "GPU Memory Total"), and this one stays as what it falls back
/// to when the library cannot be loaded.
/// </para>
/// </remarks>
internal sealed class NvidiaProprietaryGpuDriver : IGpuDriver
{
    /// <inheritdoc />
    public bool Handles(GpuCard card) => card.Driver == "nvidia";

    /// <inheritdoc />
    public string? Discover(GpuCard card, HardwareInfo hardware, DiscoveryContext context) => Reason(hardware.Name);

    /// <summary>Why the card has no sensors.</summary>
    public static string Reason(string cardName) =>
        $"{cardName} runs on NVIDIA's own driver, which publishes temperature, load, power and memory use only through "
        + "its library NVML and not through the kernel. This version of the service does not read NVML yet, so the card "
        + "has no sensors.";
}
