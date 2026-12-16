using System.Text.RegularExpressions;
using CapFrameX.Service.Linux.Telemetry.FileSystem;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Cpu;

/// <summary>One logical CPU as the kernel numbers it.</summary>
/// <param name="Number">The N of <c>cpuN</c>.</param>
/// <param name="Package">The socket it sits in.</param>
/// <param name="CoreId">The id of its core within the package; hyper-threads share it.</param>
/// <param name="CoreType">The type of its core: <c>P</c>, <c>E</c>, <c>LPE</c>, or empty where all cores are alike.</param>
internal sealed record LogicalCpu(int Number, int Package, int CoreId, string CoreType);

/// <summary>One core of a processor.</summary>
/// <param name="Number">Its number within the package, from 1, as the sensor names count.</param>
/// <param name="CoreId">The kernel's id of the core, which the coretemp driver labels its readings with.</param>
/// <param name="CoreType">The type of the core, or empty.</param>
/// <param name="Threads">Its logical CPUs, in the kernel's order.</param>
internal sealed record CpuCore(int Number, int CoreId, string CoreType, IReadOnlyList<int> Threads)
{
    /// <summary>
    /// The core's name as the CPU classes of the Windows source form it: <c>Core #3 P</c>,
    /// <c>Core #9 E</c>, <c>Core #1</c>.
    /// </summary>
    public string Name => CoreType.Length == 0 ? $"Core #{Number}" : $"Core #{Number} {CoreType}";
}

/// <summary>One processor: the hardware its sensors are listed under, and its cores.</summary>
/// <param name="Number">The kernel's package id.</param>
/// <param name="Hardware">The hardware of the catalogue.</param>
/// <param name="Cores">Its cores, in the order of their ids.</param>
internal sealed record CpuPackage(int Number, HardwareInfo Hardware, IReadOnlyList<CpuCore> Cores)
{
    /// <summary>Every logical CPU of the package.</summary>
    public IReadOnlyList<int> LogicalCpus { get; } = [.. Cores.SelectMany(core => core.Threads)];
}

/// <summary>
/// Reads which logical CPU belongs to which core of which package, and which cores of a hybrid
/// processor are of which type.
/// </summary>
/// <remarks>
/// <para>
/// <c>/sys/devices/system/cpu/cpuN/topology/physical_package_id</c> and <c>core_id</c>
/// (Documentation/ABI/stable/sysfs-devices-system-cpu, Documentation/admin-guide/cputopology.rst):
/// logical CPUs with the same pair are the threads of one core. A CPU that is offline has no
/// <c>topology</c> directory and is left out until the hardware is discovered again.
/// </para>
/// <para>
/// The core type comes from the performance monitoring units of a hybrid Intel processor, which
/// the kernel registers once per core type with the CPUs it covers: <c>/sys/devices/cpu_core/cpus</c>
/// for the P-cores and <c>/sys/devices/cpu_atom/cpus</c> for the E-cores (Alder Lake and later,
/// kernel 5.13). Among the E-cores those without a third-level cache are named <c>LPE</c>, the
/// rule the Windows source applies to CPUID leaf 4: the low-power E-cores of Meteor Lake and the
/// E-cores of Lunar Lake sit outside the cache the P-cores share. <c>/sys/devices/cpu_lowpower</c>,
/// which newer kernels register for such cores, counts as <c>LPE</c> directly.
/// </para>
/// <para>
/// Not covered: hybrid AMD processors. The kernel has no file that tells a Zen 5 from a Zen 5c
/// core, so their cores carry no type here, where the Windows source names them <c>P</c> and
/// <c>D</c> from CPUID.
/// </para>
/// </remarks>
internal static partial class CpuTopologyReader
{
    /// <summary>Where the kernel lists its CPUs.</summary>
    public const string Root = "/sys/devices/system/cpu";

    private const string PerformanceCores = "/sys/devices/cpu_core/cpus";
    private const string EfficiencyCores = "/sys/devices/cpu_atom/cpus";
    private const string LowPowerCores = "/sys/devices/cpu_lowpower/cpus";

