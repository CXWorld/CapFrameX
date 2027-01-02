using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Telemetry.FileSystem;
using CapFrameX.Service.Linux.Telemetry.Helper;
using CapFrameX.Service.Linux.Telemetry.Readers;
using CapFrameX.Service.Linux.Telemetry.Readers.Cpu;
using CapFrameX.Service.Linux.Telemetry.Readers.Gpu;
using CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;
using CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry;

/// <summary>
/// The Linux telemetry source: what the kernel publishes about the hardware as files, behind the
/// platform port.
/// </summary>
/// <remarks>
/// <para>
/// Linux needs no driver of ours for this. Where Windows reads registers through PawnIO, the
/// kernel's own drivers read them and show the results under <c>/proc</c> and <c>/sys</c>, most
/// of them to every user. The source is a set of small readers, one per interface: the processor
/// (<c>/proc/stat</c>, cpufreq, its hwmon driver), its package power (RAPL under
/// <c>/sys/class/powercap</c>), the graphics cards (<c>/sys/class/drm</c>, by kernel driver, and
/// for NVIDIA's own driver its library NVML), memory (<c>/proc/meminfo</c>), the battery
/// (<c>/sys/class/power_supply</c>) and every other hwmon chip. Sensors that have a counterpart
/// in the Windows source carry its name, type and unit, so a capture reads the same in the
/// shared report whichever platform took it.
/// </para>
/// <para>
/// <b>What the kernel keeps from the user</b> - the RAPL counters, the Intel GPU's engine
/// counters - the telemetry helper reads for it where it is installed (<see cref="Helper.HelperClient"/>,
/// Linux service plan, section 5.1). Listing the sensors never asks it: what it would read is in
/// sysfs for everyone to see. A read of one of its values connects, and its process ends some
/// seconds after the last such read.
/// </para>
/// <para>
/// <b>When the machine is touched.</b> Creating the source reads nothing. The hardware is
/// discovered by <see cref="GetSensorsAsync"/>: directories are listed and names and labels are
/// read, but no reading is - some wake a sleeping graphics card. The exception are the chips of
/// the mainboard, which are read once: which of their inputs have a sensor shows only their value
/// (<see cref="MainboardSensors"/>). Every call discovers anew, which took 80 to 90 ms on the
/// machine it was measured on and is what a refresh after a driver was loaded needs; a caller that only wants the list keeps it, as the sensor hub does.
/// <see cref="ReadAsync"/> then reads exactly the files behind the ids it is given, each at most
/// once per call - and the slow ones at most once per interval (<see cref="ReadIntervals"/>).
/// </para>
/// <para>
/// <b>A graphics card the kernel has put to sleep is never woken</b>: not by discovering the
/// hardware and not by reading. Its sensors are listed and have no value while it sleeps
/// (<see cref="NvidiaCard"/>).
/// </para>
/// <para>
/// <b>Ids</b> are paths, <c>/{hardware}/{device}/{type}/{n}</c>: <c>/amdcpu/0/load/0</c>,
/// <c>/gpu-amd/0000-03-00.0/temperature/0</c>, <c>/nvme/0000-04-00.0/temperature/1</c>. The device
/// part is a package number or the place of the device - a PCI address, a platform device's name
/// - and never one of the numbers the kernel hands out while it boots (<c>hwmon3</c>,
/// <c>card1</c>, <c>nvme0</c>), which differ from boot to boot.
/// </para>
/// <para>
/// <b>Readings that are differences</b> - CPU load from tick counters, power from energy counters
/// - have no value on their first read and afterwards cover the time since the previous one.
/// </para>
/// <para>
/// File reads are synchronous and usually take microseconds, but a driver may take its time (a
/// Super-I/O chip, a sensor on an I2C bus), so discovery and reads run on the thread pool under
/// one lock, as in the Windows source.
/// </para>
/// <para>
/// Run on two real machines. The first is a ThinkPad P16 with an Intel Core i5-12600HX, its UHD 770 on
/// i915 and an NVIDIA RTX A2000 on NVIDIA's driver 595, kernel 7.2 (2026-12-17). There the loads,
/// clocks, temperatures and - with the counters made readable - the package power agreed with
/// independent readings, as did the NVIDIA card's values with <c>nvidia-smi</c> and the Intel
/// GPU's load with the driver's own counters. A second one is a desktop with a Ryzen 7 9800X3D, a
/// Radeon RX 9070 XT and an NCT6799D on an ASUS board (2027-01-02 for the chip). Intel Arc, the
/// chips of other mainboards and a battery that discharges are still only tested against file
/// systems in memory that hold what such machines show.
/// </para>
/// </remarks>
public sealed class LinuxTelemetrySource : ITelemetrySource
{
    private const string KernelRelease = "/proc/sys/kernel/osrelease";
    private const string Interfaces = "hwmon, sysfs, procfs";

