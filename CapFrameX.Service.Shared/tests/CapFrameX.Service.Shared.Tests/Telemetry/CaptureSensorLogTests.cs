using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Telemetry;

/// <summary>
/// The sensor log of a capture on the real hub, a counting source and a fake clock: what is read
/// for a capture and when, what it gets back, and that nothing is read on once it has stopped.
/// </summary>
public sealed class CaptureSensorLogTests : IAsyncLifetime
{
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(5);

    private static readonly SensorDescriptor GpuTemp = new("/gpu/0/temperature/0", "GPU Core", "RTX", "°C", "gpu.temp")
    {
        HardwareId = "/gpu/0",
        HardwareKind = SensorHardwareKinds.Gpu,
        Type = "temperature",
        LoggedByDefault = true,
    };

    private static readonly SensorDescriptor GpuFan = new("/gpu/0/fan/0", "GPU Fan", "RTX", "RPM")
    {
        HardwareId = "/gpu/0",
        HardwareKind = SensorHardwareKinds.Gpu,
        Type = "fan",
    };

    private static readonly SensorDescriptor CpuPower = new("/cpu/0/power/0", "CPU Package", "Core Ultra", "W", "cpu.power")
    {
        HardwareId = "/cpu/0",
        HardwareKind = SensorHardwareKinds.Cpu,
        Type = "power",
        LoggedByDefault = true,
    };

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly RecordingPublisher _events = new();
    private readonly DemandRegistry _demand;
    private readonly FakeTelemetrySource _source;
    private SensorSettingsDto _settings = new(250, new Dictionary<string, bool>());
    private readonly SensorHub _hub;
    private readonly CaptureSensorLog _log;
    private int _hubsAskedFor;

    public CaptureSensorLogTests()
    {
        _demand = new DemandRegistry(_time, Grace);
        _source = new FakeTelemetrySource(_time, GpuTemp, GpuFan, CpuPower);
        _hub = new SensorHub(_source, _demand, _events, () => _settings, _time);

        _log = new CaptureSensorLog(
            () =>
            {
                _hubsAskedFor++;

                return _hub;
            },
            _demand,
            _time);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _log.DisposeAsync();
        await _hub.DisposeAsync();
        _demand.Dispose();
    }

    /// <summary>The clock's now, in the seconds the frames of a capture are timed in.</summary>
    private double Now => _time.GetTimestamp() / (double)_time.TimestampFrequency;

    /// <summary>Lets time pass in small steps, so every read inside carries its own time.</summary>
    private void Run(TimeSpan duration)
    {
        var step = TimeSpan.FromMilliseconds(50);

        for (var passed = TimeSpan.Zero; passed < duration; passed += step)
        {
            _time.Advance(duration - passed < step ? duration - passed : step);
        }
    }

    [Fact]
    public async Task The_log_alone_opens_nothing_and_getting_ready_reads_no_value()
    {
        Run(TimeSpan.FromMinutes(1));

        // Created with the capture, used with the first capture that logs sensors.
        Assert.Equal(0, _hubsAskedFor);
        Assert.Equal(0, _source.Enumerations);

        await _log.PrepareAsync();
        await _log.PrepareAsync();
        Run(TimeSpan.FromMinutes(1));

        Assert.Equal(1, _source.Enumerations);
        Assert.Empty(_source.Reads);
        Assert.False(_hub.IsPolling);
        Assert.False(_log.IsRecording);
    }

    [Fact]
    public async Task A_start_reads_the_logged_sensors_at_once_and_then_at_the_polling_interval()
    {
        await _log.StartAsync();

        Assert.True(_log.IsRecording);
        Assert.Single(_source.Reads);

        Run(TimeSpan.FromSeconds(1));

        Assert.Equal(5, _source.Reads.Count);

        // The fan is not logged, so a capture does not read it.
        Assert.All(_source.Reads, read => Assert.Equal(new[] { CpuPower.Id, GpuTemp.Id }, read.Order(StringComparer.Ordinal)));
    }

