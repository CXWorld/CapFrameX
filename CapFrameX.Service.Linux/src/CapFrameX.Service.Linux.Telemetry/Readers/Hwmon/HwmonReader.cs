using System.Globalization;
using CapFrameX.Service.Linux.Telemetry.FileSystem;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;

/// <summary>
/// Every hwmon chip the CPU and the GPU reader left: drives, the mainboard's Super-I/O chip and
/// embedded controller, memory modules, batteries, network adapters, coolers.
/// </summary>
/// <remarks>
/// <para>
/// Listed as the kernel shows them: temperatures, fans, voltages, currents and power, each under
/// the label its driver gives it and otherwise under its channel ("Temperature #3", "Fan #2").
/// The chips of the mainboard come last and, where the board tables know how to read them, under
/// the names of the Windows service (<see cref="MainboardSensors"/>).
/// </para>
/// <para>
/// None of these sensors serves a well-known metric and none is logged by default, as the Windows
/// source leaves the mainboard out of its defaults: a label is a driver's word and not a name this
/// source vouches for.
/// </para>
/// <para>
/// A channel of the others is offered when its file exists. Whether it is connected to anything is
/// not asked: an unused fan header reads 0 and an unused input reads whatever it floats at, exactly
/// as in <c>sensors</c>.
/// </para>
/// </remarks>
internal sealed class HwmonReader : ITelemetryReader
{
    /// <inheritdoc />
    public string Name => TelemetryReaders.Hwmon;

    /// <inheritdoc />
    public void Discover(DiscoveryContext context)
    {
        var taken = new Dictionary<string, int>(StringComparer.Ordinal);
        var chips = 0;
        var mainboard = MainboardSensors.Find(context);

        foreach (var chip in context.Hwmon.Unclaimed.Where(chip => !mainboard.Has(chip)).ToArray())
        {
            var hardware = Hardware(chip, null);
            var before = context.Sensors.Count;

            AddChannels(context, hardware, chip);

            if (context.Sensors.Count > before)
            {
                context.Hwmon.Claim(chip);
                chips++;
            }
        }

        foreach (var chip in mainboard.AddSensors(Hardware))
        {
            context.Hwmon.Claim(chip);
            chips++;
        }

        if (chips > 0)
        {
            context.Report(Name, chips == 1 ? "1 hwmon chip" : $"{chips.ToString(CultureInfo.InvariantCulture)} hwmon chips");
        }

        HardwareInfo Hardware(HwmonChip chip, string? name)
        {
            var (hardwareClass, segment) = HwmonClassifier.Classify(chip.Name);
            var id = $"/{segment}/{Key(chip, segment)}";

            // Two devices the path cannot tell apart: a running number in the order of the paths.
            taken[id] = taken.GetValueOrDefault(id) + 1;

            if (taken[id] > 1)
            {
                id = $"{id}-{taken[id].ToString(CultureInfo.InvariantCulture)}";
            }

            return new HardwareInfo(id, name ?? DisplayName(context.FileSystem, chip, hardwareClass), hardwareClass);
        }
    }

    /// <summary>
    /// The chip's part of the hardware id: its name and the place of its device, without saying
    /// anything twice (<c>/nvme/0000-04-00.0</c>, <c>/motherboard/nct6799-nct6775.656</c>,
    /// <c>/battery/bat0</c>).
    /// </summary>
    private static string Key(HwmonChip chip, string segment)
    {
        var name = DeviceIdentity.Slug(chip.Name);
        var token = DeviceIdentity.Token(chip.DevicePath);

        if (token.Length == 0)
        {
            return name.Length == 0 ? "chip" : name;
        }

        return name.Length == 0 || name == segment || token.StartsWith(name, StringComparison.Ordinal)
            ? token
            : $"{name}-{token}";
    }

    private static string DisplayName(ILinuxFileSystem fileSystem, HwmonChip chip, HardwareClass hardwareClass)
    {
        // A drive says what it is: the NVMe controller and the SCSI disk both have a "model".
        if (hardwareClass == HardwareClass.Storage
            && fileSystem.ReadTrimmed($"{chip.Directory}/device/model") is { Length: > 0 } model)
        {
            return model;
        }

        return chip.Name;
    }

    private static void AddChannels(DiscoveryContext context, HardwareInfo hardware, HwmonChip chip)
    {
        foreach (var channel in chip.Channels)
        {
            var number = channel.Number.ToString(CultureInfo.InvariantCulture);

            (SensorKind Kind, string Attribute, double Divisor, string Name)? reading = channel.Type switch
            {
                "temp" when channel.Has("input") => (SensorKind.Temperature, "input", 1000d, $"Temperature #{number}"),
                "fan" when channel.Has("input") => (SensorKind.Fan, "input", 1d, $"Fan #{number}"),
                "in" when channel.Has("input") => (SensorKind.Voltage, "input", 1000d, $"Voltage #{number}"),
                "curr" when channel.Has("input") => (SensorKind.Current, "input", 1000d, $"Current #{number}"),
                "power" when channel.Has("input") => (SensorKind.Power, "input", 1_000_000d, $"Power #{number}"),
                "power" when channel.Has("average") => (SensorKind.Power, "average", 1_000_000d, $"Power #{number}"),
                _ => null,
            };

            if (reading is not { } found)
            {
                continue;
            }

            var file = chip.File(channel, found.Attribute);
            var divisor = found.Divisor;

            // These are the chips on slow buses and behind firmware, and the drives: read at most
            // once per interval, whatever interval the sensors are asked at.
            var interval = ReadIntervals.ForChip(hardware.Class, chip.Name);

            context.Add(LinuxSensor.Create(
                hardware,
                found.Kind,
                channel.Number,
                channel.Label ?? found.Name,
                pass => Numbers.Scale(pass.Integer(file, interval), divisor),
                wellKnown: false,
                interval: interval));
        }
    }
}
