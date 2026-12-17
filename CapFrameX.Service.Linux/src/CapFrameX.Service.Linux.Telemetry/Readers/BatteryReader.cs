using CapFrameX.Service.Linux.Telemetry.FileSystem;
using CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers;

/// <summary>
/// The batteries of a laptop or a handheld, from <c>/sys/class/power_supply</c>.
/// </summary>
/// <remarks>
/// <para>
/// The kernel's power supply class (Documentation/ABI/testing/sysfs-class-power) has one
/// directory per supply with a <c>type</c>; those of type <c>Battery</c> that power the system
/// are read - a mouse's or a headset's battery says <c>scope</c> <c>Device</c> and is passed
/// over. Read are <c>capacity</c> in percent, <c>status</c>, <c>voltage_now</c> in microvolts and
/// the power: <c>power_now</c> in microwatts where the battery reports power, otherwise
/// <c>current_now</c> in microamperes times the voltage.
/// </para>
/// <para>
/// The names are LibreHardwareMonitor's: "Charge Level", "Voltage", and for the power "Discharge
/// Rate" while the battery discharges and "Charge Rate" while it charges. Here both exist all the
/// time and the one that does not apply reads 0, so a capture's column does not change its
/// meaning halfway. On a machine running from its battery the discharge rate is what the whole
/// system draws - the one such reading a laptop or a handheld has.
/// </para>
/// <para>
/// The same battery also shows as a hwmon chip with a voltage and a power under numbers; that
/// chip is taken here, so the battery is listed once.
/// </para>
/// </remarks>
internal sealed class BatteryReader : ITelemetryReader
{
    /// <summary>Where the kernel lists the power supplies.</summary>
    public const string Root = "/sys/class/power_supply";

    /// <inheritdoc />
    public string Name => TelemetryReaders.Battery;

    /// <inheritdoc />
    public void Discover(DiscoveryContext context)
    {
        var fileSystem = context.FileSystem;

        foreach (var supply in fileSystem.ListDirectory(Root).Order(StringComparer.Ordinal))
        {
            var directory = $"{Root}/{supply}";

            if (fileSystem.ReadTrimmed($"{directory}/type") != "Battery"
                || fileSystem.ReadTrimmed($"{directory}/scope") == "Device")
            {
                continue;
            }

            var files = fileSystem.ListDirectory(directory).ToHashSet(StringComparer.Ordinal);
            var model = files.Contains("model_name") ? fileSystem.ReadTrimmed($"{directory}/model_name") : null;

            var hardware = new HardwareInfo(
                $"/battery/{DeviceIdentity.Slug(supply)}",
                string.IsNullOrEmpty(model) ? supply : $"{supply} ({model})",
                HardwareClass.Battery);

            var before = context.Sensors.Count;

            Add(context, hardware, directory, files);

            if (context.Sensors.Count == before)
            {
                continue;
            }

            context.Report(Name, hardware.Name, hardware.Id);

            // The hwmon chip of the same supply: its device is this directory.
            foreach (var chip in context.Hwmon.Unclaimed
                .Where(chip => chip.DevicePath.EndsWith($"/power_supply/{supply}", StringComparison.Ordinal))
                .ToArray())
            {
                context.Hwmon.Claim(chip);
            }
        }
    }

    private static void Add(DiscoveryContext context, HardwareInfo hardware, string directory, HashSet<string> files)
    {
        var interval = ReadIntervals.Battery;

        if (files.Contains("capacity"))
        {
            var capacity = $"{directory}/capacity";

            context.Add(LinuxSensor.Create(
                hardware, SensorKind.Level, 0, "Charge Level", pass => (double?)pass.Integer(capacity, interval), interval: interval));
        }

        var voltage = files.Contains("voltage_now") ? $"{directory}/voltage_now" : null;

        if (voltage is not null)
        {
            context.Add(LinuxSensor.Create(
                hardware, SensorKind.Voltage, 0, "Voltage", pass => Numbers.Round(pass.Integer(voltage, interval) / 1_000_000d, 3), interval: interval));
        }

        Func<ReadPass, double?>? power = null;

        if (files.Contains("power_now"))
        {
            var file = $"{directory}/power_now";

            power = pass => pass.Integer(file, interval) / 1_000_000d;
        }
        else if (files.Contains("current_now") && voltage is not null)
        {
            var current = $"{directory}/current_now";

            // Microamperes times microvolts are picowatts.
            power = pass => pass.Integer(current, interval) is { } amperes && pass.Integer(voltage, interval) is { } volts
                ? (double)amperes * volts / 1e12
                : null;
        }

        if (power is null || !files.Contains("status"))
        {
            return;
        }

        var status = $"{directory}/status";

        context.Add(LinuxSensor.Create(hardware, SensorKind.Power, 0, "Discharge Rate", pass => Rate(pass, "Discharging"), interval: interval));
        context.Add(LinuxSensor.Create(hardware, SensorKind.Power, 1, "Charge Rate", pass => Rate(pass, "Charging"), interval: interval));

        // Some batteries report the current with a sign while they discharge; the rate is its size.
        double? Rate(ReadPass pass, string when) =>
            pass.Text(status, interval)?.Trim() is not { } now ? null
            : now == when ? Numbers.Round(Math.Abs(power(pass) ?? double.NaN), 3)
            : 0d;
    }
}
