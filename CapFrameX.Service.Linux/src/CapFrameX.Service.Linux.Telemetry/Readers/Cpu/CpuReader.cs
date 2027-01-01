using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Telemetry.FileSystem;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Cpu;

/// <summary>
/// The processors: their loads and their clocks, under the names the Windows source gives them.
/// </summary>
/// <remarks>
/// <para>
/// <b>Load</b> from <c>/proc/stat</c> (<see cref="ProcStatSampler"/>): "CPU Total" over the
/// package, "CPU Max" for its busiest logical CPU, and one reading per logical CPU, named
/// <c>Core #3 P Thread #2</c> where a core has several threads and <c>Core #9 E</c> where it has
/// one - LibreHardwareMonitor's names, which the shared mapping reads the core type and number
/// from.
/// </para>
/// <para>
/// <b>Clocks</b> from <c>/sys/devices/system/cpu/cpuN/cpufreq/scaling_cur_freq</c>, in kilohertz
/// (Documentation/admin-guide/pm/cpufreq.rst): one per core - the higher of its threads' - and
/// "CPU Max" for the highest of the package. Where the cores are of several types, each type has one
/// too ("CPU P Max", "CPU E Max", "CPU LPE Max"), which is what a design's P-core and E-core clock
/// are bound to. What the file holds depends on the kernel: on x86 it
/// has been the frequency measured from the APERF and MPERF counters at the last tick, elsewhere
/// and with other configurations the frequency the governor last asked for. Either way it is not
/// the clock the Windows source reads from the processor's own registers, and it can lag or repeat
/// on a CPU that sleeps: an idle core reads its lowest frequency. Measured on one machine (Core
/// i5-12600HX, intel_pstate, kernel 7.2, 2026-12-17): a busy P-core read 3800 MHz where its
/// APERF and MPERF registers times the frequency of its time stamp counter gave 3804 MHz. A busy
/// E-core read 3100 MHz where the same arithmetic gave 2234 MHz; the kernel scales an E-core's
/// counters by its own factor, and which of the two is the E-core's real clock was not settled.
/// </para>
/// <para>
/// The package power and the temperatures have readers of their own, <see cref="RaplReader"/>
/// and <see cref="CpuHwmonReader"/>, which add to the processors this one found.
/// </para>
/// </remarks>
internal sealed class CpuReader : ITelemetryReader
{
    /// <summary>The index of the first clock over a type of core: behind every core's, whose number is its index.</summary>
    private const int FirstTypeIndex = 1000;

    /// <summary>The types of core that have a clock of their own, in the order of Windows.</summary>
    private static readonly string[] CoreTypes = ["P", "E", "LPE"];

    /// <inheritdoc />
    public string Name => TelemetryReaders.Cpu;

    /// <inheritdoc />
    public void Discover(DiscoveryContext context)
    {
        var fileSystem = context.FileSystem;
        var hasTimes = fileSystem.Exists(ProcStatSampler.Path);
        var logical = CpuTopologyReader.Read(fileSystem);

        if (logical.Count == 0 && hasTimes)
        {
            // No topology in sysfs: every logical CPU counts as a core of one package.
            logical = [.. ProcStatSampler.ListCpus(fileSystem.ReadText(ProcStatSampler.Path).Text)
                .Select(cpu => new LogicalCpu(cpu, 0, cpu, string.Empty))];
        }

        if (logical.Count == 0)
        {
            context.ReportUnavailable(
                Name,
                "Processor",
                $"Neither {ProcStatSampler.Path} nor {CpuTopologyReader.Root} describes a processor on this machine.");

            return;
        }

        var identity = CpuIdentity.Read(fileSystem);

        foreach (var (number, cores) in CpuTopologyReader.Group(logical))
        {
            var hardware = new HardwareInfo($"/{identity.Segment}/{number}", identity.NameOf(number), HardwareClass.Cpu);
            var package = new CpuPackage(number, hardware, cores);

            context.CpuPackages.Add(package);

            if (hasTimes)
            {
                AddLoads(context, package);
            }

            AddClocks(context, package);
            context.Report(Name, hardware.Name, hardware.Id);
        }
    }

    private static void AddLoads(DiscoveryContext context, CpuPackage package)
    {
        var sampler = context.Samplers.ProcStat;
        var hardware = package.Hardware;
        var all = package.LogicalCpus;

        context.Add(LinuxSensor.Create(hardware, SensorKind.Load, 0, "CPU Total", pass => sampler.Sample(pass)?.Total(all)));
        context.Add(LinuxSensor.Create(hardware, SensorKind.Load, 1, "CPU Max", pass => sampler.Sample(pass)?.Max(all)));

        foreach (var core in package.Cores)
        {
            for (var index = 0; index < core.Threads.Count; index++)
            {
                var cpu = core.Threads[index];
                var threaded = core.Threads.Count > 1;

                // The kernel's CPU number in the id: it is what the user sees in every other tool,
                // and it does not move while the firmware's settings stay.
                context.Add(LinuxSensor.Create(
                    hardware,
                    SensorKind.Load,
                    2 + cpu,
                    threaded ? $"{core.Name} Thread #{index + 1}" : core.Name,
                    pass => sampler.Sample(pass)?.Load(cpu),
                    new CpuTopology(core.CoreType, core.Number, threaded ? index + 1 : null)));
            }
        }
    }

    private static void AddClocks(DiscoveryContext context, CpuPackage package)
    {
        var fileSystem = context.FileSystem;
        var hardware = package.Hardware;

        var cores = package.Cores
            .Select(core => (Core: core, Files: (IReadOnlyList<string>)[.. core.Threads.Select(FrequencyFile).Where(fileSystem.Exists)]))
            .Where(core => core.Files.Count > 0)
            .ToArray();

        if (cores.Length == 0)
        {
            // No cpufreq driver: a virtual machine, or frequency scaling switched off.
            return;
        }

        IReadOnlyList<string> all = [.. cores.SelectMany(core => core.Files)];

        context.Add(LinuxSensor.Create(hardware, SensorKind.Clock, 0, "CPU Max", pass => HighestMegahertz(pass, all)));

        foreach (var (core, files) in cores)
        {
            context.Add(LinuxSensor.Create(
                hardware,
                SensorKind.Clock,
                core.Number,
                core.Name,
                pass => HighestMegahertz(pass, files),
                new CpuTopology(core.CoreType, core.Number)));
        }

        // As the library has them on Windows, and like there only where there is more than one type.
        if (cores.Select(core => core.Core.CoreType).Distinct(StringComparer.Ordinal).Count() > 1)
        {
            for (var type = 0; type < CoreTypes.Length; type++)
            {
                IReadOnlyList<string> files = [.. cores.Where(core => core.Core.CoreType == CoreTypes[type]).SelectMany(core => core.Files)];

                if (files.Count > 0)
                {
                    context.Add(LinuxSensor.Create(
                        hardware, SensorKind.Clock, FirstTypeIndex + type, $"CPU {CoreTypes[type]} Max", pass => HighestMegahertz(pass, files)));
                }
            }
        }
    }

    private static string FrequencyFile(int cpu) => $"{CpuTopologyReader.Root}/cpu{cpu}/cpufreq/scaling_cur_freq";

    private static double? HighestMegahertz(ReadPass pass, IReadOnlyList<string> files) =>
        Numbers.Max(files.Select(file => Numbers.Scale(pass.Integer(file), 1000d)));
}
