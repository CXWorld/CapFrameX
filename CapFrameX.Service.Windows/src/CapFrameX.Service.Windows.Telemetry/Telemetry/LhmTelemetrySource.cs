using System.Globalization;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Monitoring.Contracts;
using CapFrameX.Service.Monitoring.Hardware;
using CapFrameX.Service.Monitoring.Hardware.Gpu;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Monitoring.Telemetry;

/// <summary>
/// The Windows telemetry source: the LibreHardwareMonitor port behind the platform port.
/// </summary>
/// <remarks>
/// <para>
/// Creating it touches nothing. The hardware is detected by the first <see cref="GetSensorsAsync"/>
/// - the groups CapFrameX 1.x enables: CPU, GPUs, memory, storage and mainboard - and with it PawnIO is
/// installed and started by the classes that need it. Every read updates only the hardware that
/// holds a requested sensor, and the hardware classes evaluate their expensive readings only for
/// requested sensors (<see cref="DemandSensorConfig"/>).
/// </para>
/// <para>
/// LibreHardwareMonitor is not thread-safe, so detection, every update and the shutdown run under
/// one lock, on the thread pool rather than on the caller's thread: detection takes seconds and an
/// update milliseconds. <see cref="DisposeAsync"/> closes the computer, which removes the groups in
/// the reverse order of their creation - the order the ADLX exit crash of 1.9.1 was fixed with.
/// </para>
/// </remarks>
public sealed class LhmTelemetrySource : ITelemetrySource
{
    private readonly Func<ISensorConfig, Computer> _createComputer;
    private readonly IPawnIoProbe _pawnIo;
    private readonly Func<bool> _isElevated;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly DemandSensorConfig _config = new();

    // The devices whose last update failed: what their sensors hold is from before it.
    private readonly HashSet<IHardware> _failing = new(ReferenceEqualityComparer.Instance);

    private Computer? _computer;
    private Dictionary<string, ISensor> _sensors = new(StringComparer.Ordinal);
    private IReadOnlyList<SensorDescriptor> _descriptors = [];
    private bool _detected;
    private bool _disposed;

