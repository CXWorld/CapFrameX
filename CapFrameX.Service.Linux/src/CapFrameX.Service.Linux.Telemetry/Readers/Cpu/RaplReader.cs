using System.Globalization;
using System.Text.RegularExpressions;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Telemetry.FileSystem;
using CapFrameX.Service.Linux.Telemetry.Helper;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Cpu;

/// <summary>Where the RAPL powers come from.</summary>
internal enum RaplSource
{
    /// <summary>Nowhere: the reason says why.</summary>
    None,

    /// <summary>The powercap files, which the service may read: it runs as root, or the permission was relaxed.</summary>
    Powercap,

    /// <summary>The telemetry helper, which reads the same counters through perf.</summary>
    Helper,
}

/// <summary>What the RAPL counters of this machine are, and whether and through what they can be read.</summary>
/// <param name="Zones">The powercap zones.</param>
/// <param name="Events">The RAPL events of perf's "power" PMU, which the helper reads.</param>
/// <param name="Source">Where the powers come from.</param>
/// <param name="Availability">Whether the package power can be read, with the reason when it cannot.</param>
internal sealed record RaplProbe(IReadOnlyList<RaplZone> Zones, IReadOnlyList<RaplEvent> Events, RaplSource Source, PlatformAvailability Availability);

/// <summary>
/// The power of the processor's RAPL domains, from the energy counters of the power capping
/// framework or, where the service may not read those, from the telemetry helper.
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
/// <b>AMD.</b> The package zone is AMD's package energy register (0xC001029B), the one the Windows
/// source reads for "CPU Package". The <c>core</c> zone is not the cores' power: the driver reads
/// AMD's core energy register (0xC001029A), which every core has for itself, on one CPU of the
/// package (drivers/powercap/intel_rapl_msr.c), so the zone counts that CPU's core alone. Measured
/// on a Ryzen 7 9800X3D (2026-12-20): the zone read 0.08 W while another core drew 6.4 W and
/// 4.50 W with the first core busy, to the milliwatt what perf's <c>power_core</c> counter of
/// that core read. So an AMD processor's core zone is not offered; the cores' own counters (the
/// Windows source's "Core #1 (SMU)" and on) are perf's <c>power_core</c> PMU, kernel 6.14 and
/// later, and are not read yet. perf's <c>power</c> PMU has <c>energy-pkg</c> alone on AMD, so
/// the helper offers the package and nothing else.
/// </para>
/// <para>
/// The domains carry the names IntelCpu gives the same registers on Windows: "CPU Package", "CPU
/// Cores", "CPU Graphics" (the uncore domain, which on client processors is the integrated GPU),
/// "CPU Memory" and "CPU Platform".
/// </para>
/// <para>
/// <b>Privilege.</b> Since the fix for CVE-2020-8694 (PLATYPUS, kernel 5.10 and the stable
/// kernels of that time) <c>energy_uj</c> is readable by root alone, because power readings this
/// fine leak what other processes compute. The service runs as the user, so on a current kernel it
/// reads these files only where the administrator relaxed their permission. Otherwise the telemetry
/// helper reads the same counters for it, as the events of perf's "power" PMU (<c>energy-pkg</c>,
/// <c>energy-cores</c>, <c>energy-gpu</c>, <c>energy-ram</c>, <c>energy-psys</c>), which it may
/// open with CAP_PERFMON alone, and hands out their averages (Linux service plan, section 5.1). The
/// sensors keep their names and ids whichever of the two they come from; which domains there are
/// is read from sysfs, so listing them asks the helper nothing. Without either the powers are not
/// offered at all, and the source's low-level availability says why.
/// </para>
/// </remarks>
internal sealed partial class RaplReader : ITelemetryReader
{
    /// <summary>Where the kernel lists the power capping zones.</summary>
    public const string Root = "/sys/class/powercap";

    private const string Subject = "CPU package power";

    /// <summary>The index of "CPU Cores", the <c>core</c> zone.</summary>
    private const int CoresIndex = 1;

    /// <inheritdoc />
    public string Name => TelemetryReaders.CpuPower;

    /// <inheritdoc />
    public void Discover(DiscoveryContext context)
    {
        var probe = Probe(context.FileSystem, context.PerfEvents, context.Helper);

        context.LowLevel = probe.Availability;
        context.LowLevelSource = probe.Source;

        if (probe.Availability.IsAvailable)
        {
            context.Report(Name, Subject);
        }
        else
        {
            context.ReportUnavailable(Name, Subject, probe.Availability.Reason ?? "CPU package power cannot be read.");
        }

        if (probe.Source == RaplSource.Powercap)
        {
            AddPowercap(context, probe.Zones);
        }
        else if (probe.Source == RaplSource.Helper)
        {
            AddHelper(context, probe.Events);
        }
    }

