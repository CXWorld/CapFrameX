using System.Globalization;
using CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu;

/// <summary>
/// What one kernel driver publishes about its graphics cards, and under which names.
/// </summary>
/// <remarks>
/// Every graphics driver has its own files; nothing about a GPU is standardised beyond the hwmon
/// layout. So the GPU reader finds the cards and hands each to the driver reader that knows its
/// kernel driver. A reader that takes its values from somewhere else than the kernel - NVML for
/// NVIDIA's proprietary driver - is one more implementation of this: it gets the card, adds
/// sensors whose read functions ask its library, and the rest of the source does not change.
/// </remarks>
internal interface IGpuDriver
{
    /// <summary>Whether this reader knows the card's driver.</summary>
    bool Handles(GpuCard card);

    /// <summary>Adds the card's sensors.</summary>
    /// <returns>Why the card has no sensors, phrased for a user, when the reader knows; otherwise <c>null</c>.</returns>
    string? Discover(GpuCard card, HardwareInfo hardware, DiscoveryContext context);
}

/// <summary>The hwmon readings the graphics drivers have in common.</summary>
internal static class GpuSensors
{
    /// <summary>A temperature in millidegrees.</summary>
    public static LinuxSensor Temperature(HardwareInfo hardware, HwmonChip chip, HwmonChannel channel, int index, string name, bool wellKnown = true)
    {
        var file = chip.File(channel, "input");

        return LinuxSensor.Create(hardware, SensorKind.Temperature, index, name, pass => Numbers.Scale(pass.Integer(file), 1000d), wellKnown: wellKnown);
    }

    /// <summary>
    /// The fans in revolutions per minute: "GPU Fan" as on Windows, and "GPU Fan #2" onwards where a
    /// card reports its fans one by one.
    /// </summary>
    public static void AddFans(DiscoveryContext context, HardwareInfo hardware, HwmonChip chip)
    {
        foreach (var channel in chip.OfType("fan").Where(channel => channel.Has("input")))
        {
            var file = chip.File(channel, "input");

            context.Add(LinuxSensor.Create(
                hardware,
                SensorKind.Fan,
                channel.Number - 1,
                channel.Number == 1 ? "GPU Fan" : $"GPU Fan #{channel.Number.ToString(CultureInfo.InvariantCulture)}",
                pass => (double?)pass.Integer(file)));
        }
    }

    /// <summary>The fan's duty cycle: <c>pwm1</c> runs from 0 to 255, the catalogue's control from 0 to 100 %.</summary>
    public static void AddFanControl(DiscoveryContext context, HardwareInfo hardware, HwmonChip chip)
    {
        if (chip.OfType("pwm").FirstOrDefault(channel => channel.Number == 1 && channel.Has(string.Empty)) is not { } channel)
        {
            return;
        }

        var file = chip.File(channel, string.Empty);

        context.Add(LinuxSensor.Create(
            hardware,
            SensorKind.Control,
            0,
            "GPU Fan",
            pass => Numbers.Round(pass.Integer(file) * 100d / 255d, 1)));
    }

    /// <summary>A voltage in millivolts.</summary>
    public static LinuxSensor Voltage(HardwareInfo hardware, HwmonChip chip, HwmonChannel channel, int index, string name, bool wellKnown = true)
    {
        var file = chip.File(channel, "input");

        return LinuxSensor.Create(hardware, SensorKind.Voltage, index, name, pass => Numbers.Scale(pass.Integer(file), 1000d), wellKnown: wellKnown);
    }

    /// <summary>A power in microwatts, from the attribute named.</summary>
    public static LinuxSensor Power(HardwareInfo hardware, HwmonChip chip, HwmonChannel channel, string attribute, int index, string name, bool wellKnown = true)
    {
        var file = chip.File(channel, attribute);

        return LinuxSensor.Create(hardware, SensorKind.Power, index, name, pass => Numbers.Scale(pass.Integer(file), 1_000_000d), wellKnown: wellKnown);
    }

    /// <summary>A file of the device's directory that holds a number of bytes, in GB.</summary>
    public static LinuxSensor Bytes(HardwareInfo hardware, string file, int index, string name) =>
        LinuxSensor.Create(hardware, SensorKind.Data, index, name, pass => Numbers.Round(pass.Integer(file) / Numbers.BytesPerGigabyte, 3));

    /// <summary>A file of the device's directory that holds a share in percent.</summary>
    public static LinuxSensor Percent(HardwareInfo hardware, string file, int index, string name) =>
        LinuxSensor.Create(hardware, SensorKind.Load, index, name, pass => (double?)pass.Integer(file));
}
