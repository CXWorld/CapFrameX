using System.Text.RegularExpressions;
using CapFrameX.Service.Contracts.Telemetry;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>
/// What a design says about the PC it was made on. It names a sensor by device, type and sensor ("NVIDIA GeForce RTX
/// 5090/load/GPU Core") and says no more about the device, so its kind and its maker follow from these names.
/// </summary>
/// <remarks>CapFrameX 1.x's rules for it (<c>OverlaySensorSources</c>), in the words of this service.</remarks>
internal static partial class DesignHardware
{
    // LibreHardwareMonitor's types, lower case as 1.x writes them.
    private static readonly string[] Types =
    [
        "voltage", "current", "power", "clock", "temperature", "load", "frequency", "fan", "flow", "control", "level",
        "factor", "data", "smalldata", "throughput", "timespan", "timing", "energy", "noise", "conductivity",
        "humidity", "latency", "datarate",
    ];

    private static readonly (string Kind, string Vendor, string[] Words)[] Makers =
    [
        (SensorHardwareKinds.Gpu, "NVIDIA", ["NVIDIA", "GeForce", "Quadro", "TITAN"]),
        (SensorHardwareKinds.Gpu, "AMD", ["AMD", "Radeon", "ATI"]),
        (SensorHardwareKinds.Gpu, "Intel", ["Intel", "Arc", "Iris", "UHD"]),
        (SensorHardwareKinds.Cpu, "Intel", ["Intel", "Xeon", "Pentium", "Celeron"]),
        (SensorHardwareKinds.Cpu, "AMD", ["AMD", "Ryzen", "Threadripper", "EPYC", "Athlon"]),
    ];

    /// <summary>Reads the three names of a sensor.</summary>
    /// <param name="names">Device, type and sensor, with a slash between them.</param>
    /// <param name="device">The device.</param>
    /// <param name="type">The type of the sensor, in lower case.</param>
    /// <param name="sensor">The sensor, whose name may have a slash of its own: "CPU Package (Tctl/Tdie)".</param>
    public static bool TryRead(string names, out string device, out string type, out string sensor)
    {
        device = type = sensor = string.Empty;

        // The first type ends the device's name.
        if (Types.Select(known => (known, At: names.IndexOf($"/{known}/", StringComparison.Ordinal))).Where(found => found.At > 0).OrderBy(found => found.At).FirstOrDefault()
            is not { known: { } first } place)
        {
            return false;
        }

        device = names[..place.At];
        type = first;
        sensor = names[(place.At + first.Length + 2)..];

        return sensor.Length > 0;
    }

    /// <summary>The hardware's kind and name in the key 1.x gives a device, "device:GpuNvidia/NVIDIA GeForce RTX 5090" escaped.</summary>
    /// <param name="groupKey">The key of a group, which begins with that of its device.</param>
    /// <param name="kind">One of <see cref="SensorHardwareKinds"/>.</param>
    /// <param name="device">The device's name.</param>
    public static bool TryReadDevice(string? groupKey, out string kind, out string device)
    {
        const string prefix = "device:";

        kind = device = string.Empty;

        if (groupKey?.Split('|')[0] is not { } key || !key.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var names = Uri.UnescapeDataString(key[prefix.Length..].Split(":runtime:")[0]);
        var end = names.IndexOf('/');

        if (end <= 0 || end == names.Length - 1)
        {
            return false;
        }

        kind = names[..end] switch
        {
            "Cpu" => SensorHardwareKinds.Cpu,
            "Memory" => SensorHardwareKinds.Memory,
            var type when type.StartsWith("Gpu", StringComparison.Ordinal) => SensorHardwareKinds.Gpu,
            _ => SensorHardwareKinds.Other,
        };
        device = names[(end + 1)..];

        return true;
    }

    /// <summary>
    /// The kind of a device. GPU sensors begin with "GPU", CPU sensors with "CPU" or a core; the device's own name decides
    /// only where they do not say.
    /// </summary>
    /// <param name="device">The device's name.</param>
    /// <param name="sensors">The names of its sensors the design reads.</param>
    public static string KindOf(string device, IReadOnlyCollection<string> sensors)
    {
        if (sensors.Any(name => name.StartsWith("GPU", StringComparison.OrdinalIgnoreCase) || name.StartsWith("D3D", StringComparison.OrdinalIgnoreCase)))
        {
            return SensorHardwareKinds.Gpu;
        }

        if (sensors.Any(name => name.StartsWith("CPU", StringComparison.OrdinalIgnoreCase) || name.StartsWith("CCD", StringComparison.OrdinalIgnoreCase)
            || OverlayBinding.CoreNamed(name) is not null))
        {
            return SensorHardwareKinds.Cpu;
        }

        // Processors first: an APU is "AMD Ryzen 7 8700G w/ Radeon 780M Graphics", and no GPU is called Ryzen or Core.
        return ProcessorName().IsMatch(device) ? SensorHardwareKinds.Cpu
            : GraphicsName().IsMatch(device) ? SensorHardwareKinds.Gpu
            : device.EndsWith("Memory", StringComparison.OrdinalIgnoreCase) ? SensorHardwareKinds.Memory
            : SensorHardwareKinds.Other;
    }

    /// <summary>The maker of a processor or a graphics card; <c>null</c> where its name does not say, and for any other device.</summary>
    /// <param name="kind">What it is.</param>
    /// <param name="device">Its name.</param>
    public static string? VendorOf(string kind, string device) => Makers
        .FirstOrDefault(maker => maker.Kind == kind && maker.Words.Any(word => Regex.IsMatch(device, $@"\b{word}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
        .Vendor;

    [GeneratedRegex(@"\b(?:Ryzen|Threadripper|EPYC|Athlon|Core|Xeon|Pentium|Celeron)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProcessorName();

    [GeneratedRegex(@"\b(?:GeForce|Quadro|TITAN|Radeon|Arc|Iris|UHD|Graphics)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GraphicsName();
}
