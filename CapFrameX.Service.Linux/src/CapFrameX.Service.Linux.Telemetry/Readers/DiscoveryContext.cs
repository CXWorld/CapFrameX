using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Telemetry.FileSystem;
using CapFrameX.Service.Linux.Telemetry.Helper;
using CapFrameX.Service.Linux.Telemetry.Readers.Cpu;
using CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;
using CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers;

/// <summary>
/// One discovery of the machine's hardware: what the readers found so far, and what they share.
/// </summary>
internal sealed class DiscoveryContext
{
    private readonly List<LinuxSensor> _sensors = [];
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly List<TelemetryReaderStatus> _statuses = [];
    private readonly Dictionary<string, string?> _texts = new(StringComparer.Ordinal);

    private readonly TimeProvider _time;
    private PerfEventSources? _perfEvents;

    public DiscoveryContext(
        ILinuxFileSystem fileSystem,
        SamplerRegistry samplers,
        NvidiaRuntime nvidia,
        TimeProvider time,
        ILinuxTelemetryHelper? helper = null,
        ILinuxTelemetryHelper? lowLevelHelper = null)
    {
        Helper = helper ?? new AbsentTelemetryHelper();
        LowLevelHelper = lowLevelHelper ?? new AbsentTelemetryHelper();
        FileSystem = fileSystem;
        Samplers = samplers;
        Nvidia = nvidia;
        Hwmon = new HwmonCatalog(fileSystem);
        _time = time;
    }

    /// <summary>The machine's files.</summary>
    public ILinuxFileSystem FileSystem { get; }

    /// <summary>NVML and what is known about the NVIDIA cards; outlives a discovery as the samplers do.</summary>
    public NvidiaRuntime Nvidia { get; }

    /// <summary>
    /// A read of its own, for a reader that has to look at the state of its hardware while it is
    /// discovered - whether a graphics card sleeps - with the same means its sensors use later.
    /// </summary>
    public ReadPass NewPass() => new(FileSystem, _time);

    /// <summary>
    /// The readings that are a difference to the previous read. They outlive a discovery, so asking
    /// for the hardware again does not cost every load and every power its next value.
    /// </summary>
    public SamplerRegistry Samplers { get; }

    /// <summary>The hwmon chips, which the CPU, the GPU and the generic reader divide among them.</summary>
    public HwmonCatalog Hwmon { get; }

    /// <summary>The processors the CPU reader found, for the readers that add to them.</summary>
    public List<CpuPackage> CpuPackages { get; } = [];

    /// <summary>The sensors found so far, in the order they were added.</summary>
    public IReadOnlyList<LinuxSensor> Sensors => _sensors;

    /// <summary>What the readers said about themselves.</summary>
    public IReadOnlyList<TelemetryReaderStatus> Statuses => _statuses;

    /// <summary>Whether privileged readings work; set by the reader of the RAPL counters.</summary>
    public PlatformAvailability? LowLevel { get; set; }

    /// <summary>Where the RAPL powers come from; set with <see cref="LowLevel"/>.</summary>
    public RaplSource LowLevelSource { get; set; }

    /// <summary>
    /// The telemetry helper, which reads what the kernel keeps from the user (Linux service plan,
    /// section 5.1). Discovery only asks whether it is installed; a sensor's read asks it for values.
    /// </summary>
    public ILinuxTelemetryHelper Helper { get; }

    /// <summary>The low-level telemetry helper, which reads registers (plan 5.1, stage 2); asked as <see cref="Helper"/> is.</summary>
    public ILinuxTelemetryHelper LowLevelHelper { get; }

    /// <summary>What perf's PMUs offer, from sysfs: what the helper would read, looked at once per discovery.</summary>
    public PerfEventSources PerfEvents => _perfEvents ??= PerfEventSources.Read(FileSystem);

    /// <summary>
    /// Adds a sensor. Of two with one id the first stays: the second would be unreachable, as in
    /// the Windows source.
    /// </summary>
    public void Add(LinuxSensor sensor)
    {
        if (_ids.Add(sensor.Descriptor.Id))
        {
            _sensors.Add(sensor);
        }
    }

    /// <summary>Whether a sensor with that id was added already.</summary>
    public bool Has(string sensorId) => _ids.Contains(sensorId);

    /// <summary>Records that a reader can read something.</summary>
    public void Report(string reader, string subject, string? hardwareId = null) =>
        _statuses.Add(new TelemetryReaderStatus(reader, subject, hardwareId, PlatformAvailability.Available));

    /// <summary>Records that a reader cannot read something, and why.</summary>
    public void ReportUnavailable(string reader, string subject, string reason, string? hardwareId = null) =>
        _statuses.Add(new TelemetryReaderStatus(reader, subject, hardwareId, PlatformAvailability.Unavailable(reason)));

    /// <summary>
    /// A file that does not change while the hardware is discovered - a name database, a list of
    /// product names - read once however many readers ask.
    /// </summary>
    public string? ReadStatic(string path)
    {
        if (!_texts.TryGetValue(path, out var text))
        {
            text = FileSystem.ReadText(path) is { IsOk: true } read ? read.Text : null;
            _texts[path] = text;
        }

        return text;
    }
}