    [Fact]
    public async Task A_stop_returns_the_reads_of_the_run_on_its_time_line_and_the_reading_ends()
    {
        var started = Now;

        await _log.StartAsync();
        Run(TimeSpan.FromSeconds(2));

        // The run's first frame started 100 ms after the capture and its last one 1.5 s later.
        var result = await _log.StopAsync(new CaptureSensorWindow(started + 0.1, 1.5));

        Assert.Null(result.Problem);
        Assert.False(_log.IsRecording);

        var data = result.Data!;
        Assert.Equal(new[] { 0.15, 0.4, 0.65, 0.9, 1.15, 1.4 }, data.MeasureTime.Values);
        Assert.Equal(new[] { 0.15, 0.25, 0.25, 0.25, 0.25, 0.25 }, data.BetweenMeasureTime.Values);

        // The source answers with the number of the read: the second to the seventh are the run's.
        Assert.Equal(new double[] { 2, 3, 4, 5, 6, 7 }, data[GpuTemp.Id].Values);
        Assert.Equal(new double[] { 2, 3, 4, 5, 6, 7 }, data[CpuPower.Id].Values);
        Assert.Equal(("GPU Core", "Temperature"), (data[GpuTemp.Id].Name, data[GpuTemp.Id].Type));

        // Nothing else needs the sensors: after the grace period they are not read any more.
        var reads = _source.Reads.Count;
        Run(Grace + TimeSpan.FromSeconds(5));

        Assert.False(_hub.IsPolling);
        Assert.InRange(_source.Reads.Count - reads, 0, (int)(Grace.TotalSeconds * 4) + 1);
    }

    [Fact]
    public async Task A_sensor_the_view_shows_is_read_once_and_only_the_logged_ones_are_kept()
    {
        var view = (await _hub.Acquire(new SensorLeaseRequest([GpuFan.Id, GpuTemp.Id]))).Lease!;
        var started = Now;

        await _log.StartAsync();
        Run(TimeSpan.FromSeconds(1));

        var data = (await _log.StopAsync(new CaptureSensorWindow(started, 1))).Data!;

        // One read per tick for the view and the capture together.
        Assert.All(_source.Reads.Skip(1), read => Assert.Equal(3, read.Count));
        Assert.Equal(new[] { GpuTemp.Id, CpuPower.Id }, data.Keys.Skip(2));

        // The view goes on without the capture.
        Run(Grace + TimeSpan.FromSeconds(1));

        Assert.True(_hub.IsPolling);
        Assert.Equal(new[] { GpuFan.Id, GpuTemp.Id }, _hub.ActiveSensorIds.Order(StringComparer.Ordinal));
        Assert.True(_hub.Release(view.Id));
    }

    [Fact]
    public async Task A_capture_longer_than_the_hubs_history_keeps_every_read()
    {
        var started = Now;

        await _log.StartAsync();
        Run(TimeSpan.FromMinutes(12));

        var data = (await _log.StopAsync(new CaptureSensorWindow(started, 12 * 60))).Data!;
        var times = data.MeasureTime.Values;

        // Four reads a second for twelve minutes, and the one at the start.
        Assert.Equal(12 * 60 * 4 + 1, times.Count);
        Assert.Equal(0, times.First!.Value);
        Assert.Equal(720, times.Last!.Value);
        Assert.Equal(times.Count, data[GpuTemp.Id].Values.Count);

        // The hub itself keeps ten minutes.
        Assert.True(_hub.History([GpuTemp.Id], 3600).Times.Count < times.Count);
    }

    [Fact]
    public async Task Without_a_logged_sensor_nothing_is_read_and_the_capture_is_told()
    {
        _settings = _settings with
        {
            Logged = new Dictionary<string, bool> { [GpuTemp.Id] = false, [CpuPower.Id] = false },
        };

        var started = Now;

        await _log.StartAsync();
        Run(TimeSpan.FromSeconds(1));

        var result = await _log.StopAsync(new CaptureSensorWindow(started, 1));

        Assert.Null(result.Data);
        Assert.Equal("No sensor is selected for logging.", result.Problem);
        Assert.Empty(_source.Reads);
        Assert.False(_hub.IsPolling);
    }

    [Fact]
    public async Task A_machine_without_sensors_says_why_the_capture_has_none()
    {
        _source.Availability = PlatformAvailability.Unavailable("This machine has no sensors.");

        var started = Now;

        await _log.StartAsync();
        Run(TimeSpan.FromSeconds(1));

        var result = await _log.StopAsync(new CaptureSensorWindow(started, 1));

        Assert.Null(result.Data);
        Assert.Equal("This machine has no sensors.", result.Problem);
        Assert.Empty(_source.Reads);
    }