    private readonly ILinuxFileSystem _fileSystem;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Lock _probeGate = new();
    private readonly SamplerRegistry _samplers = new();
    private readonly NvidiaRuntime _nvidia;
    private readonly ILinuxTelemetryHelper _helper;
    private readonly ILinuxTelemetryHelper _lowLevelHelper;

    // In the order of the catalogue. The generic hwmon reader comes last: it lists the chips the
    // processor and the graphics cards did not take.
    private readonly ITelemetryReader[] _readers =
    [
        new CpuReader(),
        new RaplReader(),
        new IntelRegisterReader(),
        new AmdRegisterReader(),
        new CpuHwmonReader(),
        new GpuReader(),
        new MemoryReader(),
        new BatteryReader(),
        new HwmonReader(),
    ];

    private Catalogue? _catalogue;
    private RaplProbe? _probedLowLevel;
    private bool _disposed;

    /// <summary>Creates the source; reads nothing.</summary>
    /// <param name="fileSystem">
    /// The machine's files; by default the real ones. Tests pass a file system in memory, and with
    /// one NVIDIA's library is not loaded: the cards such a file system shows are not the cards a
    /// library on the machine the test runs on would answer for.
    /// </param>
    /// <param name="time">The clock that power from energy counters is measured against.</param>
    public LinuxTelemetrySource(ILinuxFileSystem? fileSystem = null, TimeProvider? time = null)
        : this(fileSystem, time, fileSystem is null ? new NativeNvmlLoader() : new AbsentNvmlLoader())
    {
    }

    /// <summary>Creates the source with the libraries it is to load and the helpers it is to ask.</summary>
    /// <param name="fileSystem">The machine's files; by default the real ones.</param>
    /// <param name="time">The clock.</param>
    /// <param name="nvml">Loads NVML.</param>
    /// <param name="nvapi">Loads NVAPI; by default the real one for the real file system and none for another.</param>
    /// <param name="helper">
    /// The telemetry helper; by default the user's helper on a real machine and none over a file
    /// system in memory, whose machine is not the one a helper would read.
    /// </param>
    /// <param name="lowLevelHelper">The low-level telemetry helper, which reads registers; by default as <paramref name="helper"/>.</param>
    internal LinuxTelemetrySource(
        ILinuxFileSystem? fileSystem,
        TimeProvider? time,
        INvmlLoader nvml,
        INvapiLoader? nvapi = null,
        ILinuxTelemetryHelper? helper = null,
        ILinuxTelemetryHelper? lowLevelHelper = null)
    {
        var real = fileSystem is null && OperatingSystem.IsLinux();

        _helper = helper ?? (real ? new HelperClient(HelperSocketPath.ForCurrentUser(), time: time) : new AbsentTelemetryHelper());
        _lowLevelHelper = lowLevelHelper ?? (real
            ? new HelperClient(HelperSocketPath.ForCurrentUser(HelperProtocol.LowLevelSocketName), time: time)
            : new AbsentTelemetryHelper());
        _fileSystem = fileSystem ?? new LinuxFileSystem();
        _time = time ?? TimeProvider.System;
        _nvidia = new NvidiaRuntime(nvml, nvapi ?? (fileSystem is null ? new NativeNvapiLoader() : new AbsentNvapiLoader()));
    }

