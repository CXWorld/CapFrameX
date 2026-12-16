using System.Globalization;
using CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu;

/// <summary>
/// Intel graphics on the <c>i915</c> and the <c>xe</c> driver.
/// </summary>
/// <remarks>
/// <para>
/// <b>Clock.</b> The frequency the GPU actually runs at, in megahertz:
/// <c>cardN/gt/gt0/rps_act_freq_mhz</c> on i915 (and <c>cardN/gt_act_freq_mhz</c> on kernels
/// before the per-GT directories), <c>device/tile0/gt0/freq0/act_freq</c> on xe
/// (Documentation/ABI/testing/sysfs-driver-intel-i915, sysfs-driver-intel-xe-...). It reads 0
/// while the GPU sleeps. For an integrated GPU this is the only reading the kernel has: no
/// temperature of its own, no fan, and its power is the processor's "uncore" RAPL domain, which
/// the CPU lists as "CPU Graphics".
/// </para>
/// <para>
/// <b>hwmon</b> exists for graphics cards only (Documentation/ABI/testing/sysfs-driver-intel-i915-hwmon,
/// sysfs-driver-intel-xe-hwmon). Neither driver has a power reading; both have energy counters in
/// microjoules, which are turned into power as the RAPL counters are. xe labels its channels:
/// "card" is the whole board and reads "GPU TBP", "pkg" is the GPU's package and reads "GPU TDP",
/// the names IntelGclGpu gives the same two; the package and the memory temperature read "GPU
/// Core" and "GPU Memory". i915 has one unlabelled counter, the package's, hence "GPU TDP".
/// </para>
/// <para>
/// <b>Not available</b> through files: the load. Both drivers report engine activity through
/// performance counters and through per-process <c>fdinfo</c>, neither of which this reader uses,
/// so an Intel GPU has no "GPU Core" load here. Nor video memory in use.
/// </para>
/// <para>
/// Which of these attributes a given card and kernel has is taken from the kernel's ABI documents
/// as remembered, and the channel numbers differ between the two drivers and their versions. So
/// the labels decide, and a channel with a label this reader does not know is listed under that
/// label. None of it was read from a real Arc card: the mapping of "card" to board power in
/// particular rests on the driver's wording.
/// </para>
/// </remarks>
internal sealed class IntelGpuDriver : IGpuDriver
{
    /// <inheritdoc />
    public bool Handles(GpuCard card) => card.Driver is "i915" or "xe";

    /// <inheritdoc />
    public string? Discover(GpuCard card, HardwareInfo hardware, DiscoveryContext context)
    {
        var before = context.Sensors.Count;

        // The device-wide chip; i915 registers one more per GT ("i915_gt0"), with that GT's energy.
        var chip = card.Hwmon.FirstOrDefault(found => found.Name is "i915" or "xe")
            ?? card.Hwmon.FirstOrDefault(found => !found.Name.Contains("_gt", StringComparison.Ordinal));

        if (chip is not null)
        {
            AddTemperatures(context, hardware, chip);
        }

        AddClock(context, hardware, card);

        if (chip is not null)
        {
            AddPower(context, hardware, chip);
            GpuSensors.AddFans(context, hardware, chip);
            AddVoltage(context, hardware, chip);
        }

        return context.Sensors.Count > before
            ? null
            : $"{hardware.Name} has no sensors here: the {card.Driver} driver publishes none for it as files. "
              + "Its load is only available through performance counters, which this version does not read.";
    }

    private static void AddClock(DiscoveryContext context, HardwareInfo hardware, GpuCard card)
    {
        string[] candidates =
        [
            $"{card.CardPath}/gt/gt0/rps_act_freq_mhz",
            $"{card.CardPath}/gt_act_freq_mhz",
            $"{card.DevicePath}/tile0/gt0/freq0/act_freq",
        ];

        if (candidates.FirstOrDefault(context.FileSystem.Exists) is { } file)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Clock, 0, "GPU Core", pass => (double?)pass.Integer(file)));
        }
    }

    private static void AddTemperatures(DiscoveryContext context, HardwareInfo hardware, HwmonChip chip)
    {
        var channels = chip.OfType("temp").Where(channel => channel.Has("input")).ToArray();

        foreach (var channel in channels)
        {
            context.Add(channel.Label switch
            {
                "pkg" => GpuSensors.Temperature(hardware, chip, channel, 0, "GPU Core"),
                null when ReferenceEquals(channel, channels[0]) => GpuSensors.Temperature(hardware, chip, channel, 0, "GPU Core"),
                "vram" or "mem" => GpuSensors.Temperature(hardware, chip, channel, 1, "GPU Memory"),
                _ => GpuSensors.Temperature(hardware, chip, channel, 10 + channel.Number, Fallback(channel, "GPU Temperature"), wellKnown: false),
            });
        }
    }

    private static void AddPower(DiscoveryContext context, HardwareInfo hardware, HwmonChip chip)
    {
        // A power reading, should a driver have one, before the counter of the same domain: the
        // second of two sensors with one id is dropped.
        foreach (var channel in chip.OfType("power"))
        {
            var attribute = channel.Has("input") ? "input" : channel.Has("average") ? "average" : null;

            if (attribute is not null)
            {
                var (index, name) = Domain(chip, channel);

                context.Add(GpuSensors.Power(hardware, chip, channel, attribute, index, name));
            }
        }

        foreach (var channel in chip.OfType("energy").Where(channel => channel.Has("input")))
        {
            var (index, name) = Domain(chip, channel);
            var id = $"{hardware.Id}/power/{index.ToString(CultureInfo.InvariantCulture)}";

            if (context.Has(id))
            {
                continue;
            }

            var sampler = context.Samplers.Energy(id, chip.File(channel, "input"), null);

            context.Add(LinuxSensor.Create(hardware, SensorKind.Power, index, name, sampler.Sample));
        }
    }

    /// <summary>The indices are IntelGclGpu's: 0 the package, 1 the board.</summary>
    private static (int Index, string Name) Domain(HwmonChip chip, HwmonChannel channel) => channel.Label switch
    {
        "card" => (1, "GPU TBP"),
        "pkg" => (0, "GPU TDP"),
        null when chip.Name == "xe" && channel.Number == 1 => (1, "GPU TBP"),
        _ => (0, "GPU TDP"),
    };

    private static void AddVoltage(DiscoveryContext context, HardwareInfo hardware, HwmonChip chip)
    {
        var channels = chip.OfType("in").Where(channel => channel.Has("input")).ToArray();

        foreach (var channel in channels)
        {
            context.Add(ReferenceEquals(channel, channels[0])
                ? GpuSensors.Voltage(hardware, chip, channel, 0, "GPU Core")
                : GpuSensors.Voltage(hardware, chip, channel, 10 + channel.Number, Fallback(channel, "GPU Voltage"), wellKnown: false));
        }
    }

    private static string Fallback(HwmonChannel channel, string what) =>
        channel.Label ?? $"{what} #{channel.Number.ToString(CultureInfo.InvariantCulture)}";
}