    [Fact]
    public async Task Sensors_that_gave_nothing_during_the_run_leave_the_capture_without_sensor_data()
    {
        _source.Value = (_, _) => null;

        var started = Now;

        await _log.StartAsync();
        Run(TimeSpan.FromSeconds(1));

        var result = await _log.StopAsync(new CaptureSensorWindow(started, 1));

        Assert.Null(result.Data);
        Assert.Equal("No sensor gave a value during the capture.", result.Problem);
    }

    [Fact]
    public async Task A_capture_that_came_to_nothing_only_stops_the_reading()
    {
        await _log.StartAsync();
        Run(TimeSpan.FromSeconds(1));

        var result = await _log.StopAsync(null);

        Assert.Same(CaptureSensorLogResult.None, result);
        Assert.False(_log.IsRecording);

        Run(Grace + TimeSpan.FromSeconds(1));

        Assert.False(_hub.IsPolling);
    }

    [Fact]
    public async Task A_stop_without_a_start_has_nothing_to_say()
    {
        var result = await _log.StopAsync(new CaptureSensorWindow(Now, 1));

        Assert.Same(CaptureSensorLogResult.None, result);
        Assert.Equal(0, _hubsAskedFor);
    }

    [Fact]
    public async Task A_start_without_a_stop_does_not_leave_the_sensors_being_read()
    {
        await _log.StartAsync();
        Run(TimeSpan.FromSeconds(1));

        // The capture before never asked for its values.
        var started = Now;
        await _log.StartAsync();
        Run(TimeSpan.FromSeconds(1));

        var data = (await _log.StopAsync(new CaptureSensorWindow(started, 1))).Data!;

        // Only the second capture's reads, and with it the last lease is gone.
        Assert.Equal(5, data.MeasureTime.Values.Count);

        Run(Grace + TimeSpan.FromSeconds(1));

        Assert.False(_hub.IsPolling);
    }

    [Fact]
    public async Task Values_that_begin_well_into_the_run_are_said_to()
    {
        // The hardware was still being found when the capture started.
        var started = Now;
        Run(TimeSpan.FromSeconds(3));

        await _log.StartAsync();
        Run(TimeSpan.FromSeconds(7));

        var result = await _log.StopAsync(new CaptureSensorWindow(started, 10));

        Assert.NotNull(result.Data);
        Assert.Equal("Sensor values begin 3.0 s into the capture.", result.Problem);
    }

    [Fact]
    public async Task A_long_polling_interval_is_not_a_late_start()
    {
        _settings = _settings with { PollingIntervalMs = 5000 };

        var started = Now;

        await _log.StartAsync();
        Run(TimeSpan.FromSeconds(20));

        var result = await _log.StopAsync(new CaptureSensorWindow(started + 0.1, 19));

        Assert.Equal(new[] { 4.9, 9.9, 14.9 }, result.Data!.MeasureTime.Values);
        Assert.Null(result.Problem);
    }

    [Fact]
    public async Task A_read_that_fails_leaves_a_gap_and_not_the_end_of_the_log()
    {
        var started = Now;

        await _log.StartAsync();
        Run(TimeSpan.FromMilliseconds(500));

        _source.Failure = new IOException("The driver did not answer.");
        Run(TimeSpan.FromMilliseconds(500));

        _source.Failure = null;
        Run(TimeSpan.FromMilliseconds(500));

        var data = (await _log.StopAsync(new CaptureSensorWindow(started, 1.5))).Data!;

        Assert.Equal(new[] { 0, 0.25, 0.5, 1.25, 1.5 }, data.MeasureTime.Values);
        Assert.Equal(new[] { 0, 0.25, 0.25, 0.75, 0.25 }, data.BetweenMeasureTime.Values);
    }

    [Fact]
    public async Task Disposing_the_log_lets_go_of_the_sensors()
    {
        await _log.StartAsync();
        await _log.DisposeAsync();

        Run(Grace + TimeSpan.FromSeconds(1));

        Assert.False(_hub.IsPolling);
        Assert.False(_log.IsRecording);
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await _log.StartAsync());
    }

    [Fact]
    public async Task A_start_that_fails_leaves_the_log_not_recording()
    {
        // The service is shutting down: the registry no longer hands out leases.
        _demand.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await _log.StartAsync());

        Assert.False(_log.IsRecording);
        Assert.Same(CaptureSensorLogResult.None, await _log.StopAsync(new CaptureSensorWindow(Now, 1)));
        Assert.Empty(_source.Reads);
    }
}