    /// <inheritdoc />
    /// <remarks>
    /// Always available: what a machine lacks is single interfaces, and each of those is a sensor
    /// that is not offered or a reader that says why (<see cref="Readers"/>).
    /// </remarks>
    public PlatformAvailability Availability => PlatformAvailability.Available;

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// On Linux this is the package power of the processor, the one reading the kernel keeps to
    /// root: available when the RAPL energy counters can be read - by the service itself, or by the
    /// telemetry helper while it answers or was not asked yet - and otherwise the reason: that the
    /// helper is not installed, what it said when it was asked, or that this kernel has no such
    /// counters.
    /// </para>
    /// <para>
    /// The answer is the one of the last discovery, and for the helper what it did since. Before the
    /// first discovery, the counters are tried once - a directory listing and one read per RAPL
    /// zone - and the result is kept, so the capabilities say the same before and after the sensor
    /// view was opened and asking again costs nothing. Asking never starts the helper.
    /// </para>
    /// </remarks>
    public PlatformAvailability LowLevelAvailability
    {
        get
        {
            var (source, availability) = Volatile.Read(ref _catalogue) is { } catalogue
                ? (catalogue.LowLevelSource, catalogue.LowLevel)
                : Probed();

            return source == RaplSource.Helper ? RaplReader.HelperAvailability(_helper) : availability;

            (RaplSource, PlatformAvailability) Probed()
            {
                lock (_probeGate)
                {
                    _probedLowLevel ??= RaplReader.Probe(_fileSystem, PerfEventSources.Read(_fileSystem), _helper);

                    return (_probedLowLevel.Source, _probedLowLevel.Availability);
                }
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// The kernel's release and the interfaces read, <c>Linux 6.8.0 · hwmon, sysfs, procfs</c>. A
    /// graphics card without sensors is named here instead of the interfaces, since this line is
    /// the one place the sensor view shows that is not a sensor.
    /// </remarks>
    public string? Description => Volatile.Read(ref _catalogue)?.Description ?? $"Linux · {Interfaces}";

    /// <summary>
    /// What each reader found at the last discovery, and for those that cannot read their hardware
    /// the reason, phrased for a user. Empty before the first <see cref="GetSensorsAsync"/>.
    /// </summary>
    /// <remarks>
    /// This is where hardware without sensors shows, which the catalogue cannot list: an NVIDIA
    /// card on NVIDIA's driver, whose readings need NVML.
    /// </remarks>
    public IReadOnlyList<TelemetryReaderStatus> Readers => Volatile.Read(ref _catalogue)?.Readers ?? [];

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SensorDescriptor>> GetSensorsAsync(CancellationToken cancellationToken = default) =>
        new(Task.Run(Discover, cancellationToken));

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SensorSample>> ReadAsync(
        IReadOnlyCollection<string> sensorIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sensorIds);

        return new ValueTask<IReadOnlyList<SensorSample>>(Task.Run(() => Read(sensorIds), cancellationToken));
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            _disposed = true;
            Volatile.Write(ref _catalogue, null);
            _nvidia.Dispose();
            _helper.Dispose();
            _lowLevelHelper.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    private IReadOnlyList<SensorDescriptor> Discover()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var context = new DiscoveryContext(_fileSystem, _samplers, _nvidia, _time, _helper, _lowLevelHelper);

            foreach (var reader in _readers)
            {
                try
                {
                    reader.Discover(context);
                }
                catch (Exception exception)
                {
                    // One interface that surprises its reader must not cost the others their sensors.
                    context.ReportUnavailable(
                        reader.Name,
                        reader.Name,
                        $"Reading this part of the hardware failed: {exception.Message}");
                }
            }

            // A reader of the RAPL counters that failed leaves the question to a probe of its own.
            var (lowLevelSource, lowLevel) = context.LowLevel is { } found
                ? (context.LowLevelSource, found)
                : RaplReader.Probe(_fileSystem, context.PerfEvents, _helper) is var probe ? (probe.Source, probe.Availability) : default;

            var catalogue = new Catalogue(
                [.. context.Sensors.Select(sensor => sensor.Descriptor)],
                context.Sensors.ToDictionary(sensor => sensor.Descriptor.Id, StringComparer.Ordinal),
                [.. context.Statuses],
                lowLevel,
                lowLevelSource,
                Describe(context));

            Volatile.Write(ref _catalogue, catalogue);

            return catalogue.Descriptors;
        }
    }

    private IReadOnlyList<SensorSample> Read(IReadOnlyCollection<string> sensorIds)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var values = new double?[sensorIds.Count];

            // Before the hardware was discovered no id is known, and nothing is read.
            if (_catalogue is { } catalogue)
            {
                var pass = new ReadPass(_fileSystem, _time, _samplers.Kept);
                var index = 0;

                foreach (var id in sensorIds)
                {
                    values[index++] = catalogue.Sensors.TryGetValue(id, out var sensor) ? sensor.Read(pass) : null;
                }
            }

            var now = _time.GetUtcNow();
            var samples = new SensorSample[values.Length];
            var position = 0;

            foreach (var id in sensorIds)
            {
                samples[position] = new SensorSample(id, values[position], now);
                position++;
            }

            return samples;
        }
    }

    private string Describe(DiscoveryContext context)
    {
        var release = _fileSystem.ReadTrimmed(KernelRelease);
        var dash = release?.IndexOf('-') ?? -1;

        // "6.8.0-45-generic" reads "6.8.0": the distribution's build is not what reads the sensors.
        var kernel = string.IsNullOrEmpty(release) ? "Linux" : $"Linux {(dash > 0 ? release[..dash] : release)}";

        var unread = context.Statuses
            .Where(status => status.Reader == TelemetryReaders.Gpu && !status.Availability.IsAvailable)
            .Select(status => status.Availability.Reason?.Contains("NVML", StringComparison.Ordinal) == true
                ? $"{status.Subject} (needs NVML)"
                : status.Subject)
            .ToArray();

        if (unread.Length > 0)
        {
            return $"{kernel} · no sensors for {string.Join(", ", unread)}";
        }

        // NVML is named when a card is read through it, with the driver's version once a card was
        // awake to tell it.
        var nvml = context.Statuses.Any(status => status.Reader == TelemetryReaders.Gpu && status.HardwareId?.StartsWith("/gpu-nvidia/", StringComparison.Ordinal) == true)
            && _nvidia.Library is not null
                ? _nvidia.DriverVersion is { Length: > 0 } version ? $", NVML {version}" : ", NVML"
                : string.Empty;

        // The telemetry helpers are named where they are installed for this user.
        var helper = (context.Helper.IsInstalled, context.LowLevelHelper.IsInstalled) switch
        {
            (true, true) => ", telemetry helper with registers",
            (true, false) => ", telemetry helper",
            (false, true) => ", telemetry helper for registers",
            _ => string.Empty,
        };

        return $"{kernel} · {Interfaces}{nvml}{helper}";
    }

    private sealed record Catalogue(
        IReadOnlyList<SensorDescriptor> Descriptors,
        IReadOnlyDictionary<string, LinuxSensor> Sensors,
        IReadOnlyList<TelemetryReaderStatus> Readers,
        PlatformAvailability LowLevel,
        RaplSource LowLevelSource,
        string Description);
}
