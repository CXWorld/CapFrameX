#nullable enable

using System.Runtime.Versioning;
using CapFrameX.Contracts.PMD;
using CapFrameX.PMD.Benchlab;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Windows.Pmd;

/// <summary>A BENCHLAB, asked by 1.9's <see cref="BenchlabService"/>: it uses the service of BENCHLAB that runs, or starts the one that came with us.</summary>
/// <remarks>That one is another maker's program and runs as administrator, as ours does. It lies in our folder and is started from nowhere else.</remarks>
[SupportedOSPlatform("windows")]
public sealed class BenchlabMeter : IPowerMeter
{
    private readonly ILogger _logger;
    private readonly Func<ILogger<BenchlabService>, IBenchlabService> _create;
    private readonly string _program;

    /// <summary>Creates it; starts nothing.</summary>
    /// <param name="logger">Records what goes wrong.</param>
    public BenchlabMeter(ILogger<BenchlabMeter>? logger = null)
        : this(log => new BenchlabService(log), Path.Combine(AppContext.BaseDirectory, "benchlab-service", "BL_Service.exe"), logger)
    {
    }

    internal BenchlabMeter(Func<ILogger<BenchlabService>, IBenchlabService> create, string program, ILogger<BenchlabMeter>? logger = null)
    {
        _create = create;
        _program = program;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <inheritdoc />
    public string Id => "benchlab";

    /// <inheritdoc />
    public string Name => "BENCHLAB";

    /// <inheritdoc />
    public PlatformAvailability Availability =>
        File.Exists(_program) ? PlatformAvailability.Available : PlatformAvailability.Unavailable("The service of BENCHLAB is missing from this installation.");

    /// <inheritdoc />
    public bool NeedsPort => false;

    /// <inheritdoc />
    public IReadOnlyList<int> SampleMilliseconds { get; } = [25, 50, 100, 200, 500, 1000];

    /// <inheritdoc />
    public int DefaultSampleMilliseconds => 100;

    /// <inheritdoc />
    public IReadOnlyList<string> GetPorts() => [];

    /// <inheritdoc />
    public async Task<IPowerMeasurement> StartAsync(
        PowerMeterOptions options, Action<PowerSample> take, Action<string> ended, CancellationToken cancellationToken = default)
    {
        var said = new Said(_logger);
        var service = _create(said);
        var measurement = new Measurement(service, take, ended);

        try
        {
            service.MonitoringInterval = options.SampleMilliseconds;
            await service.StartService().WaitAsync(cancellationToken);
        }
        catch
        {
            await measurement.DisposeAsync();

            throw;
        }

        if (!service.IsServiceRunning)
        {
            await measurement.DisposeAsync();

            // It answers with a state alone and writes the reason into its log.
            throw new PowerMeterException(said.Last switch
            {
                OperationCanceledException or TimeoutException => "The service of BENCHLAB does not answer.",
                { Message.Length: > 0 } error => error.Message,
                _ => "The BENCHLAB could not be found.",
            }, said.Last);
        }

        measurement.Begin();

        return measurement;
    }

    /// <summary>The lines among the readings: a device names them by a short name with what it is at the end, <c>EPS1_V</c>, <c>EPS1_I</c>, <c>EPS1_P</c>.</summary>
    /// <param name="sensors">Every reading of the device.</param>
    internal static IReadOnlyList<PowerRail> Rails(IEnumerable<Sensor?> sensors)
    {
        var known = sensors.OfType<Sensor>().Where(sensor => sensor.IsValid && double.IsFinite(sensor.Value)).ToArray();

        return [.. known
            .Where(sensor => sensor.Type == SensorType.Power)
            .Select(power =>
            {
                var name = power.ShortName.EndsWith("_P", StringComparison.OrdinalIgnoreCase) ? power.ShortName[..^2] : power.ShortName;

                return new PowerRail(
                    name.Length > 0 ? name.Replace('_', ' ') : power.Name,
                    Of(name, SensorType.Voltage, "_V"),
                    Of(name, SensorType.Current, "_I") ?? Of(name, SensorType.Current, "_C"),
                    power.Value);
            })];

        double? Of(string name, SensorType type, string ending) =>
            known.FirstOrDefault(sensor => sensor.Type == type && string.Equals(sensor.ShortName, name + ending, StringComparison.OrdinalIgnoreCase))?.Value;
    }

    private sealed class Measurement : IPowerMeasurement
    {
        private readonly IBenchlabService _service;
        private readonly Action<PowerSample> _take;
        private readonly Action<string> _ended;
        private readonly List<IDisposable> _subscriptions = [];
        private volatile IReadOnlyList<PowerRail> _rails = [];
        private volatile bool _begun;
        private volatile bool _disposed;

        public Measurement(IBenchlabService service, Action<PowerSample> take, Action<string> ended)
        {
            (_service, _take, _ended) = (service, take, ended);
            _subscriptions.Add(service.PmdSensorStream.Subscribe(OnSample));
            _subscriptions.Add(service.PmdServiceStatusStream.Subscribe(OnStatus));
        }

        public IReadOnlyList<PowerRail> Rails => _rails;

        public double? DeviceRate => null;

        public int? Lost => null;

        public void Begin() => _begun = true;

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _subscriptions.ForEach(subscription => subscription.Dispose());

            // Waits for the program it has started to end.
            await Task.Run(_service.ShutDownService);
        }

        private void OnSample(PMD.Benchlab.SensorSample sample)
        {
            if (_disposed)
            {
                return;
            }

            _rails = BenchlabMeter.Rails(sample.Sensors);
            _take(new PowerSample(
                sample.TimeStamp / 1000d,
                (float)sample.Sensors[_service.GpuPowerSensorIndex].Value,
                (float)sample.Sensors[_service.CpuPowerSensorIndex].Value,
                (float)sample.Sensors[_service.SytemPowerSensorIndex].Value));
        }

        private void OnStatus(EPmdServiceStatus status)
        {
            // While it starts, the caller hears of an error.
            if (_begun && !_disposed && status is EPmdServiceStatus.Error or EPmdServiceStatus.Stopped)
            {
                _ended(status == EPmdServiceStatus.Stopped ? "The service of BENCHLAB has ended." : "The BENCHLAB stopped answering. Is it still connected?");
            }
        }
    }

    /// <summary>Hands on what 1.9's code logs, and keeps its last error.</summary>
    private sealed class Said(ILogger inner) : ILogger<BenchlabService>
    {
        public Exception? Last { get; private set; }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => inner.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Last = exception ?? Last;
            inner.Log(logLevel, eventId, state, exception, formatter);
        }
    }
}
