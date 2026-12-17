using System.Globalization;
using System.Text;
using CapFrameX.Service.Linux.Telemetry;
using CapFrameX.Service.Linux.Telemetry.FileSystem;
using CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>A clock the tests move by hand, for the readings that are energy over time.</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow() => _now;

    public override long GetTimestamp() => _now.UtcTicks;

    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>One core of a simulated processor.</summary>
/// <param name="CoreId">The kernel's core id.</param>
/// <param name="Cpus">The numbers of its logical CPUs.</param>
/// <param name="SharesThirdLevelCache">Whether it is on the third-level cache; the low-power E-cores are not.</param>
internal sealed record SimulatedCore(int CoreId, int[] Cpus, bool SharesThirdLevelCache = true);

/// <summary>
/// Builds what a Linux machine shows under <c>/proc</c> and <c>/sys</c>, with the layout and the
/// link texts of a real one.
/// </summary>
/// <remarks>
/// <para>
/// The kernel keeps every device once, under <c>/sys/devices</c>, and reaches it from
/// <c>/sys/class</c> through relative links; a hwmon chip links back to its device. The builder
/// writes exactly that, because finding a device behind a number is half of what the telemetry
/// source does.
/// </para>
/// <para>
/// The numbers the kernel hands out - <c>hwmonN</c>, <c>cardN</c> - are taken from the sequences
/// given to the constructor, so a test can build the same machine twice as two boots number it.
/// </para>
/// </remarks>
internal sealed class LinuxMachine
{
    private readonly Queue<int> _hwmonNumbers;
    private readonly Queue<int> _cardNumbers;
    private int _nextHwmon;
    private int _nextCard;

    public LinuxMachine(IEnumerable<int>? hwmonNumbers = null, IEnumerable<int>? cardNumbers = null)
    {
        _hwmonNumbers = new Queue<int>(hwmonNumbers ?? []);
        _cardNumbers = new Queue<int>(cardNumbers ?? []);
    }

    /// <summary>The machine's files.</summary>
    public InMemoryLinuxFileSystem Files { get; } = new();

    /// <summary>The machine's clock.</summary>
    public ManualTimeProvider Time { get; } = new();

    /// <summary>A telemetry source over this machine.</summary>
    public LinuxTelemetrySource CreateSource() => new(Files, Time);

    /// <summary>A telemetry source over this machine that loads the NVML it is handed.</summary>
    public LinuxTelemetrySource CreateSource(INvmlLoader nvml) => new(Files, Time, nvml);

    /// <summary>A telemetry source over this machine that loads the NVML and the NVAPI it is handed.</summary>
    public LinuxTelemetrySource CreateSource(INvmlLoader nvml, INvapiLoader nvapi) => new(Files, Time, nvml, nvapi);

    /// <summary>Writes a kernel attribute: one value and a line break.</summary>
    public LinuxMachine Attribute(string path, string value)
    {
        Files.Write(path, value.EndsWith('\n') ? value : value + "\n");

        return this;
    }

    /// <summary>Writes a file of several lines, ended as Linux ends them whatever this source file is saved with.</summary>
    public LinuxMachine Text(string path, params string[] lines)
    {
        Files.Write(path, string.Join('\n', lines) + "\n");

        return this;
    }

    /// <summary>The kernel's release, <c>/proc/sys/kernel/osrelease</c>.</summary>
    public LinuxMachine Kernel(string release) => Attribute("/proc/sys/kernel/osrelease", release);

    /// <summary>
    /// A processor: <c>/proc/cpuinfo</c>, the topology and the frequency of every logical CPU, and
    /// CPU times to start from.
    /// </summary>
    public LinuxMachine Processor(string vendor, string model, IReadOnlyList<SimulatedCore> cores, int package = 0, bool frequencies = true, bool caches = false)
    {
        var info = new StringBuilder(Files.ReadText("/proc/cpuinfo").Text ?? string.Empty);

        foreach (var (core, cpu) in cores.SelectMany(core => core.Cpus.Select(cpu => (core, cpu))).OrderBy(item => item.cpu))
        {
            info.Append(CultureInfo.InvariantCulture, $"processor\t: {cpu}\n");
            info.Append(CultureInfo.InvariantCulture, $"vendor_id\t: {vendor}\n");
            info.Append(CultureInfo.InvariantCulture, $"model name\t: {model}\n");
            info.Append(CultureInfo.InvariantCulture, $"physical id\t: {package}\n");
            info.Append(CultureInfo.InvariantCulture, $"core id\t\t: {core.CoreId}\n");
            info.Append("flags\t\t: fpu vme de pse tsc msr pae mce\n\n");

            var directory = $"/sys/devices/system/cpu/cpu{cpu}";

            Attribute($"{directory}/topology/physical_package_id", package.ToString(CultureInfo.InvariantCulture));
            Attribute($"{directory}/topology/core_id", core.CoreId.ToString(CultureInfo.InvariantCulture));

            if (frequencies)
            {
                Attribute($"{directory}/cpufreq/scaling_cur_freq", "3000000");
            }

            if (caches)
            {
                Attribute($"{directory}/cache/index0/level", "1");
                Attribute($"{directory}/cache/index1/level", "1");
                Attribute($"{directory}/cache/index2/level", "2");

                if (core.SharesThirdLevelCache)
                {
                    Attribute($"{directory}/cache/index3/level", "3");
                }
            }
        }

        Files.Write("/proc/cpuinfo", info.ToString());

        // Beside the CPUs, as on a real machine: entries the reader has to pass over.
        Attribute("/sys/devices/system/cpu/online", "0");
        Attribute("/sys/devices/system/cpu/cpufreq/boost", "1");
        Attribute("/sys/devices/system/cpu/cpuidle/current_driver", "acpi_idle");

        return this;
    }

