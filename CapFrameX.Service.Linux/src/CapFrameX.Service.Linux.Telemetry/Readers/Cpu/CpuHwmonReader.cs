using System.Globalization;
using System.Text.RegularExpressions;
using CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Cpu;

/// <summary>
/// The processor's temperatures, from the hwmon driver of its vendor, under the names of the
/// Windows source.
/// </summary>
/// <remarks>
/// <para>
/// <b>coretemp</b> (Intel, Documentation/hwmon/coretemp.rst): one platform device per package with
/// the labels <c>Package id N</c> and <c>Core M</c>, M being the kernel's core id. The package
/// reads "CPU Package", a core the name of its load and clock (<c>Core #3 P</c>), and with more
/// than one core there are "Core Max" and "Core Average" over them, as IntelCpu has them.
/// </para>
/// <para>
/// <b>k10temp</b> (AMD, Documentation/hwmon/k10temp.rst): <c>Tctl</c> is the control temperature,
/// <c>Tdie</c> exists only on the processors that report Tctl with an offset (the first
/// Threadrippers and Ryzen X models; the driver has the table), and <c>TccdN</c> are the core
/// complex dies. Without an offset the two are one value, which Amd17Cpu calls "CPU Package
/// (Tctl/Tdie)"; with one it shows "CPU (Tctl)" and "CPU (Tdie)". So the presence of <c>Tdie</c>
/// decides the names here, since the driver made the same decision from the same table. The dies
/// read "CCDn (Tdie)", and with more than one there are "CCDs Max (Tdie)" and "CCDs Average
/// (Tdie)". A processor before Zen has one unlabelled reading, "CPU Cores" as in Amd10Cpu.
/// </para>
/// <para>
/// <b>zenpower</b> (out of tree, in place of k10temp): it shows <c>Tdie</c> and <c>Tctl</c> on
/// every processor, so their presence says nothing about an offset. <c>Tdie</c> is the die's
/// temperature either way and is listed as "CPU Package (Tctl/Tdie)", <c>Tctl</c> as "CPU (Tctl)".
/// That is an assumption from the driver's source as remembered, not checked against a machine,
/// and on a processor with an offset the first name is not the one Windows shows. Its voltages,
/// currents and powers of the two SVI2 rails are listed with the processor as well.
/// </para>
/// <para>
/// With several packages the coretemp chips are matched by their package label and the AMD chips
/// in the order of their PCI addresses, which is the order of the nodes; that order is assumed, a
/// machine with two sockets was not at hand.
/// </para>
/// <para>
/// A reader of its own, after the one for the package power, so a processor's sensors are listed
/// as LibreHardwareMonitor orders them: load, clock, power, temperature, voltage.
/// </para>
/// </remarks>
internal sealed partial class CpuHwmonReader : ITelemetryReader
{
    // Readings computed from several channels sit above every channel number a driver uses.
    private const int HighestIndex = 1000;
    private const int AverageIndex = 1001;

    // The RAPL domains take the power indices 0 to 4.
    private const int FirstRailPowerIndex = 10;

    /// <inheritdoc />
    public string Name => TelemetryReaders.Cpu;

    /// <summary>Adds the temperatures of every processor whose hwmon chip is found, and takes those chips.</summary>
    public void Discover(DiscoveryContext context)
    {
        var packages = context.CpuPackages;

        if (packages.Count == 0)
        {
            return;
        }

        var amdChips = 0;

        foreach (var chip in context.Hwmon.Unclaimed.ToArray())
        {
            if (chip.Name == "coretemp")
            {
                if (IntelPackage(chip, packages) is { } package)
                {
                    context.Hwmon.Claim(chip);
                    AddCoretemp(context, package, chip);
                }
            }
            else if (chip.Name is "k10temp" or "zenpower")
            {
                var ordinal = amdChips++;

                if (ordinal < packages.Count)
                {
                    context.Hwmon.Claim(chip);
                    AddAmd(context, packages[ordinal], chip);
                }
            }
        }
    }

