using System.Globalization;
using CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu;

/// <summary>
/// Radeon graphics cards and integrated graphics on the <c>amdgpu</c> driver.
/// </summary>
/// <remarks>
/// <para>
/// From the device's directory (Documentation/gpu/amdgpu/driver-misc.rst, thermal.rst):
/// <c>gpu_busy_percent</c> and <c>mem_busy_percent</c>, the load of the GPU and of its memory
/// controller, and <c>mem_info_vram_used</c>, <c>mem_info_vram_total</c> and
/// <c>mem_info_gtt_used</c> in bytes - the video memory in use and installed, and the system
/// memory the GPU maps, which is what Windows calls shared GPU memory.
/// </para>
/// <para>
/// From its hwmon chip: <c>temp1</c> "edge", the die's temperature, and on newer cards
/// <c>temp2</c> "junction" and <c>temp3</c> "mem", the hot spot and the memory;
/// <c>freq1</c> "sclk" and <c>freq2</c> "mclk", the core and memory clocks in hertz;
/// <c>fan1_input</c> and <c>pwm1</c>; <c>in0</c> "vddgfx", the core voltage; and
/// <c>power1_average</c> or, on the cards whose firmware only reports the momentary value,
/// <c>power1_input</c>.
/// </para>
/// <para>
/// The names are AmdGpu's: "GPU Core", "GPU Hot Spot", "GPU Memory", "GPU Fan", "GPU Memory
/// Dedicated". The power is "GPU Power" - the driver documents it as the power of the chip, on an
/// APU including the processor - and not "GPU TBP": the board's power as Adrenalin shows it has
/// no file. CapFrameX 1.x logs a Radeon's board power by default and not its chip power, so here
/// no power of a Radeon is logged until the user chooses it.
/// </para>
/// <para>
/// Two things only a real card can show. Older kernels wake a graphics card that sleeps (the
/// second GPU of a laptop) for every read of its hwmon files; newer ones answer with an error
/// instead, which reads as no value here. And reading the power makes the driver ask the card's
/// firmware, which is suspected of costing a frame now and then at high polling rates (validation
/// plan, T3). Neither is measured. Both cost nothing while nobody asks for these sensors.
/// </para>
/// </remarks>
internal sealed class AmdGpuDriver : IGpuDriver
{
    /// <inheritdoc />
    public bool Handles(GpuCard card) => card.Driver == "amdgpu";

    /// <inheritdoc />
    public string? Discover(GpuCard card, HardwareInfo hardware, DiscoveryContext context)
    {
        var device = card.DevicePath;
        var chip = card.Hwmon.FirstOrDefault(found => found.Name == "amdgpu") ?? card.Hwmon.FirstOrDefault();

        if (card.Has("gpu_busy_percent"))
        {
            context.Add(GpuSensors.Percent(hardware, $"{device}/gpu_busy_percent", 0, "GPU Core"));
        }

        if (card.Has("mem_busy_percent"))
        {
            context.Add(GpuSensors.Percent(hardware, $"{device}/mem_busy_percent", 1, "GPU Memory Controller"));
        }

        if (chip is not null)
        {
            AddTemperatures(context, hardware, chip);
            AddClocks(context, hardware, chip);
            AddPower(context, hardware, chip);
            GpuSensors.AddFans(context, hardware, chip);
            GpuSensors.AddFanControl(context, hardware, chip);
            AddVoltages(context, hardware, chip);
        }

        if (card.Has("mem_info_vram_used"))
        {
            context.Add(GpuSensors.Bytes(hardware, $"{device}/mem_info_vram_used", 0, "GPU Memory Dedicated"));
        }

        if (card.Has("mem_info_vram_total"))
        {
            context.Add(GpuSensors.Bytes(hardware, $"{device}/mem_info_vram_total", 1, "GPU Memory Total"));
        }

        if (card.Has("mem_info_gtt_used"))
        {
            context.Add(GpuSensors.Bytes(hardware, $"{device}/mem_info_gtt_used", 3, "GPU Memory Shared"));
        }

        return null;
    }

    private static void AddTemperatures(DiscoveryContext context, HardwareInfo hardware, HwmonChip chip)
    {
        foreach (var channel in chip.OfType("temp").Where(channel => channel.Has("input")))
        {
            // The indices are AmdGpu's: core, memory, hot spot.
            var sensor = (channel.Label, channel.Number) switch
            {
                ("edge", _) or (null, 1) => GpuSensors.Temperature(hardware, chip, channel, 0, "GPU Core"),
                ("mem", _) => GpuSensors.Temperature(hardware, chip, channel, 1, "GPU Memory"),
                ("junction", _) => GpuSensors.Temperature(hardware, chip, channel, 2, "GPU Hot Spot"),
                _ => GpuSensors.Temperature(hardware, chip, channel, 10 + channel.Number, Fallback(channel, "GPU Temperature"), wellKnown: false),
            };

            context.Add(sensor);
        }
    }

    private static void AddClocks(DiscoveryContext context, HardwareInfo hardware, HwmonChip chip)
    {
        foreach (var channel in chip.OfType("freq").Where(channel => channel.Has("input")))
        {
            var file = chip.File(channel, "input");

            (int Index, string Name, bool WellKnown) clock = (channel.Label, channel.Number) switch
            {
                ("sclk", _) or (null, 1) => (0, "GPU Core", true),
                ("mclk", _) or (null, 2) => (1, "GPU Memory", true),
                _ => (10 + channel.Number, Fallback(channel, "GPU Clock"), false),
            };

            context.Add(LinuxSensor.Create(
                hardware,
                SensorKind.Clock,
                clock.Index,
                clock.Name,
                pass => Numbers.Scale(pass.Integer(file), 1_000_000d),
                wellKnown: clock.WellKnown));
        }
    }

    private static void AddPower(DiscoveryContext context, HardwareInfo hardware, HwmonChip chip)
    {
        foreach (var channel in chip.OfType("power"))
        {
            // The mean over the driver's own window where the card has one; it is what the tools
            // people compare with show.
            var attribute = channel.Has("average") ? "average" : channel.Has("input") ? "input" : null;

            if (attribute is null)
            {
                continue;
            }

            context.Add(channel.Number == 1
                ? GpuSensors.Power(hardware, chip, channel, attribute, 0, "GPU Power")
                : GpuSensors.Power(hardware, chip, channel, attribute, 10 + channel.Number, Fallback(channel, "GPU Power"), wellKnown: false));
        }
    }

    private static void AddVoltages(DiscoveryContext context, HardwareInfo hardware, HwmonChip chip)
    {
        foreach (var channel in chip.OfType("in").Where(channel => channel.Has("input")))
        {
            context.Add((channel.Label, channel.Number) switch
            {
                ("vddgfx", _) or (null, 0) => GpuSensors.Voltage(hardware, chip, channel, 0, "GPU Core"),

                // "vddnb" on an APU, the rail it shares with the processor: under the driver's word.
                _ => GpuSensors.Voltage(hardware, chip, channel, 10 + channel.Number, Fallback(channel, "GPU Voltage"), wellKnown: false),
            });
        }
    }

    private static string Fallback(HwmonChannel channel, string what) =>
        channel.Label ?? $"{what} #{channel.Number.ToString(CultureInfo.InvariantCulture)}";
}
