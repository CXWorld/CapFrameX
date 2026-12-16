using System.Globalization;
using System.Text.RegularExpressions;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Telemetry.FileSystem;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Cpu;

/// <summary>
/// The power of the processor's RAPL domains, from the energy counters of the power capping
/// framework.
/// </summary>
/// <remarks>
/// <para>
/// <c>/sys/class/powercap</c> holds one zone per package, <c>intel-rapl:N</c>, with a
/// <c>name</c> (<c>package-0</c>), an <c>energy_uj</c> counter in microjoules and its range
/// <c>max_energy_range_uj</c>, and the package's subzones <c>intel-rapl:N:M</c> named
/// <c>core</c>, <c>uncore</c> and <c>dram</c>; a platform domain <c>psys</c> is a zone of its own
/// (Documentation/power/powercap/powercap.rst). The same driver serves AMD processors from Zen
/// on, with <c>package-0</c> and <c>core</c>. The zones <c>intel-rapl-mmio:N</c> are the same
/// package counters through another interface and are left out, or every power would be listed
/// twice.
/// </para>
/// <para>
/// The domains carry the names IntelCpu gives the same registers on Windows: "CPU Package", "CPU
/// Cores", "CPU Graphics" (the uncore domain, which on client processors is the integrated GPU),
/// "CPU Memory" and "CPU Platform".
/// </para>
/// <para>
/// <b>Privilege.</b> Since the fix for CVE-2020-8694 (PLATYPUS, kernel 5.10 and the stable
/// kernels of that time) <c>energy_uj</c> is readable by root alone, because power readings this
/// fine leak what other processes compute. The service runs as the user, so on a current kernel
/// the counters cannot be read; the powers are then not offered at all, and the source's low-level
/// availability says why. They are offered when the read works - the service runs as root, or the
/// administrator relaxed the permission - and then low-level access counts as available. The
/// privileged helper that is to read them for an ordinary user (Linux service plan, section 5)
/// does not exist yet.
/// </para>
/// </remarks>
internal sealed partial class RaplReader : ITelemetryReader
{
    /// <summary>Where the kernel lists the power capping zones.</summary>
    public const string Root = "/sys/class/powercap";

    private const string Subject = "CPU package power";

    /// <inheritdoc />
    public string Name => TelemetryReaders.CpuPower;

    /// <inheritdoc />
    public void Discover(DiscoveryContext context)
    {
        var (zones, availability) = Probe(context.FileSystem);

        context.LowLevel = availability;

        if (availability.IsAvailable)
        {
            context.Report(Name, Subject);
        }
        else
        {
            context.ReportUnavailable(Name, Subject, availability.Reason ?? "CPU package power cannot be read.");
        }

        foreach (var zone in zones.Where(zone => zone.Access == FileReadStatus.Ok))
        {
            var hardware = context.CpuPackages.FirstOrDefault(package => package.Number == zone.Package)?.Hardware
                ?? context.CpuPackages.FirstOrDefault()?.Hardware
                ?? new HardwareInfo($"/genericcpu/{zone.Package.ToString(CultureInfo.InvariantCulture)}", "CPU", HardwareClass.Cpu);

            var id = $"{hardware.Id}/power/{zone.Index.ToString(CultureInfo.InvariantCulture)}";

            // A package of several dies has a zone per die and one id for them: the first stays,
            // and the counter kept for that id must not be pointed at the second.
            if (context.Has(id))
            {
                continue;
            }

            var sampler = context.Samplers.Energy(id, zone.EnergyFile, zone.Range);

            context.Add(LinuxSensor.Create(hardware, SensorKind.Power, zone.Index, zone.SensorName, sampler.Sample));
        }
    }