    /// <summary>
    /// Sets <c>/proc/stat</c>: for every logical CPU the ticks it was busy and idle since boot.
    /// </summary>
    public LinuxMachine CpuTimes(params (int Cpu, long Busy, long Idle)[] times)
    {
        var lines = new List<string>
        {
            // The sum over all CPUs, with the two spaces the kernel writes after "cpu".
            string.Create(CultureInfo.InvariantCulture, $"cpu  {times.Sum(time => time.Busy)} 0 0 {times.Sum(time => time.Idle)} 0 0 0 0 0 0"),
        };

        lines.AddRange(times.OrderBy(time => time.Cpu).Select(time =>
            string.Create(CultureInfo.InvariantCulture, $"cpu{time.Cpu} {time.Busy} 0 0 {time.Idle} 0 0 0 0 0 0")));

        lines.Add("intr 1234567 0 9 0 0 0 0 0 0 1 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0");
        lines.Add("ctxt 987654321");
        lines.Add("btime 1765886400");
        lines.Add("processes 43210");
        lines.Add("procs_running 2");
        lines.Add("procs_blocked 0");
        lines.Add("softirq 7654321 0 123 0 456 0 0 789 0 0 1011");

        return Text("/proc/stat", [.. lines]);
    }

    /// <summary>Sets <c>/proc/meminfo</c>, in kibibytes.</summary>
    public LinuxMachine Memory(long total, long free, long available, long cached, long swapTotal, long swapFree) =>
        Text(
            "/proc/meminfo",
            string.Create(CultureInfo.InvariantCulture, $"MemTotal:       {total,8} kB"),
            string.Create(CultureInfo.InvariantCulture, $"MemFree:        {free,8} kB"),
            string.Create(CultureInfo.InvariantCulture, $"MemAvailable:   {available,8} kB"),
            "Buffers:          204800 kB",
            string.Create(CultureInfo.InvariantCulture, $"Cached:         {cached,8} kB"),
            "SwapCached:            0 kB",
            "Active:          6291456 kB",
            "Inactive:        4194304 kB",
            string.Create(CultureInfo.InvariantCulture, $"SwapTotal:      {swapTotal,8} kB"),
            string.Create(CultureInfo.InvariantCulture, $"SwapFree:       {swapFree,8} kB"),
            "Dirty:               128 kB",
            "HugePages_Total:       0",
            "Hugepagesize:       2048 kB");

    /// <summary>
    /// A hwmon chip below a device: its directory, the class link, and the link back to the device.
    /// </summary>
    /// <param name="devicePath">The device under <c>/sys/devices</c>; <c>null</c> for a chip that has none.</param>
    /// <param name="name">The chip's name.</param>
    /// <param name="attributes">Its files, name and value.</param>
    /// <returns>The chip's directory as the class lists it, <c>/sys/class/hwmon/hwmonN</c>.</returns>
    public string Hwmon(string? devicePath, string name, params (string File, string Value)[] attributes)
    {
        var number = _hwmonNumbers.Count > 0 ? _hwmonNumbers.Dequeue() : _nextHwmon++;
        var real = $"{devicePath ?? "/sys/devices/virtual/hwmon"}/hwmon{(devicePath is null ? string.Empty : "/hwmon")}{number}";
        var listed = $"/sys/class/hwmon/hwmon{number}";

        Attribute($"{real}/name", name);

        foreach (var (file, value) in attributes)
        {
            Attribute($"{real}/{file}", value);
        }

        Files.Link(listed, Relative("/sys/class/hwmon", real));

        if (devicePath is not null)
        {
            Files.Link($"{real}/device", Relative(real, devicePath));
        }

        return listed;
    }

