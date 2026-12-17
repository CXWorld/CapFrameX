using System.Globalization;
using CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu;

/// <summary>
/// NVIDIA cards on NVIDIA's own kernel driver, proprietary or open, read through NVML.
/// </summary>
/// <remarks>
/// <para>
/// The driver registers no hwmon chip and adds no telemetry to the device's directory; what it
/// measures goes through its user-space library (<see cref="INvmlLibrary"/>). The card is still
/// found as every other, under <c>/sys/class/drm</c>, and NVML is asked for the card at its PCI
/// address, so two cards stay two devices and keep their ids.
/// </para>
/// <para>
/// The names are NvidiaGpu's on Windows: "GPU Core" for temperature, load and clock, "GPU Memory
/// Controller" and "GPU Video Engine" for the other loads, "GPU Power", "GPU Memory" for the
/// memory clock and the share of memory in use, "GPU Power Limit" and "GPU Thermal Limit" for the
/// reasons the clocks are held down - 1 while one applies. Memory in use is "GPU Memory
/// Dedicated" and its size "GPU Memory Total", as for an AMD card here: the names the shared
/// report reads. A fan is its duty in percent; NVML has no speed in revolutions that every
/// driver branch answers.
/// </para>
/// <para>
/// Discovering the hardware loads the library and asks an awake card what it supports. A sleeping
/// card is left asleep and offered with the usual readings (<see cref="NvidiaCapabilities.Usual"/>),
/// which have no value until something wakes it; a later discovery then lists what it really has.
/// Not read: PCIe throughput, which takes NVML 20 ms per direction to measure, the hot spot and
/// the memory junction temperature, which NVML does not report for this card, and what a single
/// process uses.
/// </para>
/// <para>
/// A machine without the library - the open-source <c>nouveau</c> driver has its own reader, so
/// this is a broken installation - gets the reason instead of sensors.
/// </para>
/// </remarks>
internal sealed class NvidiaGpuDriver : IGpuDriver
{
    /// <inheritdoc />
    public bool Handles(GpuCard card) => card.Driver == "nvidia";

    /// <inheritdoc />
    public string? Discover(GpuCard card, HardwareInfo hardware, DiscoveryContext context)
    {
        if (context.Nvidia.Load(out var failure) is null)
        {
            return MissingLibrary(hardware.Name, failure);
        }

        var nvidia = context.Nvidia.Card(card.Address);

        nvidia.Bind(card.DevicePath);

        // Connects and asks what the card supports if it is awake anyway; never wakes it.
        if (nvidia.State(context.NewPass()) == NvidiaCardState.Failed)
        {
            return $"{hardware.Name} has no sensors here: {nvidia.Failure}";
        }

        var has = nvidia.Capabilities ?? NvidiaCapabilities.Usual;

        if (has.Temperature)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Temperature, 0, "GPU Core", nvidia.Temperature));
        }

        if (has.Utilization)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Load, 0, "GPU Core", nvidia.CoreLoad));
            context.Add(LinuxSensor.Create(hardware, SensorKind.Load, 1, "GPU Memory Controller", nvidia.MemoryControllerLoad));
        }

        if (has.VideoEngine)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Load, 2, "GPU Video Engine", nvidia.VideoEngineLoad));
        }

        if (has.Memory)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Load, 3, "GPU Memory", pass =>
                nvidia.Memory(pass) is { Total: > 0 } memory ? Numbers.Round(memory.Used * 100d / memory.Total, 1) : null));
        }

        if (has.CoreClock)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Clock, 0, "GPU Core", pass => nvidia.Clock(pass, NvmlClock.Graphics)));
        }

        if (has.MemoryClock)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Clock, 1, "GPU Memory", pass => nvidia.Clock(pass, NvmlClock.Memory)));
        }

        if (has.Power)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Power, 0, "GPU Power", nvidia.Power));
        }

        for (var fan = 0; fan < has.Fans; fan++)
        {
            var number = (uint)fan;

            context.Add(LinuxSensor.Create(
                hardware,
                SensorKind.Control,
                fan,
                fan == 0 ? "GPU Fan" : $"GPU Fan #{(fan + 1).ToString(CultureInfo.InvariantCulture)}",
                pass => nvidia.FanSpeed(pass, number)));
        }

        if (has.Memory)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Data, 0, "GPU Memory Dedicated", pass => Gigabytes(nvidia.Memory(pass)?.Used)));
            context.Add(LinuxSensor.Create(hardware, SensorKind.Data, 1, "GPU Memory Total", pass => Gigabytes(nvidia.Memory(pass)?.Total)));
            context.Add(LinuxSensor.Create(hardware, SensorKind.Data, 2, "GPU Memory Free", pass => Gigabytes(nvidia.Memory(pass)?.Free)));
        }

        if (has.ClockReasons)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Factor, 0, "GPU Power Limit", pass => nvidia.Limit(pass, NvmlClockReasons.Power)));
            context.Add(LinuxSensor.Create(hardware, SensorKind.Factor, 1, "GPU Thermal Limit", pass => nvidia.Limit(pass, NvmlClockReasons.Thermal)));
        }

        return null;
    }

    /// <summary>Why a card on NVIDIA's driver has no sensors when its library cannot be loaded.</summary>
    public static string MissingLibrary(string cardName, string? failure) =>
        $"{cardName} runs on NVIDIA's own driver, which publishes temperature, load, power and memory use only through "
        + $"its library NVML and not through the kernel, and that library cannot be used here: {failure ?? "it is not installed"}. "
        + "So the card has no sensors.";

    private static double? Gigabytes(ulong? bytes) => bytes is { } value ? Numbers.Round(value / Numbers.BytesPerGigabyte, 3) : null;
}