    /// <summary>
    /// Finds the zones and tries their counters once: whether a counter may be read is not
    /// something a listing shows.
    /// </summary>
    /// <returns>The zones, and whether the package power can be read - with the reason when it cannot.</returns>
    public static (IReadOnlyList<RaplZone> Zones, PlatformAvailability Availability) Probe(ILinuxFileSystem fileSystem)
    {
        var entries = fileSystem.ListDirectory(Root)
            .Select(entry => ZoneDirectory().Match(entry))
            .Where(match => match.Success)
            .Select(match => (
                Entry: match.Value,
                Zone: int.Parse(match.Groups["zone"].Value, CultureInfo.InvariantCulture),
                Sub: match.Groups["sub"].Success ? int.Parse(match.Groups["sub"].Value, CultureInfo.InvariantCulture) : (int?)null))
            .OrderBy(entry => entry.Zone)
            .ThenBy(entry => entry.Sub ?? -1)
            .ToArray();

        var zones = new List<RaplZone>();
        var packages = new Dictionary<int, int>();

        foreach (var (entry, zone, sub) in entries)
        {
            var path = $"{Root}/{entry}";

            if (fileSystem.ReadTrimmed($"{path}/name") is not { } name)
            {
                continue;
            }

            int package;
            string sensorName;
            int index;

            if (sub is null && PackageName().Match(name) is { Success: true } match)
            {
                package = int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture);
                packages[zone] = package;
                (sensorName, index) = ("CPU Package", 0);
            }
            else if (sub is null && name == "psys")
            {
                package = packages.Count > 0 ? packages.Values.Min() : 0;
                (sensorName, index) = ("CPU Platform", 4);
            }
            else if (sub is not null && packages.TryGetValue(zone, out package))
            {
                switch (name)
                {
                    case "core":
                        (sensorName, index) = ("CPU Cores", 1);
                        break;
                    case "uncore":
                        (sensorName, index) = ("CPU Graphics", 2);
                        break;
                    case "dram":
                        (sensorName, index) = ("CPU Memory", 3);
                        break;
                    default:
                        continue;
                }
            }
            else
            {
                continue;
            }

            var energy = $"{path}/energy_uj";
            var access = fileSystem.ReadText(energy).Status;

            zones.Add(new RaplZone(
                package,
                sensorName,
                index,
                energy,
                access,
                access == FileReadStatus.Ok ? fileSystem.ReadInteger($"{path}/max_energy_range_uj") : null));
        }

        return (zones, Availability(zones));
    }

    private static PlatformAvailability Availability(IReadOnlyList<RaplZone> zones)
    {
        var packages = zones.Where(zone => zone.Index == 0).ToArray();

        if (packages.Length == 0)
        {
            return PlatformAvailability.Unavailable(
                $"CPU package power cannot be read: this kernel publishes no RAPL energy counters under {Root}. "
                + "Its intel_rapl driver is not loaded, or does not support this processor.");
        }

        if (packages.Any(zone => zone.Access == FileReadStatus.Ok))
        {
            return PlatformAvailability.Available;
        }

        var denied = packages.FirstOrDefault(zone => zone.Access == FileReadStatus.AccessDenied);

        return denied is not null
            ? PlatformAvailability.Unavailable(
                $"CPU package power cannot be read: the kernel lets only root read the RAPL energy counters ({denied.EnergyFile}), "
                + "and the service runs as an ordinary user. The privileged helper that will read them is not part of this "
                + "version; every other sensor works without it.")
            : PlatformAvailability.Unavailable(
                $"CPU package power cannot be read: reading the RAPL energy counter {packages[0].EnergyFile} failed.");
    }

    [GeneratedRegex(@"^intel-rapl:(?<zone>\d{1,4})(?::(?<sub>\d{1,4}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex ZoneDirectory();

    [GeneratedRegex(@"^package-(?<n>\d{1,4})", RegexOptions.CultureInvariant)]
    private static partial Regex PackageName();
}

/// <summary>One RAPL domain.</summary>
/// <param name="Package">The package it belongs to.</param>
/// <param name="SensorName">The name of its power sensor.</param>
/// <param name="Index">The number of its power sensor; 0 is the package itself.</param>
/// <param name="EnergyFile">Its energy counter.</param>
/// <param name="Access">Whether the counter could be read when it was tried.</param>
/// <param name="Range">The value the counter wraps at.</param>
internal sealed record RaplZone(int Package, string SensorName, int Index, string EnergyFile, FileReadStatus Access, long? Range);