    private static CpuPackage? IntelPackage(HwmonChip chip, IReadOnlyList<CpuPackage> packages)
    {
        foreach (var channel in chip.OfType("temp"))
        {
            if (channel.Label is { } label
                && PackageLabel().Match(label) is { Success: true } match
                && int.TryParse(match.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                && packages.FirstOrDefault(package => package.Number == number) is { } named)
            {
                return named;
            }
        }

        return packages.Count == 1 ? packages[0] : null;
    }

    private static void AddCoretemp(DiscoveryContext context, CpuPackage package, HwmonChip chip)
    {
        var hardware = package.Hardware;
        var cores = new List<string>();

        foreach (var channel in chip.OfType("temp").Where(channel => channel.Has("input")))
        {
            var file = chip.File(channel, "input");
            var label = channel.Label ?? string.Empty;
            string name;
            var wellKnown = true;

            if (PackageLabel().IsMatch(label))
            {
                name = "CPU Package";
            }
            else if (CoreLabel().Match(label) is { Success: true } match
                && int.TryParse(match.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var coreId))
            {
                name = package.Cores.FirstOrDefault(core => core.CoreId == coreId)?.Name ?? label;
                cores.Add(file);
            }
            else
            {
                name = label.Length > 0 ? label : $"Temperature #{channel.Number.ToString(CultureInfo.InvariantCulture)}";
                wellKnown = false;
            }

            context.Add(LinuxSensor.Create(hardware, SensorKind.Temperature, channel.Number, name, pass => Degrees(pass, file), wellKnown: wellKnown, interval: ReadIntervals.CpuTemperature));
        }

        if (cores.Count > 1)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Temperature, HighestIndex, "Core Max", pass => Highest(pass, cores), interval: ReadIntervals.CpuTemperature));
            context.Add(LinuxSensor.Create(hardware, SensorKind.Temperature, AverageIndex, "Core Average", pass => Mean(pass, cores), interval: ReadIntervals.CpuTemperature));
        }
    }

    private static void AddAmd(DiscoveryContext context, CpuPackage package, HwmonChip chip)
    {
        var hardware = package.Hardware;
        var temperatures = chip.OfType("temp").Where(channel => channel.Has("input")).ToArray();
        var always = chip.Name == "zenpower";
        var hasDie = temperatures.Any(channel => channel.Label == "Tdie");
        var dies = new List<string>();

        foreach (var channel in temperatures)
        {
            var file = chip.File(channel, "input");
            var wellKnown = true;
            string name;

            switch (channel.Label)
            {
                case "Tctl":
                    name = always || hasDie ? "CPU (Tctl)" : "CPU Package (Tctl/Tdie)";
                    break;
                case "Tdie":
                    name = always ? "CPU Package (Tctl/Tdie)" : "CPU (Tdie)";
                    break;
                case { } label when DieLabel().Match(label) is { Success: true } match:
                    name = $"CCD{match.Groups["n"].Value} (Tdie)";
                    dies.Add(file);
                    break;
                case null when channel.Number == 1:
                    name = "CPU Cores";
                    break;
                default:
                    name = channel.Label ?? $"Temperature #{channel.Number.ToString(CultureInfo.InvariantCulture)}";
                    wellKnown = false;
                    break;
            }

            context.Add(LinuxSensor.Create(hardware, SensorKind.Temperature, channel.Number, name, pass => Degrees(pass, file), wellKnown: wellKnown, interval: ReadIntervals.CpuTemperature));
        }

        if (dies.Count > 1)
        {
            context.Add(LinuxSensor.Create(hardware, SensorKind.Temperature, HighestIndex, "CCDs Max (Tdie)", pass => Highest(pass, dies), interval: ReadIntervals.CpuTemperature));
            context.Add(LinuxSensor.Create(hardware, SensorKind.Temperature, AverageIndex, "CCDs Average (Tdie)", pass => Mean(pass, dies), interval: ReadIntervals.CpuTemperature));
        }

        AddRails(context, hardware, chip, "in", SensorKind.Voltage, 1000d, 0, "Voltage");
        AddRails(context, hardware, chip, "curr", SensorKind.Current, 1000d, 0, "Current");
        AddRails(context, hardware, chip, "power", SensorKind.Power, 1_000_000d, FirstRailPowerIndex, "Power");
    }

    /// <summary>
    /// zenpower's readings of the two SVI2 voltage rails. The voltages take the names of Amd17Cpu;
    /// the currents and powers have no counterpart there and take the same pair of names.
    /// </summary>
    private static void AddRails(
        DiscoveryContext context,
        HardwareInfo hardware,
        HwmonChip chip,
        string type,
        SensorKind kind,
        double divisor,
        int firstIndex,
        string fallback)
    {
        foreach (var channel in chip.OfType(type).Where(channel => channel.Has("input")))
        {
            var file = chip.File(channel, "input");

            var name = channel.Label switch
            {
                "SVI2_Core" or "SVI2_C_Core" or "SVI2_P_Core" => "CPU Core (SVI2 TFN)",
                "SVI2_SoC" or "SVI2_C_SoC" or "SVI2_P_SoC" => "CPU SoC (SVI2 TFN)",
                { } label => label,
                null => $"{fallback} #{channel.Number.ToString(CultureInfo.InvariantCulture)}",
            };

            // Never by the rules of a name: a rail's power is not the package's.
            context.Add(LinuxSensor.Create(
                hardware,
                kind,
                firstIndex + channel.Number,
                name,
                pass => Numbers.Scale(pass.Integer(file), divisor),
                wellKnown: false));
        }
    }

    private static double? Degrees(ReadPass pass, string file) =>
        Numbers.Scale(pass.Integer(file, ReadIntervals.CpuTemperature), 1000d);

    private static double? Highest(ReadPass pass, IReadOnlyList<string> files) =>
        Numbers.Max(files.Select(file => Degrees(pass, file)));

    private static double? Mean(ReadPass pass, IReadOnlyList<string> files) =>
        Numbers.Round(Numbers.Average(files.Select(file => Degrees(pass, file))), 1);

    [GeneratedRegex(@"^Package id (?<n>\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex PackageLabel();

    [GeneratedRegex(@"^Core (?<n>\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex CoreLabel();

    [GeneratedRegex(@"^Tccd(?<n>\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex DieLabel();
}
