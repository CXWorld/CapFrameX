using System.Globalization;
using CapFrameX.Service.Linux.Telemetry;
using CapFrameX.Service.Linux.Telemetry.Helper;
using CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Tests.Telemetry.Helper;

/// <summary>
/// A telemetry helper that answers from a table, and remembers what it was asked: for the tests of
/// the readers, which need to know what they did with it, not how it is reached.
/// </summary>
internal sealed class FakeTelemetryHelper : ILinuxTelemetryHelper
{
    /// <summary>What a read of a value returns; a value not in here reads <c>null</c>.</summary>
    public Dictionary<HelperValueKey, double?> Values { get; } = [];

    /// <summary>Every value asked for, in order.</summary>
    public List<HelperValueKey> Reads { get; } = [];

    /// <inheritdoc />
    public bool IsInstalled { get; set; } = true;

    /// <inheritdoc />
    public HelperState State { get; set; } = HelperState.Installed;

    /// <inheritdoc />
    public string? Problem { get; set; }

    /// <inheritdoc />
    public uint Access { get; set; } = HelperProtocol.AccessPerf;

    /// <summary>Whether it was disposed.</summary>
    public bool Disposed { get; private set; }

    /// <inheritdoc />
    public double? Read(ReadPass pass, HelperValueKey key)
    {
        Reads.Add(key);

        return Values.TryGetValue(key, out var value) ? value : null;
    }

    /// <summary>Makes it a helper that failed: the state and what the connection said.</summary>
    public FakeTelemetryHelper Failing(string problem)
    {
        State = HelperState.Failed;
        Problem = problem;

        return this;
    }

    /// <inheritdoc />
    public void Dispose() => Disposed = true;
}

/// <summary>What perf's PMUs show under <c>/sys/bus/event_source/devices</c>, as on the test laptop.</summary>
internal static class PerfMachine
{
    private const string Sources = "/sys/bus/event_source/devices";

    /// <summary>A telemetry source over the machine with the helper it is handed.</summary>
    public static LinuxTelemetrySource CreateSource(this LinuxMachine machine, ILinuxTelemetryHelper helper) =>
        new(machine.Files, machine.Time, new AbsentNvmlLoader(), helper: helper);

    /// <summary>A telemetry source over the machine with both helpers it is handed.</summary>
    public static LinuxTelemetrySource CreateSource(this LinuxMachine machine, ILinuxTelemetryHelper helper, ILinuxTelemetryHelper lowLevelHelper) =>
        new(machine.Files, machine.Time, new AbsentNvmlLoader(), helper: helper, lowLevelHelper: lowLevelHelper);

    /// <summary>
    /// Gives every processor block of <c>/proc/cpuinfo</c> the family and model lines a real one has,
    /// which the machine builder leaves out.
    /// </summary>
    public static LinuxMachine CpuModel(this LinuxMachine machine, int family, int model)
    {
        var info = machine.Files.ReadText("/proc/cpuinfo").Text ?? string.Empty;
        var lines = info.Split('\n').SelectMany(line => line.StartsWith("vendor_id", StringComparison.Ordinal)
            ? new[] { line, string.Create(CultureInfo.InvariantCulture, $"cpu family\t: {family}"), string.Create(CultureInfo.InvariantCulture, $"model\t\t: {model}") }
            : new[] { line });

        machine.Files.Write("/proc/cpuinfo", string.Join('\n', lines));

        return machine;
    }

    /// <summary>
    /// perf's "power" PMU with its RAPL events, counting on the first CPU of each package
    /// (arch/x86/events/rapl.c).
    /// </summary>
    public static LinuxMachine PerfPower(this LinuxMachine machine, string cpumask = "0", params string[] events)
    {
        var directory = $"{Sources}/power";

        machine.Attribute($"{directory}/type", "30");
        machine.Attribute($"{directory}/cpumask", cpumask);
        machine.Attribute($"{directory}/format/event", "config:0-7");

        string[] names = events.Length > 0 ? events : ["energy-cores", "energy-pkg", "energy-gpu", "energy-psys"];
        var config = 1;

        foreach (var name in names)
        {
            machine.Attribute($"{directory}/events/{name}", string.Create(CultureInfo.InvariantCulture, $"event=0x{config++:x2}"));
            machine.Attribute($"{directory}/events/{name}.scale", "2.3283064365386962890625e-10");
            machine.Attribute($"{directory}/events/{name}.unit", "Joules");
        }

        return machine;
    }

    /// <summary>
    /// The integrated GPU's i915 PMU, named without an address, with the engines of a UHD 770:
    /// rcs0, bcs0, vcs0, vcs1, vecs0 - and the events beside them that are no busy time.
    /// </summary>
    public static LinuxMachine PerfI915(this LinuxMachine machine, string name = "i915", params string[] engines)
    {
        var directory = $"{Sources}/{name}";

        machine.Attribute($"{directory}/type", "27");
        machine.Attribute($"{directory}/cpumask", "0");

        foreach (var engine in engines.Length > 0 ? engines : ["rcs0", "bcs0", "vcs0", "vcs1", "vecs0"])
        {
            machine.Attribute($"{directory}/events/{engine}-busy", "config=0x0");
            machine.Attribute($"{directory}/events/{engine}-busy.unit", "ns");
            machine.Attribute($"{directory}/events/{engine}-wait", "config=0x1");
            machine.Attribute($"{directory}/events/{engine}-wait.unit", "ns");
        }

        machine.Attribute($"{directory}/events/actual-frequency", "config=0x100000");
        machine.Attribute($"{directory}/events/actual-frequency.unit", "M");
        machine.Attribute($"{directory}/events/rc6-residency", "config=0x100003");
        machine.Attribute($"{directory}/events/rc6-residency.unit", "ns");
        machine.Attribute($"{directory}/events/interrupts", "config=0x100002");

        return machine;
    }

    /// <summary>An xe PMU with the engine ticks of kernel 6.15 and later.</summary>
    public static LinuxMachine PerfXe(this LinuxMachine machine, string address)
    {
        var directory = $"{Sources}/xe_{address.Replace(':', '_')}";

        machine.Attribute($"{directory}/type", "40");
        machine.Attribute($"{directory}/cpumask", "0");
        machine.Attribute($"{directory}/events/engine-active-ticks", "event=0x02");
        machine.Attribute($"{directory}/events/engine-total-ticks", "event=0x03");
        machine.Attribute($"{directory}/events/gt-c6-residency", "event=0x01");
        machine.Attribute($"{directory}/events/gt-c6-residency.unit", "ms");

        return machine;
    }
}