    /// <summary>The logical CPUs that are online, in the kernel's order; empty when sysfs describes none.</summary>
    public static IReadOnlyList<LogicalCpu> Read(ILinuxFileSystem fileSystem)
    {
        var numbers = fileSystem.ListDirectory(Root)
            .Select(entry => CpuDirectory().Match(entry))
            .Where(match => match.Success)
            .Select(match => int.Parse(match.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture))
            .Order()
            .ToArray();

        var found = new List<(int Number, int Package, int CoreId)>();

        foreach (var number in numbers)
        {
            if (fileSystem.ReadInteger($"{Root}/cpu{number}/topology/core_id") is not { } coreId)
            {
                continue;
            }

            // -1 where the architecture names no package: one package then.
            var package = fileSystem.ReadInteger($"{Root}/cpu{number}/topology/physical_package_id") ?? 0;

            found.Add((number, (int)Math.Max(package, 0), (int)coreId));
        }

        if (found.Count == 0)
        {
            return [];
        }

        var types = CoreTypes(fileSystem);

        return [.. found.Select(cpu => new LogicalCpu(cpu.Number, cpu.Package, cpu.CoreId, types(cpu.Number)))];
    }

    /// <summary>The packages with their cores, numbered from 1 in the order of their ids.</summary>
    public static IReadOnlyList<(int Package, IReadOnlyList<CpuCore> Cores)> Group(IReadOnlyList<LogicalCpu> cpus) =>
        [.. cpus
            .GroupBy(cpu => cpu.Package)
            .OrderBy(package => package.Key)
            .Select(package => (
                package.Key,
                (IReadOnlyList<CpuCore>)[.. package
                    .GroupBy(cpu => cpu.CoreId)
                    .OrderBy(core => core.Key)
                    .Select((core, index) => new CpuCore(
                        index + 1,
                        core.Key,
                        core.OrderBy(cpu => cpu.Number).First().CoreType,
                        [.. core.Select(cpu => cpu.Number).Order()]))]))];

    private static Func<int, string> CoreTypes(ILinuxFileSystem fileSystem)
    {
        var performance = Numbers.ParseCpuList(fileSystem.ReadTrimmed(PerformanceCores)).ToHashSet();
        var efficiency = Numbers.ParseCpuList(fileSystem.ReadTrimmed(EfficiencyCores)).ToHashSet();
        var lowPower = Numbers.ParseCpuList(fileSystem.ReadTrimmed(LowPowerCores)).ToHashSet();

        // Hybrid only with cores of two kinds, as the Windows source decides it: a hybrid processor
        // whose E-cores are switched off has cores that are all alike.
        if (performance.Count == 0 || (efficiency.Count == 0 && lowPower.Count == 0))
        {
            return _ => string.Empty;
        }

        var withoutSharedCache = efficiency.Where(cpu => !HasThirdLevelCache(fileSystem, cpu)).ToHashSet();

        return cpu =>
            performance.Contains(cpu) ? "P"
            : lowPower.Contains(cpu) || withoutSharedCache.Contains(cpu) ? "LPE"
            : efficiency.Contains(cpu) ? "E"
            : string.Empty;
    }

    private static bool HasThirdLevelCache(ILinuxFileSystem fileSystem, int cpu)
    {
        var caches = fileSystem.ListDirectory($"{Root}/cpu{cpu}/cache")
            .Where(entry => CacheDirectory().IsMatch(entry))
            .ToArray();

        // Without the cache directory nothing is known; an E-core is then not renamed on a guess.
        return caches.Length == 0
            || caches.Any(entry => fileSystem.ReadInteger($"{Root}/cpu{cpu}/cache/{entry}/level") == 3);
    }

    [GeneratedRegex(@"^cpu(?<n>\d{1,5})$", RegexOptions.CultureInvariant)]
    private static partial Regex CpuDirectory();

    [GeneratedRegex(@"^index\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex CacheDirectory();
}
