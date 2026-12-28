using System.Globalization;
using System.Runtime.CompilerServices;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Monitoring.Hardware;
using CapFrameX.Service.Monitoring.Hardware.Simulation;
using CapFrameX.Service.Monitoring.Telemetry;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Monitoring.Tests;

/// <summary>
/// The Windows telemetry source against LibreHardwareMonitor's simulated hardware: the real
/// hardware classes, the real detection, no driver and no device. What it cannot show is what a
/// real machine reads; that needs the service on real hardware.
/// </summary>
public sealed class LhmTelemetrySourceTests : IAsyncDisposable
{
    private Computer? _computer;
    private readonly FakePawnIo _pawnIo = new();
    private readonly LhmTelemetrySource _source;

    public LhmTelemetrySourceTests()
    {
        _source = new LhmTelemetrySource(
            config =>
            {
                // CPU and GPUs only: the memory and storage groups read real hardware.
                _computer = new Computer(
                    new SimulationConfiguration
                    {
                        Mode = SimulationMode.Enabled,
                        Cpu = SimulatedCpuKind.IntelCpu,
                        Gpus = [SimulatedGpuKind.NvidiaGpu],
                    },
                    config)
                {
                    IsCpuEnabled = true,
                    IsGpuEnabled = true,
                };

                return _computer;
            },
            _pawnIo);
    }

    public async ValueTask DisposeAsync() => await _source.DisposeAsync();

    [Fact]
    public void Nothing_is_detected_before_the_catalogue_is_asked_for()
    {
        Assert.True(_source.Availability.IsAvailable);
        Assert.Null(_computer);
    }

    [Fact]
    public async Task The_graphics_card_says_its_driver_and_whether_it_is_a_part_of_the_processor()
    {
        await using var source = new LhmTelemetrySource(
            config => new Computer(
                new SimulationConfiguration
                {
                    Mode = SimulationMode.Enabled,
                    Cpu = SimulatedCpuKind.IntelCpu,
                    Gpus = [SimulatedGpuKind.IntelD3DGpu, SimulatedGpuKind.NvidiaGpu],
                },
                config)
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
            },
            _pawnIo);

        var sensors = await source.GetSensorsAsync();

