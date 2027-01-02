using System.Globalization;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Telemetry.Helper;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Cpu;

/// <summary>
/// What an Intel processor's model-specific registers say, read by the low-level telemetry helper:
/// the core voltage and each core's VID, the bus clock, the ring clock and the performance limit
/// reasons, under the names the Windows source (IntelCpu, IntelPerfLimitReasons) gives them.
/// </summary>
/// <remarks>
/// <para>
/// The kernel has no file for the core voltage or the limit reasons (validation plan, T5), and the
/// registers need <c>CAP_SYS_RAWIO</c>; the ring clock has a file, but only root may read it. So
/// the low-level helper (<c>capframex-telemetry-helper-lowlevel</c>, plan 5.1, stage 2) reads them,
/// at most once a second: a register read is an interrupt to the core it is read on, which wakes
/// it. The sensors say so in their <c>MinInterval</c>. Listing them asks the helper nothing; which
/// ones there are follows from the processor's family and model and from sysfs, as the helper's
/// own table does.
/// </para>
/// <para>
/// <b>Names and ids.</b> "CPU Core" (voltage 0) and each core's VID under the core's name (voltage
/// <i>n</i>), the eleven limit reasons (factor 0 to 10, only on the models IntelPerfLimitReasons
/// lists), as on Windows. The two clocks cannot have the Windows indices, because this source's "CPU
/// Max" clock already sits at 0, where Windows has "Bus Speed": "Bus Speed" takes the index after
/// the cores, which Windows gives "CPU Max", and "Uncore Ring Clock" the one after it, where Windows
/// has it on a processor without effective clocks.
/// </para>
/// <para>
/// Not covered: Intel's server processors, whose limit reasons have another layout and whose ring
/// clock the kernel reports per die. AMD processors have <see cref="AmdRegisterReader"/>.
/// </para>
/// </remarks>
internal sealed class IntelRegisterReader : ITelemetryReader
{
    /// <summary>The kernel's directory of the ring clock, one entry per package and die.</summary>
    public const string UncoreFrequency = "/sys/devices/system/cpu/intel_uncore_frequency";

    private const string Subject = "Processor registers";

    /// <summary>The status bits of MSR_CORE_PERF_LIMIT_REASONS (0x64F) in the order of the Windows reader's sensors, with the helper's names.</summary>
    private static readonly (string Value, string Sensor)[] LimitReasons =
    [
        ("limit-prochot", "CPU PROCHOT Limit"),
        ("limit-thermal", "CPU Thermal Limit"),
        ("limit-residency-state", "CPU Residency State Limit"),
        ("limit-average-thermal", "CPU Average Thermal Limit"),
        ("limit-vr-thermal", "CPU VR Thermal Limit"),
        ("limit-vr-current", "CPU VR Current Limit"),
        ("limit-electrical", "CPU Electrical Limit"),
        ("limit-pl1", "CPU PL1 Limit"),
        ("limit-pl2", "CPU PL2 Limit"),
        ("limit-max-turbo", "CPU Max Turbo Limit"),
        ("limit-turbo-attenuation", "CPU Turbo Attenuation Limit"),
    ];

    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(HelperProtocol.RegisterIntervalMs);

    /// <inheritdoc />
    public string Name => TelemetryReaders.CpuRegisters;

    /// <inheritdoc />
    public void Discover(DiscoveryContext context)
    {
        var identity = CpuIdentity.Read(context.FileSystem);

        if (identity.Segment != "intelcpu" || identity.Family is not (6 or 0x12))
        {
            return;
        }

        var helper = context.LowLevelHelper;

        foreach (var package in context.CpuPackages)
        {
            if (!helper.IsInstalled)
            {
                context.ReportUnavailable(
                    Name,
                    Subject,
                    "The core voltages, the bus and ring clocks and the performance limit reasons need the low-level telemetry helper "
                    + $"({HelperTexts.LowLevelName}), which is not installed.",
                    package.Hardware.Id);

                continue;
            }

            Add(context, helper, package, identity);

            if (helper.State == HelperState.Failed)
            {
                context.ReportUnavailable(Name, Subject, $"The low-level telemetry helper ({HelperTexts.LowLevelName}) did not answer: {helper.Problem}", package.Hardware.Id);
            }
            else
            {
                context.Report(Name, Subject, package.Hardware.Id);
            }
        }
    }

    /// <summary>
    /// Whether MSR_CORE_PERF_LIMIT_REASONS has the layout of the 6th generation Core: the models
    /// IntelPerfLimitReasons.IsSupported lists on Windows, and the helper's table (registers.c).
    /// </summary>
    public static bool HasLimitReasons(int? family, int? model) => family switch
    {
        0x12 => true,
        6 => model is
            0x4E or 0x5E or 0x8E or 0x9E or 0x66 or 0x7D or 0x7E or 0xA5 or 0xA6 or 0x8C or 0x8D or 0xA7
            or 0x97 or 0x9A or 0xB7 or 0xBA or 0xD7 or 0xAA or 0xAC or 0xB5 or 0xC5 or 0xC6 or 0xBD or 0xCC or 0xD5,
        _ => false,
    };

    private static void Add(DiscoveryContext context, ILinuxTelemetryHelper helper, CpuPackage package, CpuIdentity identity)
    {
        var hardware = package.Hardware;
        var number = package.Number;

        context.Add(Sensor(SensorKind.Voltage, 0, "CPU Core", Key("core-voltage")));

        foreach (var core in package.Cores)
        {
            context.Add(Sensor(
                SensorKind.Voltage,
                core.Number,
                core.Name,
                new HelperValueKey(HelperValueSource.Register, string.Empty, number, core.Threads[0], "core-vid"),
                new CpuTopology(core.CoreType, core.Number)));
        }

        var afterCores = package.Cores.Count + 1;

        context.Add(Sensor(SensorKind.Clock, afterCores, "Bus Speed", Key("bus-clock")));

        if (context.FileSystem.Exists($"{UncoreFrequency}/package_{number.ToString("00", CultureInfo.InvariantCulture)}_die_00"))
        {
            context.Add(Sensor(SensorKind.Clock, afterCores + 1, "Uncore Ring Clock", new HelperValueKey(HelperValueSource.Kernel, string.Empty, number, -1, "uncore-clock")));
        }

        if (HasLimitReasons(identity.Family, identity.Model))
        {
            for (var index = 0; index < LimitReasons.Length; index++)
            {
                context.Add(Sensor(SensorKind.Factor, index, LimitReasons[index].Sensor, Key(LimitReasons[index].Value)));
            }
        }

        HelperValueKey Key(string name) => new(HelperValueSource.Register, string.Empty, number, -1, name);

        LinuxSensor Sensor(SensorKind kind, int index, string name, HelperValueKey key, CpuTopology? topology = null) =>
            LinuxSensor.Create(hardware, kind, index, name, pass => helper.Read(pass, key), topology, interval: Interval);
    }
}
