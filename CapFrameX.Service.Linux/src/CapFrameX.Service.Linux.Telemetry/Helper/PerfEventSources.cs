using System.Globalization;
using CapFrameX.Service.Linux.Telemetry.FileSystem;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Helper;

/// <summary>A RAPL domain as perf's "power" PMU offers it, and the sensor it is.</summary>
/// <param name="Package">The package it counts for.</param>
/// <param name="Event">The event: <c>energy-pkg</c>, <c>energy-cores</c>, <c>energy-gpu</c>, <c>energy-ram</c>, <c>energy-psys</c>.</param>
/// <param name="SensorName">The name IntelCpu gives the same register on Windows.</param>
/// <param name="Index">The sensor's index, as the powercap zones of the same domain have it.</param>
internal sealed record RaplEvent(int Package, string Event, string SensorName, int Index)
{
    /// <summary>The helper's value.</summary>
    public HelperValueKey Key => HelperValueKey.Rapl(Package, Event);
}

/// <summary>
/// What perf's PMUs offer on this machine, from the files sysfs shows every user: so the sensors
/// the telemetry helper would read can be listed without asking it.
/// </summary>
/// <remarks>
/// The helper finds its values the same way (<c>native/helper/catalog.c</c>): the events of the PMU
/// named <c>power</c> for RAPL, the <c>-busy</c> events of an <c>i915</c> PMU, the engine ticks of
/// an <c>xe</c> PMU. A value listed here that the helper's catalogue lacks reads <c>null</c>.
/// </remarks>
internal sealed class PerfEventSources
{
    /// <summary>Where the kernel lists perf's PMUs.</summary>
    public const string Root = "/sys/bus/event_source/devices";

    private static readonly (string Event, string Sensor, int Index)[] RaplDomains =
    [
        ("energy-pkg", "CPU Package", 0),
        ("energy-cores", "CPU Cores", 1),
        ("energy-gpu", "CPU Graphics", 2),
        ("energy-ram", "CPU Memory", 3),
        ("energy-psys", "CPU Platform", 4),
    ];

    /// <summary>The engines an xe PMU is asked for: the first of each class on GT 0, as the helper offers them.</summary>
    private static readonly string[] XeEngines = ["rcs0-busy", "bcs0-busy", "vcs0-busy", "vecs0-busy", "ccs0-busy"];

    private readonly ILinuxFileSystem _fileSystem;
    private readonly HashSet<string> _pmus;

    private PerfEventSources(ILinuxFileSystem fileSystem, HashSet<string> pmus, IReadOnlyList<RaplEvent> rapl)
    {
        _fileSystem = fileSystem;
        _pmus = pmus;
        Rapl = rapl;
    }

    /// <summary>The RAPL domains of perf's "power" PMU, by package; empty without the PMU.</summary>
    public IReadOnlyList<RaplEvent> Rapl { get; }

    /// <summary>Lists the PMUs and reads the RAPL events; the GPUs' are read when asked for.</summary>
    public static PerfEventSources Read(ILinuxFileSystem fileSystem)
    {
        var pmus = fileSystem.ListDirectory(Root).ToHashSet(StringComparer.Ordinal);

        return new PerfEventSources(fileSystem, pmus, pmus.Contains("power") ? ReadRapl(fileSystem) : []);
    }

    /// <summary>
    /// The engines of an Intel GPU's PMU and where the helper finds them: the integrated GPU's PMU
    /// is called <c>i915</c>, a graphics card's <c>i915_0000_03_00.0</c> or <c>xe_0000_03_00.0</c>.
    /// </summary>
    /// <param name="address">The GPU's PCI address.</param>
    /// <param name="driver">Its kernel driver, <c>i915</c> or <c>xe</c>.</param>
    /// <param name="integrated">Whether it is the processor's GPU, whose i915 PMU carries no address.</param>
    /// <returns>The source and the names of its busy values, or <c>null</c> when it has no PMU with engines.</returns>
    public (HelperValueSource Source, IReadOnlyList<string> Engines)? GpuEngines(string address, string driver, bool integrated)
    {
        var suffix = address.Replace(':', '_');

        if (driver == "xe" && _pmus.Contains($"xe_{suffix}"))
        {
            var pmu = $"{Root}/xe_{suffix}/events";

            return _fileSystem.Exists($"{pmu}/engine-active-ticks") && _fileSystem.Exists($"{pmu}/engine-total-ticks")
                ? (HelperValueSource.Xe, XeEngines)
                : null;
        }

        if (driver != "i915")
        {
            return null;
        }

        var name = _pmus.Contains($"i915_{suffix}") ? $"i915_{suffix}" : integrated && _pmus.Contains("i915") ? "i915" : null;

        if (name is null)
        {
            return null;
        }

        string[] engines = [.. _fileSystem.ListDirectory($"{Root}/{name}/events")
            .Where(entry => entry.EndsWith("-busy", StringComparison.Ordinal)
                && _fileSystem.ReadTrimmed($"{Root}/{name}/events/{entry}.unit") == "ns")
            .Order(StringComparer.Ordinal)];

        return engines.Length > 0 ? (HelperValueSource.I915, engines) : null;
    }

    private static IReadOnlyList<RaplEvent> ReadRapl(ILinuxFileSystem fileSystem)
    {
        var directory = $"{Root}/power";
        var packages = Numbers.ParseCpuList(fileSystem.ReadTrimmed($"{directory}/cpumask"))
            .Select(cpu => (int)Math.Max(fileSystem.ReadInteger($"/sys/devices/system/cpu/cpu{cpu.ToString(CultureInfo.InvariantCulture)}/topology/physical_package_id") ?? 0, 0))
            .Distinct()
            .ToArray();

        var events = new List<RaplEvent>();

        foreach (var (name, sensor, index) in RaplDomains)
        {
            if (!fileSystem.Exists($"{directory}/events/{name}") || fileSystem.ReadTrimmed($"{directory}/events/{name}.unit") != "Joules")
            {
                continue;
            }

            // The platform's domain is one for the machine, read with the first package.
            foreach (var package in name == "energy-psys" ? packages.Take(1) : packages)
            {
                events.Add(new RaplEvent(package, name, sensor, index));
            }
        }

        return events;
    }
}