        Assert.All(sensors.Where(sensor => sensor.HardwareKind == SensorHardwareKinds.Cpu), sensor => Assert.Null(sensor.HardwareDriver));
        var gpus = sensors.Where(sensor => sensor.HardwareKind == SensorHardwareKinds.Gpu).GroupBy(sensor => sensor.HardwareName).ToList();
        Assert.Equal(2, gpus.Count);
        Assert.All(gpus.SelectMany(gpu => gpu), sensor => Assert.Equal("Simulated", sensor.HardwareDriver));
        Assert.Equal([true], gpus.Single(gpu => gpu.Key.Contains("Intel")).Select(sensor => sensor.IsIntegrated).Distinct());
        Assert.Equal([false], gpus.Single(gpu => gpu.Key.Contains("NVIDIA")).Select(sensor => sensor.IsIntegrated).Distinct());
    }

    [Fact]
    public async Task The_catalogue_groups_the_sensors_by_hardware_and_maps_the_well_known_metrics()
    {
        var sensors = await _source.GetSensorsAsync();

        var cpu = sensors.Where(sensor => sensor.HardwareKind == SensorHardwareKinds.Cpu).ToList();
        var gpu = sensors.Where(sensor => sensor.HardwareKind == SensorHardwareKinds.Gpu).ToList();

        Assert.Single(cpu.Select(sensor => sensor.HardwareId).Distinct());
        Assert.Equal("Intel Core i9-14900K (Simulated)", cpu[0].HardwareName);
        Assert.Single(gpu.Select(sensor => sensor.HardwareId).Distinct());
        Assert.Equal(sensors.Count, sensors.Select(sensor => sensor.Id).Distinct().Count());

        var metrics = sensors.Where(sensor => sensor.MetricKey is not null).Select(sensor => sensor.MetricKey).ToHashSet();

        foreach (var metric in new[]
        {
            WellKnownMetrics.CpuLoad, WellKnownMetrics.CpuPower, WellKnownMetrics.CpuTemperature, WellKnownMetrics.CpuClock,
            WellKnownMetrics.GpuLoad, WellKnownMetrics.GpuTemperature, WellKnownMetrics.GpuHotSpot, WellKnownMetrics.GpuClock,
            WellKnownMetrics.GpuPower, WellKnownMetrics.GpuVramUsed,
        })
        {
            Assert.Contains(metric, metrics);
        }

        var temperature = sensors.Single(sensor => sensor.MetricKey == WellKnownMetrics.GpuTemperature);
        Assert.Equal(("temperature", "°C", true), (temperature.Type, temperature.Unit, temperature.LoggedByDefault));
    }

    [Fact]
    public async Task The_thread_loads_of_a_hybrid_processor_carry_their_core_type()
    {
        var sensors = await _source.GetSensorsAsync();

        var loads = sensors.Where(sensor => sensor.Type == "load" && sensor.Topology is not null).ToList();

        // The simulated 14900K: eight P-cores followed by sixteen E-cores.
        Assert.Equal(8, loads.Count(sensor => sensor.Topology!.CoreType == "P"));
        Assert.Equal(16, loads.Count(sensor => sensor.Topology!.CoreType == "E"));
        Assert.Equal(Enumerable.Range(1, 24), loads.Select(sensor => sensor.Topology!.Core).Order());
    }

    [Fact]
    public async Task A_read_updates_only_the_hardware_that_holds_a_requested_sensor()
    {
        var sensors = await _source.GetSensorsAsync();
        var gpuTemperature = sensors.Single(sensor => sensor.MetricKey == WellKnownMetrics.GpuTemperature).Id;
        var cpuPower = sensors.Single(sensor => sensor.MetricKey == WellKnownMetrics.CpuPower).Id;
        var cpu = _computer!.Hardware.Single(hardware => hardware.HardwareType == HardwareType.Cpu);
        var cpuSensor = cpu.Sensors.Single(sensor => sensor.Identifier.ToString() == cpuPower);

        var samples = await _source.ReadAsync([gpuTemperature, "/gone/0/load/0"]);

        Assert.Equal(new[] { gpuTemperature, "/gone/0/load/0" }, samples.Select(sample => sample.SensorId));
        Assert.InRange(samples[0].Value!.Value, 0, 150);
        Assert.Null(samples[1].Value);

        // The processor was not asked for, so it was not updated.
        Assert.Null(cpuSensor.Value);

        var cpuSamples = await _source.ReadAsync([cpuPower]);

        Assert.NotNull(cpuSamples[0].Value);
        Assert.NotNull(cpuSensor.Value);
    }

    [Fact]
    public async Task Values_arrive_as_the_decimals_the_hardware_reported()
    {
        var sensors = await _source.GetSensorsAsync();
        var id = sensors.First(sensor => sensor.MetricKey == WellKnownMetrics.GpuVramUsed).Id;

        var value = (await _source.ReadAsync([id]))[0].Value!.Value;

        // The hardware reports a float. 71.3f widened plainly would be 71.30000305 and not the 71.3 the float
        // reads as. How many digits that takes is the reading's own matter: nine at most, not always fewer.
        Assert.Equal(double.Parse(((float)value).ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture), value);
    }

    [Fact]
    public async Task A_device_that_fails_has_no_values_until_it_can_be_read_again_and_is_logged_once()
    {
        Device failing = new("failing"), other = new("other");
        var log = new Lines();
        await using var source = new LhmTelemetrySource(
            config =>
            {
                var computer = new Computer(new SimulationConfiguration { Mode = SimulationMode.Enabled }, config);
                Groups(computer).Add(new Devices(failing, other));

                return computer;
            },
            _pawnIo,
            logger: log);
        var ids = (await source.GetSensorsAsync()).Where(sensor => sensor.HardwareName is "failing" or "other").Select(sensor => sensor.Id).ToList();
        Assert.Equal(2, ids.Count);

        async Task<double?[]> Read() => [.. (await source.ReadAsync(ids)).Select(sample => sample.Value)];

        Assert.Equal([1, 1], await Read());

        // The device keeps the value of the read before, which is not one of now.
        failing.Fails = true;
        Assert.Equal([null, 2], await Read());
        Assert.Equal([null, 3], await Read());
        Assert.Single(log.Warnings, line => line.Contains("failing"));

        failing.Fails = false;
        Assert.Equal([2, 4], await Read());

        // A second failure is news again.
        failing.Fails = true;
        Assert.Equal([null, 5], await Read());
        Assert.Equal(2, log.Warnings.Count);
    }

    [Fact]
    public void Privileged_access_says_why_it_is_missing()
    {
        Assert.True(_source.LowLevelAvailability.IsAvailable);

        _pawnIo.IsDeviceAvailable = false;

        // Not running yet, but shipped: it is installed and started by the first sensor that needs it.
        Assert.True(_source.LowLevelAvailability.IsAvailable);

        _pawnIo.IsPackagePresent = false;
        Assert.Contains("package is missing", _source.LowLevelAvailability.Reason);

        var unelevated = new LhmTelemetrySource(_ => throw new InvalidOperationException("No hardware here."), _pawnIo, () => false);
        Assert.Contains("administrator rights", unelevated.LowLevelAvailability.Reason);
    }

    [Fact]
    public async Task A_driver_that_did_not_start_with_the_detection_is_reported()
    {
        _pawnIo.IsDeviceAvailable = false;
        await _source.GetSensorsAsync();

        Assert.Contains("could not be started", _source.LowLevelAvailability.Reason);
    }

    [Fact]
    public void The_footer_names_the_driver_package()
    {
        Assert.Equal("LibreHardwareMonitor · PawnIO 2.2.0", _source.Description);
    }

    [Fact]
    public async Task After_disposal_nothing_reads_the_hardware()
    {
        await _source.GetSensorsAsync();
        await _source.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await _source.ReadAsync(["any"]));
    }

    // The library has no way to add a device of one's own, and the copy of it here stays as it is.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_groups")]
    private static extern ref List<IGroup> Groups(Computer computer);

    private sealed class Devices(params IHardware[] devices) : IGroup
    {
        public IReadOnlyList<IHardware> Hardware => devices;

        public string GetReport() => string.Empty;

        public void Close()
        {
        }
    }

    /// <summary>A device with one sensor, which counts how often it was read.</summary>
    private sealed class Device : Hardware.Hardware
    {
        private readonly Sensor _reads;

        public Device(string name)
            : base(name, new Identifier("test", name), new NoSettings())
        {
            _reads = new Sensor("Reads", 0, SensorType.Load, this, _settings);
            ActivateSensor(_reads);
        }

        public bool Fails { get; set; }

        public override HardwareType HardwareType => HardwareType.Cpu;

        public override void Update() =>
            _reads.Value = Fails ? throw new InvalidOperationException("The driver does not answer.") : (_reads.Value ?? 0) + 1;
    }

    private sealed class NoSettings : ISettings
    {
        public bool Contains(string name) => false;

        public void SetValue(string name, string value)
        {
        }

        public string GetValue(string name, string value) => value;

        public void Remove(string name)
        {
        }
    }

    private sealed class Lines : ILogger<LhmTelemetrySource>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }

    private sealed class FakePawnIo : IPawnIoProbe
    {
        public bool IsDeviceAvailable { get; set; } = true;

        public bool IsPackagePresent { get; set; } = true;

        public string? PackageVersion { get; set; } = "2.2.0.0";
    }
}