    /// <summary>
    /// Finds the zones and tries their counters once - whether a counter may be read is not
    /// something a listing shows - and, where they cannot be read, whether the helper can.
    /// </summary>
    public static RaplProbe Probe(ILinuxFileSystem fileSystem, PerfEventSources perf, ILinuxTelemetryHelper helper)
    {
        var zones = ReadZones(fileSystem);
        var packages = zones.Where(zone => zone.Index == 0).ToArray();
        var events = perf.Rapl;

        if (packages.Any(zone => zone.Access == FileReadStatus.Ok))
        {
            return new RaplProbe(zones, events, RaplSource.Powercap, PlatformAvailability.Available);
        }

        var helperCounts = events.Any(domain => domain.Index == 0);

        if (helperCounts && helper.IsInstalled)
        {
            return new RaplProbe(zones, events, RaplSource.Helper, HelperAvailability(helper));
        }

        if (packages.Length == 0 && !helperCounts)
        {
            return new RaplProbe(zones, events, RaplSource.None, PlatformAvailability.Unavailable(
                $"CPU package power cannot be read: this kernel publishes no RAPL energy counters under {Root}. "
                + "Its intel_rapl driver is not loaded, or does not support this processor."));
        }

        var denied = packages.FirstOrDefault(zone => zone.Access == FileReadStatus.AccessDenied);
        var why = denied is not null
            ? $"the kernel lets only root read the RAPL energy counters ({denied.EnergyFile}), and the service runs as an ordinary user"
            : packages.Length > 0
                ? $"reading the RAPL energy counter {packages[0].EnergyFile} failed"
                : $"this kernel publishes no RAPL energy counters under {Root}";

        if (!helperCounts)
        {
            // The helper could not help either: perf has no package domain on this machine.
            return new RaplProbe(zones, events, RaplSource.None, PlatformAvailability.Unavailable(
                $"CPU package power cannot be read: {why}, and perf's power PMU has no energy-pkg event to read them through."));
        }

        return new RaplProbe(zones, events, RaplSource.None, PlatformAvailability.Unavailable(
            $"{HelperTexts.Needs("CPU package power", helper)}: {why}. Every other sensor works without it."));
    }

    /// <summary>
    /// Whether the helper reads the powers now: available while it answers or was not asked yet,
    /// and otherwise what the last attempt said.
    /// </summary>
    public static PlatformAvailability HelperAvailability(ILinuxTelemetryHelper helper) => helper.State switch
    {
        HelperState.Installed or HelperState.Answering => PlatformAvailability.Available,
        _ => PlatformAvailability.Unavailable(HelperTexts.Needs("CPU package power", helper) + "."),
    };

    private static void AddPowercap(DiscoveryContext context, IReadOnlyList<RaplZone> zones)
    {
        foreach (var zone in zones.Where(zone => zone.Access == FileReadStatus.Ok))
        {
            var hardware = HardwareOf(context, zone.Package);

            // An AMD processor's core zone is the energy of one core (see the remarks).
            if (zone.Index == CoresIndex && IsAmd(hardware))
            {
                continue;
            }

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

    private static void AddHelper(DiscoveryContext context, IReadOnlyList<RaplEvent> events)
    {
        var helper = context.Helper;

        foreach (var domain in events)
        {
            var key = domain.Key;

            context.Add(LinuxSensor.Create(HardwareOf(context, domain.Package), SensorKind.Power, domain.Index, domain.SensorName, pass => helper.Read(pass, key)));
        }
    }

    /// <summary>Whether the processor is AMD's (or Hygon's, which the same driver serves alike): <see cref="CpuIdentity"/> names both <c>amdcpu</c>.</summary>
    private static bool IsAmd(HardwareInfo hardware) => hardware.Id.StartsWith("/amdcpu/", StringComparison.Ordinal);

    private static HardwareInfo HardwareOf(DiscoveryContext context, int package) =>
        context.CpuPackages.FirstOrDefault(found => found.Number == package)?.Hardware
            ?? context.CpuPackages.FirstOrDefault()?.Hardware
            ?? new HardwareInfo($"/genericcpu/{package.ToString(CultureInfo.InvariantCulture)}", "CPU", HardwareClass.Cpu);

    private static List<RaplZone> ReadZones(ILinuxFileSystem fileSystem)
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
                        (sensorName, index) = ("CPU Cores", CoresIndex);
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

        return zones;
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
/// <param name="Range">The value it wraps at.</param>
internal sealed record RaplZone(int Package, string SensorName, int Index, string EnergyFile, FileReadStatus Access, long? Range);
