using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Telemetry;

/// <summary>
/// The hub's promise is on-demand operation (architecture plan 8.1): no lease, no read. These
/// tests count the reads of a fake source on a fake clock, so "nothing is polled while the view is
/// closed" is something a test fails on rather than a sentence in a plan.
/// </summary>
public sealed class SensorHubTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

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

    private static readonly SensorDescriptor PowerLimit = new("/cpu/0/factor/0", "Limit PL1", "Core Ultra", "")
    {
        HardwareId = "/cpu/0",
        HardwareKind = SensorHardwareKinds.Cpu,
        Type = "factor",
    };

    private readonly FakeTimeProvider _time = new(Start);
    private readonly RecordingPublisher _events = new();
    private readonly DemandRegistry _demand;
    private readonly FakeTelemetrySource _source;
    private SensorSettingsDto _settings = new(250, new Dictionary<string, bool>());
    private readonly SensorHub _hub;

    public SensorHubTests()
    {
        _demand = new DemandRegistry(_time, Grace);
        _source = new FakeTelemetrySource(_time, GpuTemp, GpuFan, CpuPower);
        _hub = new SensorHub(_source, _demand, _events, () => _settings, _time);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _hub.DisposeAsync();
        _demand.Dispose();
    }

    /// <summary>
    /// Lets time pass the way it does: in small steps. <see cref="FakeTimeProvider.Advance"/> sets
    /// the clock to the end first and fires the timers after, so every read inside one large
    /// advance would carry the same time.
    /// </summary>
    private void Run(TimeSpan duration)
    {
        var step = TimeSpan.FromMilliseconds(50);

        for (var passed = TimeSpan.Zero; passed < duration; passed += step)
        {
            _time.Advance(duration - passed < step ? duration - passed : step);
        }
    }

    /// <summary>When the snapshots were taken, in milliseconds since the start.</summary>
    private IEnumerable<double> SnapshotTimes => Snapshots.Select(snapshot => (snapshot.Timestamp - Start).TotalMilliseconds);

    private IEnumerable<SensorSnapshotDto> Snapshots => _events.Payloads<SensorSnapshotDto>(BridgeEventTypes.SensorsSnapshot);

    [Fact]
    public async Task Nothing_is_read_while_nobody_holds_a_lease()
    {
        // Asking for the catalogue opens the hardware list, but reads no value.
        var catalog = await _hub.GetCatalogAsync();
        Run(TimeSpan.FromMinutes(1));

        Assert.Equal(3, catalog.Devices.Sum(device => device.Sensors.Count));
        Assert.Empty(_source.Reads);
        Assert.False(_hub.IsPolling);
        Assert.Empty(_events.Events);
    }

    [Fact]
    public async Task A_lease_reads_at_once_and_then_at_every_interval()
    {
        var result = await _hub.Acquire(new SensorLeaseRequest());

        Assert.NotNull(result.Lease);
        Assert.Equal(3, result.Lease!.SensorCount);
        Assert.Single(_source.Reads);
        Assert.Single(Snapshots);

        Run(TimeSpan.FromSeconds(1));

        Assert.Equal(5, _source.Reads.Count);
        Assert.True(_hub.IsPolling);
        Assert.Equal(TimeSpan.FromMilliseconds(250), _hub.PollingInterval);
        Assert.All(_source.Reads, read => Assert.Equal(3, read.Count));
    }

    [Fact]
    public async Task Who_wants_every_sensor_does_not_wake_one_that_is_read_only_when_chosen()
    {
        var controller = new SensorDescriptor("/lpc/ec/temperature/0", "Mainboard T Sensor", "Embedded Controller", "°C")
        {
            HardwareId = "/lpc/ec",
            HardwareKind = SensorHardwareKinds.Motherboard,
            Type = "temperature",
            OnlyWhenChosen = true,
        };
        var source = new FakeTelemetrySource(_time, GpuTemp, controller);
        await using var hub = new SensorHub(source, _demand, _events, () => _settings, _time);

        // The live view asks for all of them.
        Assert.NotNull((await hub.Acquire(new SensorLeaseRequest())).Lease);
        Run(TimeSpan.FromSeconds(1));
        Assert.All(source.Reads, read => Assert.Equal([GpuTemp.Id], read));
        Assert.DoesNotContain(Snapshots.Last().Values, value => value.Id == controller.Id);

        // The overlay shows it: now it is read, and the view has its value too.
        using (_demand.Acquire(DemandKeys.Sensor(controller.Id)))
        {
            Run(TimeSpan.FromSeconds(1));
            Assert.Equal(2, source.Reads[^1].Count);
            Assert.Contains(Snapshots.Last().Values, value => value.Id == controller.Id);
        }

        // Somebody asks for it by name.
        Run(Grace + TimeSpan.FromSeconds(1));
        Assert.DoesNotContain(controller.Id, hub.ActiveSensorIds);
        Assert.NotNull((await hub.Acquire(new SensorLeaseRequest([controller.Id]))).Lease);
        Assert.Contains(controller.Id, hub.ActiveSensorIds);
    }

    [Fact]
    public async Task Nothing_is_read_after_the_view_lets_go()
    {
        var lease = (await _hub.Acquire(new SensorLeaseRequest())).Lease!;
        Run(TimeSpan.FromSeconds(1));

        Assert.True(_hub.Release(lease.Id));

        // The registry's grace period keeps the sensors warm for a view that comes straight back.
        Run(Grace);
        var readsAtStop = _source.Reads.Count;
        var eventsAtStop = _events.Events.Count;

        Run(TimeSpan.FromMinutes(5));

        Assert.False(_hub.IsPolling);
        Assert.Equal(readsAtStop, _source.Reads.Count);
        Assert.Equal(eventsAtStop, _events.Events.Count);
        Assert.Empty(_hub.ActiveSensorIds);
        Assert.Empty(_hub.History(null, 600).Times);
    }

    [Fact]
    public async Task A_lease_nobody_renews_runs_out_and_the_reading_stops()
    {
        await _hub.Acquire(new SensorLeaseRequest());

        Run(SensorHub.LeaseLifetime + Grace);
        var reads = _source.Reads.Count;
        Run(TimeSpan.FromMinutes(1));

        Assert.False(_hub.IsPolling);
        Assert.Equal(reads, _source.Reads.Count);
    }

    [Fact]
    public async Task A_renewed_lease_keeps_the_reading_going()
    {
        var lease = (await _hub.Acquire(new SensorLeaseRequest())).Lease!;

        for (var renewal = 0; renewal < 6; renewal++)
        {
            Run(TimeSpan.FromSeconds(20));
            Assert.NotNull(_hub.Renew(lease.Id).Lease);
        }

        Assert.True(_hub.IsPolling);
        Assert.Null(_hub.Renew("unknown").Lease);
    }

    [Fact]
    public async Task Snapshots_come_once_a_second_however_fast_the_sensors_are_read()
    {
        _settings = _settings with { PollingIntervalMs = 100 };
        await _hub.Acquire(new SensorLeaseRequest());

        Run(TimeSpan.FromSeconds(5));

        Assert.Equal(51, _source.Reads.Count);
        Assert.Equal(new double[] { 0, 1000, 2000, 3000, 4000, 5000 }, SnapshotTimes);
    }

    [Fact]
    public async Task A_snapshot_that_came_late_does_not_push_back_the_ones_after_it()
    {
        // A machine whose sensors take longer to read than the interval lasts: a read misses its
        // tick now and then, and the reads come 500 and 260 ms apart.
        _settings = _settings with { PollingIntervalMs = SensorHub.MaximumPollingIntervalMs };
        await _hub.Acquire(new SensorLeaseRequest());

        foreach (var at in new[] { 500, 760, 1260, 1760, 2020, 2520, 3020, 3520, 3980 })
        {
            _time.Advance(TimeSpan.FromMilliseconds(at) - (_time.GetUtcNow() - Start));
            await _hub.ReadNowAsync();
        }

        Assert.Equal(new double[] { 0, 1260, 2020, 3020, 3980 }, SnapshotTimes);
    }

    [Fact]
    public async Task Where_the_sensors_are_read_less_often_every_read_is_a_snapshot()
    {
        _settings = _settings with { PollingIntervalMs = 2000 };
        await _hub.Acquire(new SensorLeaseRequest());

        Run(TimeSpan.FromSeconds(6));

        Assert.Equal(new double[] { 0, 2000, 4000, 6000 }, SnapshotTimes);

        // One reading in the last two seconds: shown as it is.
        Assert.All(Snapshots.Last().Values, value => Assert.Equal(4, value.Value));
    }

    [Fact]
    public async Task A_state_is_shown_as_it_was_read_last_and_not_as_the_mean_of_two_states()
    {
        var source = new FakeTelemetrySource(_time, GpuTemp, PowerLimit);
        await using var hub = new SensorHub(source, _demand, _events, () => _settings, _time);
        await hub.Acquire(new SensorLeaseRequest());

        Run(TimeSpan.FromSeconds(2));

        // Read n gives n, and the last eight of nine are in the last two seconds.
        var values = Snapshots.Last().Values.ToDictionary(value => value.Id, value => value.Value);
        Assert.Equal(9, values[PowerLimit.Id]);
        Assert.Equal(5.5, values[GpuTemp.Id]);
        Assert.Equal(new double?[] { 1, 5, 9 }, Assert.Single(hub.History([PowerLimit.Id], 30).Series).Values);
    }

    [Fact]
    public async Task A_snapshot_carries_calm_values_and_the_statistics_of_every_leased_window()
    {
        // Read n gives n, so the window statistics can be worked out by hand.
        await _hub.Acquire(new SensorLeaseRequest([GpuTemp.Id], WindowSeconds: 1));
        await _hub.Acquire(new SensorLeaseRequest([GpuTemp.Id, CpuPower.Id], WindowSeconds: 120));

        Run(TimeSpan.FromSeconds(2));

        var snapshot = Snapshots.Last();
        var latest = _source.Reads.Count;

        Assert.Equal(new[] { CpuPower.Id, GpuTemp.Id }, snapshot.Values.Select(value => value.Id));

        // The eight reads of the last two seconds; the one two seconds ago is over.
        Assert.All(snapshot.Values, value => Assert.Equal(latest - 3.5, value.Value));
        Assert.Equal(new[] { 1, 120 }, snapshot.Windows.Select(window => window.Seconds));

        // One second at 250 ms holds the latest five reads; two minutes hold all of them.
        var short_ = snapshot.Windows[0].Statistics.Single(item => item.Id == GpuTemp.Id);
        Assert.Equal(latest - 4, short_.Minimum);
        Assert.Equal(latest - 2, short_.Average);
        Assert.Equal(latest, short_.Maximum);

        var long_ = snapshot.Windows[1].Statistics.Single(item => item.Id == CpuPower.Id);

        // CPU power joined with the second lease, at the second read.
        Assert.Equal(2, long_.Minimum);
        Assert.Equal(latest, long_.Maximum);
        Assert.Equal(250, snapshot.IntervalMs);
    }

    [Fact]
    public async Task Another_consumer_keeps_the_sensors_read_without_putting_anything_on_the_event_stream()
    {
        // What a capture that logs sensors does: a registry lease, no view.
        using var capture = _demand.Acquire(DemandKeys.Sensor(CpuPower.Id));
        Run(TimeSpan.FromSeconds(1));

        Assert.Equal(4, _source.Reads.Count);
        Assert.All(_source.Reads, read => Assert.Equal(new[] { CpuPower.Id }, read));
        Assert.Empty(_events.Events);
        Assert.Equal(4, _hub.Statistics(CpuPower.Id, TimeSpan.FromMinutes(1)).Count);
    }

    [Fact]
    public async Task A_new_polling_interval_applies_from_the_next_read()
    {
        await _hub.Acquire(new SensorLeaseRequest());
        Run(TimeSpan.FromMilliseconds(250));

        _settings = _settings with { PollingIntervalMs = 1000 };
        Run(TimeSpan.FromMilliseconds(250));
        var reads = _source.Reads.Count;

        Run(TimeSpan.FromSeconds(3));

        Assert.Equal(TimeSpan.FromSeconds(1), _hub.PollingInterval);
        Assert.Equal(reads + 3, _source.Reads.Count);
    }

    [Fact]
    public async Task A_lease_reads_only_the_sensors_it_names_that_the_catalogue_knows()
    {
        var lease = (await _hub.Acquire(new SensorLeaseRequest([GpuFan.Id, "/gone/0/load/0"]))).Lease!;

        Assert.Equal(1, lease.SensorCount);
        Assert.Equal(new[] { GpuFan.Id }, _source.Reads.Single());
    }

    [Fact]
    public async Task A_window_longer_than_the_history_is_refused()
    {
        var result = await _hub.Acquire(new SensorLeaseRequest(WindowSeconds: 3600));

        Assert.Null(result.Lease);
        Assert.Contains("windowSeconds", result.Error);
        Assert.Empty(_source.Reads);
    }

    [Fact]
    public async Task Without_telemetry_no_lease_is_taken_and_nothing_is_read()
    {
        _source.Availability = PlatformAvailability.Unavailable("No driver.");

        var result = await _hub.Acquire(new SensorLeaseRequest());
        var catalog = await _hub.GetCatalogAsync();

        Assert.Null(result.Lease);
        Assert.Equal("No driver.", result.Error);
        Assert.Equal("unavailable", catalog.Telemetry.State);
        Assert.Equal("No driver.", catalog.Telemetry.Reason);
        Assert.Empty(catalog.Devices);
        Assert.Empty(_source.Reads);
        Assert.Equal(0, _source.Enumerations);
    }

    [Fact]
    public async Task A_failing_read_does_not_stop_the_reading()
    {
        await _hub.Acquire(new SensorLeaseRequest());
        _source.Failure = new InvalidOperationException("The driver went away.");
        Run(TimeSpan.FromSeconds(1));

        _source.Failure = null;
        var reads = _source.Reads.Count;
        Run(TimeSpan.FromSeconds(1));

        Assert.True(_hub.IsPolling);
        Assert.Equal(reads + 4, _source.Reads.Count);
    }

    [Fact]
    public async Task The_history_answers_the_charts_of_a_window()
    {
        await _hub.Acquire(new SensorLeaseRequest());
        Run(TimeSpan.FromSeconds(10));

        var history = _hub.History([GpuTemp.Id], 2);

        // Two seconds back from the latest read, a point a second, both ends included.
        Assert.Equal(new long[] { 0, 1000, 2000 }, history.Times.Select(time => time - history.Times[0]));
        var series = Assert.Single(history.Series);
        Assert.Equal(GpuTemp.Id, series.Id);

        // They are the snapshots the view had, or would have had.
        Assert.Equal(
            Snapshots.TakeLast(3).Select(snapshot => snapshot.Values.Single(value => value.Id == GpuTemp.Id).Value),
            series.Values);
    }

    [Fact]
    public async Task The_logged_sensors_follow_the_defaults_until_the_user_changes_them()
    {
        Assert.Equal(new[] { GpuTemp.Id, CpuPower.Id }, await _hub.GetLoggedSensorIdsAsync());

        _settings = _settings with
        {
            Logged = new Dictionary<string, bool> { [GpuTemp.Id] = false, [GpuFan.Id] = true },
        };

        Assert.Equal(new[] { GpuFan.Id, CpuPower.Id }, await _hub.GetLoggedSensorIdsAsync());

        var catalog = await _hub.GetCatalogAsync();
        var fan = catalog.Devices.SelectMany(device => device.Sensors).Single(sensor => sensor.Id == GpuFan.Id);

        Assert.True(fan.Logged);
        Assert.False(fan.LoggedByDefault);
    }

    [Fact]
    public async Task Refreshing_asks_the_source_again_and_announces_the_hardware()
    {
        await _hub.GetCatalogAsync();
        _source.Sensors = [CpuPower];

        var catalog = await _hub.RefreshAsync();

        Assert.Equal(2, _source.Enumerations);
        Assert.Equal("/cpu/0", Assert.Single(catalog.Devices).Id);
        Assert.Single(_events.Payloads<SensorsResponse>(BridgeEventTypes.SensorsDeviceChanged));
    }

    [Fact]
    public void A_listener_hears_every_read_with_the_time_on_the_clock_the_frames_are_timed_on()
    {
        var heard = new List<SensorReadings>();
        var listener = _hub.AddReadListener(heard.Add);

        // Listening is no demand: nothing is read for a listener alone.
        Run(TimeSpan.FromSeconds(1));
        Assert.Empty(heard);

        var started = _time.GetTimestamp();
        using var lease = _demand.Acquire(DemandKeys.Sensor(GpuTemp.Id));
        Run(TimeSpan.FromSeconds(1));

        Assert.Equal(4, heard.Count);
        Assert.Equal(
            new[] { 0.25, 0.5, 0.75, 1.0 },
            heard.Select(read => (read.Timestamp - started) / (double)_time.TimestampFrequency));
        Assert.All(heard, read => Assert.Equal(GpuTemp.Id, Assert.Single(read.Samples).SensorId));
        Assert.Equal(_time.GetUtcNow(), heard[^1].At);

        listener.Dispose();
        Run(TimeSpan.FromSeconds(1));

        Assert.Equal(4, heard.Count);
    }

    [Fact]
    public async Task A_listener_that_fails_does_not_stop_the_reads_or_the_other_listeners()
    {
        var heard = 0;
        using var failing = _hub.AddReadListener(_ => throw new InvalidOperationException("A listener's own fault."));
        using var counting = _hub.AddReadListener(_ => heard++);

        var result = await _hub.Acquire(new SensorLeaseRequest());
        Run(TimeSpan.FromSeconds(1));

        Assert.NotNull(result.Lease);
        Assert.Equal(5, heard);
        Assert.Equal(2, Snapshots.Count());
    }
}