    /// <summary>Creates the source; touches no hardware.</summary>
    /// <param name="createComputer">
    /// Makes the computer to detect with; by default the hardware groups of CapFrameX 1.x. Tests
    /// pass a simulated one.
    /// </param>
    /// <param name="pawnIo">Looks at PawnIO without starting it.</param>
    /// <param name="isElevated">Whether the service runs with administrator rights.</param>
    /// <param name="logger">Records the detection and failed reads.</param>
    public LhmTelemetrySource(
        Func<ISensorConfig, Computer>? createComputer = null,
        IPawnIoProbe? pawnIo = null,
        Func<bool>? isElevated = null,
        ILogger<LhmTelemetrySource>? logger = null)
    {
        _createComputer = createComputer ?? CreateDefaultComputer;
        _pawnIo = pawnIo ?? new PawnIoProbe();
        _isElevated = isElevated ?? (() => true);
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <inheritdoc />
    public PlatformAvailability Availability => PlatformAvailability.Available;

    /// <inheritdoc />
    /// <remarks>
    /// Before the hardware was detected, a driver that is not running yet but ships with the
    /// service counts as available: it is installed and started with the first sensor that needs
    /// it. After detection the device either opens or it does not, and then the reason is the
    /// precise one this can give from outside.
    /// </remarks>
    public PlatformAvailability LowLevelAvailability
    {
        get
        {
            if (!_isElevated())
            {
                return PlatformAvailability.Unavailable(
                    "PawnIO needs administrator rights, and the service runs without them.");
            }

            if (_pawnIo.IsDeviceAvailable)
            {
                return PlatformAvailability.Available;
            }

            if (!_pawnIo.IsPackagePresent)
            {
                return PlatformAvailability.Unavailable(
                    "The PawnIO driver is not installed, and its package is missing from the service's folder. "
                    + "Repair the installation.");
            }

            return Volatile.Read(ref _detected)
                ? PlatformAvailability.Unavailable(
                    "The PawnIO driver could not be started. Windows may block it - Memory integrity "
                    + "(HVCI) or the vulnerable driver blocklist - or a restart may be needed to finish "
                    + "its installation. The service log says which.")
                : PlatformAvailability.Available;
        }
    }

    /// <inheritdoc />
    public string? Description =>
        _pawnIo.PackageVersion is { } version ? $"LibreHardwareMonitor · PawnIO {Shorten(version)}" : "LibreHardwareMonitor";

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SensorDescriptor>> GetSensorsAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_detected)
            {
                return ValueTask.FromResult(_descriptors);
            }
        }

        return new ValueTask<IReadOnlyList<SensorDescriptor>>(Task.Run(Detect, cancellationToken));
    }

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
            if (_disposed)
            {
                return ValueTask.CompletedTask;
            }

            _disposed = true;
            _computer?.Close();
            _computer = null;
            _sensors = new(StringComparer.Ordinal);
            _failing.Clear();
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Whether the monitoring chips of the mainboard and the Intel chipset are looked for. A trial as in CapFrameX 1.9.4
    /// (<c>SensorService.AreMainboardSensorsEnabled</c>): <c>false</c> takes their sensors away everywhere.
    /// </summary>
    internal static readonly bool AreMainboardSensorsEnabled = true;

    /// <summary>The hardware CapFrameX 1.x detects: CPU, GPUs, memory, storage and the mainboard.</summary>
    /// <param name="config">Which sensors are wanted.</param>
    public static Computer CreateDefaultComputer(ISensorConfig config) =>
        new(config)
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsStorageEnabled = true,
            IsMotherboardEnabled = AreMainboardSensorsEnabled,
        };

    private IReadOnlyList<SensorDescriptor> Detect()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_detected)
            {
                return _descriptors;
            }

            var started = TimeProvider.System.GetTimestamp();
            var computer = _createComputer(_config);

            computer.Open();

            var sensors = new Dictionary<string, ISensor>(StringComparer.Ordinal);
            var descriptors = new List<SensorDescriptor>();

            foreach (var hardware in computer.Hardware)
            {
                Collect(hardware, sensors, descriptors, Driver(hardware), hardware is GenericGpu { IsDiscreteGpu: false });
            }

            _computer = computer;
            _sensors = sensors;
            _descriptors = descriptors;
            Volatile.Write(ref _detected, true);

            _logger.LogInformation(
                "Hardware detection finished in {ElapsedMs:0} ms: {Hardware}; {Count} sensors.",
                TimeProvider.System.GetElapsedTime(started).TotalMilliseconds,
                string.Join(", ", computer.Hardware.Select(hardware => hardware.Name)),
                descriptors.Count);

            return descriptors;
        }
    }

    /// <summary>The version of a graphics card's driver, as 1.9 writes it into a capture; <c>null</c> for everything else.</summary>
    private string? Driver(IHardware hardware)
    {
        if (LhmSensorMapping.Kind(hardware.HardwareType) != SensorHardwareKinds.Gpu)
        {
            return null;
        }

        try
        {
            return hardware.GetDriverVersion() is { Length: > 0 } version && version != "Unknown" ? version : null;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "The driver version of {Hardware} could not be read.", hardware.Name);

            return null;
        }
    }

    private static void Collect(
        IHardware hardware, Dictionary<string, ISensor> sensors, List<SensorDescriptor> descriptors, string? driver, bool integrated)
    {
        foreach (var sensor in hardware.Sensors)
        {
            var id = sensor.Identifier.ToString();

            // Two sensors with one identifier would make the second unreachable; the first wins,
            // as in CapFrameX 1.x's dictionary of sensor entries.
            if (sensors.TryAdd(id, sensor))
            {
                descriptors.Add(LhmSensorMapping.Describe(new LhmSensorInfo(
                    hardware.HardwareType,
                    hardware.Identifier.ToString(),
                    hardware.Name,
                    sensor.SensorType,
                    id,
                    sensor.Name)) with
                {
                    HardwareDriver = driver,
                    IsIntegrated = integrated,
                });
            }
        }

        foreach (var subHardware in hardware.SubHardware)
        {
            Collect(subHardware, sensors, descriptors, driver, integrated);
        }
    }

    private IReadOnlyList<SensorSample> Read(IReadOnlyCollection<string> sensorIds)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var now = DateTimeOffset.UtcNow;

            if (!_detected)
            {
                return [.. sensorIds.Select(id => new SensorSample(id, null, now))];
            }

            _config.Requested = sensorIds as IReadOnlySet<string> ?? sensorIds.ToHashSet(StringComparer.Ordinal);

            // Only the hardware that holds a requested sensor, each once. A sub-hardware - a Super
            // I/O chip under the mainboard - is updated on its own, as its parent does not.
            var hardware = new HashSet<IHardware>(ReferenceEqualityComparer.Instance);

            foreach (var id in sensorIds)
            {
                if (_sensors.TryGetValue(id, out var sensor))
                {
                    hardware.Add(sensor.Hardware);
                }
            }

            foreach (var item in hardware)
            {
                try
                {
                    item.Update();

                    if (_failing.Remove(item))
                    {
                        _logger.LogInformation("{Hardware} can be read again.", item.Name);
                    }
                }
                catch (Exception exception)
                {
                    // One device that fails must not take the others' readings with it. Said once: it is asked several times a second.
                    if (_failing.Add(item))
                    {
                        _logger.LogWarning(exception, "Reading {Hardware} failed. Until it can be read again its sensors have no value.", item.Name);
                    }
                }
            }

            now = DateTimeOffset.UtcNow;

            return [.. sensorIds.Select(id => new SensorSample(id, Value(id), now))];
        }
    }

    private double? Value(string id) =>
        _sensors.TryGetValue(id, out var sensor) && !_failing.Contains(sensor.Hardware) && sensor.Value is { } value && float.IsFinite(value)
            ? Widen(value)
            : null;

    /// <summary>
    /// A float as the double it was meant to be: 71.3f is 71.30000305 as a double, which every
    /// statistic and every JSON value would then carry.
    /// </summary>
    /// <remarks>
    /// Through the float's shortest text, which is what it reads as anywhere it is shown: a cast to
    /// decimal on the way no longer rounds to seven digits on .NET 11.
    /// </remarks>
    private static double Widen(float value) =>
        double.Parse(value.ToString(CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

    private static string Shorten(string version)
    {
        // "2.2.0.0" reads as "2.2.0"; the driver's fourth component is always zero.
        var parts = version.Split('.');

        return parts.Length == 4 && parts[3] == "0" ? string.Join('.', parts[..3]) : version;
    }
}