    /// <summary>
    /// A graphics device: the PCI function with its ids and its <c>uevent</c>, the DRM card and a
    /// connector below it, and the class links.
    /// </summary>
    /// <returns>The device's directory under <c>/sys/devices</c>, to put its hwmon chip and its driver's files into.</returns>
    public string GraphicsCard(string devicePath, string? driver, int vendor, int device, int revision)
    {
        var number = _cardNumbers.Count > 0 ? _cardNumbers.Dequeue() : _nextCard++;
        var address = devicePath[(devicePath.LastIndexOf('/') + 1)..];
        var card = $"{devicePath}/drm/card{number}";

        Attribute($"{devicePath}/vendor", $"0x{vendor:x4}");
        Attribute($"{devicePath}/device", $"0x{device:x4}");
        Attribute($"{devicePath}/revision", $"0x{revision:x2}");
        Attribute($"{devicePath}/class", "0x030000");

        var events = new List<string>();

        if (driver is not null)
        {
            events.Add($"DRIVER={driver}");
            Files.CreateDirectory($"/sys/bus/pci/drivers/{driver}");
            Files.Link($"{devicePath}/driver", Relative(devicePath, $"/sys/bus/pci/drivers/{driver}"));
        }

        events.Add("PCI_CLASS=30000");
        events.Add($"PCI_ID={vendor:X4}:{device:X4}");
        events.Add("PCI_SUBSYS_ID=1043:05E7");
        events.Add($"PCI_SLOT_NAME={address}");
        Text($"{devicePath}/uevent", [.. events]);

        Attribute($"{card}/dev", $"226:{number}");
        Files.Link($"/sys/class/drm/card{number}", Relative("/sys/class/drm", card));
        Files.Link($"{card}/device", Relative(card, devicePath));

        // A connector and the render node: entries of /sys/class/drm that are not cards.
        Attribute($"{card}/card{number}-DP-1/status", "connected");
        Files.Link($"/sys/class/drm/card{number}-DP-1", Relative("/sys/class/drm", $"{card}/card{number}-DP-1"));
        Attribute($"{devicePath}/drm/renderD{128 + number}/dev", $"226:{128 + number}");
        Files.Link($"/sys/class/drm/renderD{128 + number}", Relative("/sys/class/drm", $"{devicePath}/drm/renderD{128 + number}"));
        Attribute("/sys/class/drm/version", "drm 1.1.0 20060810");

        return devicePath;
    }

    /// <summary>The directory of the card of a graphics device, <c>/sys/class/drm/cardN</c>.</summary>
    public string CardOf(string devicePath)
    {
        var name = Files.ListDirectory($"{devicePath}/drm").Single(entry => entry.StartsWith("card", StringComparison.Ordinal));

        return $"/sys/class/drm/{name}";
    }

    /// <summary>
    /// A RAPL zone: <c>intel-rapl:0</c> for a package, <c>intel-rapl:0:0</c> for a domain below it.
    /// </summary>
    /// <param name="zone">The zone's directory name.</param>
    /// <param name="name">Its <c>name</c>: <c>package-0</c>, <c>core</c>, <c>uncore</c>, <c>dram</c>, <c>psys</c>.</param>
    /// <param name="energy">The counter, in microjoules.</param>
    /// <param name="range">The value it wraps at.</param>
    /// <param name="readable">Whether the counter may be read; on a current kernel only by root.</param>
    /// <returns>The counter's file.</returns>
    public string Rapl(string zone, string name, long energy, long range, bool readable)
    {
        var colon = zone.LastIndexOf(':');
        var isDomain = zone.Count(character => character == ':') == 2;
        var control = zone[..zone.IndexOf(':')];
        var real = isDomain
            ? $"/sys/devices/virtual/powercap/{control}/{zone[..colon]}/{zone}"
            : $"/sys/devices/virtual/powercap/{control}/{zone}";

        Attribute($"{real}/name", name);
        Attribute($"{real}/enabled", "1");
        Attribute($"{real}/max_energy_range_uj", range.ToString(CultureInfo.InvariantCulture));

        if (readable)
        {
            Attribute($"{real}/energy_uj", energy.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            Files.Fail($"{real}/energy_uj", FileReadStatus.AccessDenied);
        }

        Files.Link($"/sys/class/powercap/{zone}", Relative("/sys/class/powercap", real));

        if (!Files.Exists($"/sys/class/powercap/{control}"))
        {
            Files.Link($"/sys/class/powercap/{control}", Relative("/sys/class/powercap", $"/sys/devices/virtual/powercap/{control}"));
        }

        return $"/sys/class/powercap/{zone}/energy_uj";
    }

    /// <summary>
    /// The text of a link in one directory to a target, as sysfs writes it: up to the directory
    /// both have above them, and down again - even where the target is itself above the link.
    /// </summary>
    public static string Relative(string fromDirectory, string target)
    {
        var from = fromDirectory.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var to = target.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var common = 0;

        while (common < from.Length && common < to.Length - 1 && from[common] == to[common])
        {
            common++;
        }

        return string.Join('/', Enumerable.Repeat("..", from.Length - common).Concat(to[common..]));
    }
}
