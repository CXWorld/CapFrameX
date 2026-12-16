using System.Globalization;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu;

/// <summary>
/// A graphics card on any other driver: whatever its hwmon chip has, under the usual names.
/// </summary>
/// <remarks>
/// This is <c>nouveau</c> for NVIDIA cards and <c>radeon</c> for old AMD ones, which register a
/// hwmon chip with a temperature and, depending on the card, a fan, a voltage and a power
/// (Documentation/gpu/nouveau... and the drivers' sources, as remembered - not checked on a card).
/// The first temperature is taken to be the GPU's and reads "GPU Core"; the first voltage and the
/// first power likewise. A card without a chip has nothing to read.
/// </remarks>
internal sealed class GenericGpuDriver : IGpuDriver
{
    /// <inheritdoc />
    public bool Handles(GpuCard card) => true;

    /// <inheritdoc />
    public string? Discover(GpuCard card, HardwareInfo hardware, DiscoveryContext context)
    {
        if (card.Hwmon.FirstOrDefault() is not { } chip)
        {
            return card.Driver.Length == 0
                ? $"{hardware.Name} has no sensors here: no kernel driver is bound to it."
                : $"{hardware.Name} has no sensors here: its driver ({card.Driver}) publishes none through the kernel.";
        }

        var temperatures = chip.OfType("temp").Where(channel => channel.Has("input")).ToArray();

        foreach (var channel in temperatures)
        {
            context.Add(ReferenceEquals(channel, temperatures[0])
                ? GpuSensors.Temperature(hardware, chip, channel, 0, "GPU Core")
                : GpuSensors.Temperature(
                    hardware,
                    chip,
                    channel,
                    10 + channel.Number,
                    channel.Label ?? $"GPU Temperature #{channel.Number.ToString(CultureInfo.InvariantCulture)}",
                    wellKnown: false));
        }

        if (chip.OfType("power").FirstOrDefault(channel => channel.Has("input") || channel.Has("average")) is { } power)
        {
            context.Add(GpuSensors.Power(hardware, chip, power, power.Has("input") ? "input" : "average", 0, "GPU Power"));
        }

        GpuSensors.AddFans(context, hardware, chip);
        GpuSensors.AddFanControl(context, hardware, chip);

        if (chip.OfType("in").FirstOrDefault(channel => channel.Has("input")) is { } voltage)
        {
            context.Add(GpuSensors.Voltage(hardware, chip, voltage, 0, "GPU Core"));
        }

        return null;
    }
}
