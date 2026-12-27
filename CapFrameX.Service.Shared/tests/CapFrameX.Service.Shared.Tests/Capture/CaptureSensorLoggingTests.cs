using CapFrameX.Data.Session.Classes;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Shared.Tests.Telemetry;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Capture;

/// <summary>
/// A capture and its sensors: when the capture tells the sensor log what, and what a finished run
/// carries. The first half watches the calls on a log that only counts; the second runs the real
/// log on the real hub, so the run's sensor values are the ones a source was read for.
/// </summary>
public sealed class CaptureSensorLoggingTests : IAsyncLifetime
{
    private const int GamePid = 4242;

    private static readonly SensorDescriptor GpuLoad = new("/gpu-nvidia/0/load/0", "GPU Core", "RTX A2000", "%", "gpu.load")
    {
        HardwareId = "/gpu-nvidia/0",
        HardwareKind = SensorHardwareKinds.Gpu,
        Type = "load",
        LoggedByDefault = true,
    };

    private static readonly SensorDescriptor CpuPower = new("/intelcpu/0/power/0", "CPU Package", "Core i5-12600HX", "W", "cpu.power")
    {
        HardwareId = "/intelcpu/0",
        HardwareKind = SensorHardwareKinds.Cpu,
        Type = "power",
        LoggedByDefault = true,
    };

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 16, 10, 0, TimeSpan.Zero));
    private readonly DemandRegistry _demand;
    private readonly FakeFrameSource _source;
    private readonly FakeCaptureSettings _settings = new();
    private readonly RecordingEvents _events = new();
    private readonly RecordingWriter _writer = new();
    private readonly ProcessCatalog _catalog = new([], new Dictionary<string, string?>());
    private readonly CaptureProcessList _list;
    private readonly RunHistory _history;
    private readonly List<IAsyncDisposable> _owned = [];
    private IDisposable? _lease;

    public CaptureSensorLoggingTests()
    {
        _demand = new DemandRegistry(_time, TimeSpan.FromSeconds(5));
        _source = new FakeFrameSource(_time);
        _list = new CaptureProcessList(_source, new CaptureIgnoreList(_catalog), _catalog, _demand, _time);
        _history = new RunHistory(new AnalysisSettings(), _settings);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _lease?.Dispose();

        foreach (var owned in _owned)
        {
            await owned.DisposeAsync();
        }

        await _list.DisposeAsync();
        _demand.Dispose();
    }

    private CaptureOrchestrator Capture(ICaptureSensorLog log)
    {
        var capture = new CaptureOrchestrator(_source, _list, _history, _settings, _writer, _catalog, _events, _time, sensorLog: log);
        _owned.Insert(0, capture);

        return capture;
    }

    private double Now => _time.GetTimestamp() / (double)_time.TimestampFrequency;

    private async Task ArmAsync(CaptureOrchestrator capture)
    {
        _source.Processes.Add(new PresentingProcess(GamePid, "Game", "DXGI") { Activity = Activities.Of() });
        _lease = _list.Acquire();

        await Eventually.True(() => capture.Status.State == CaptureStates.Armed, "the capture never armed");
        await Eventually.True(() => _source.SubscriptionsOf(GamePid).Count == 1, "nothing subscribed to the target");
    }

    private async Task PresentAsync(CaptureOrchestrator capture, TimeSpan duration, double frameMs = 10)
    {
        var expected = capture.FramesReceived + (long)Math.Round(duration.TotalMilliseconds / frameMs);
        _source.Present(GamePid, frameMs, duration);

        await Eventually.True(() => capture.FramesReceived >= expected, "frames went missing");
    }

    /// <summary>A capture of two seconds, from the request to the written run.</summary>
    private async Task CaptureAsync(CaptureOrchestrator capture, Func<Task>? afterStart = null)
    {
        await PresentAsync(capture, TimeSpan.FromSeconds(1));
        await capture.StartAsync();

        if (afterStart is not null)
        {
            await afterStart();
        }

        await PresentAsync(capture, TimeSpan.FromSeconds(2));
        await Eventually.True(() => capture.Status.State == CaptureStates.Processing, "the capture time did not stop it");
        await PresentAsync(capture, CaptureOrchestrator.GatherLateFrames);
        await capture.Work;
    }

    [Fact]
    public async Task A_target_gets_the_sensor_log_ready_and_a_capture_starts_and_stops_it()
    {
        var log = new CountingSensorLog();
        var capture = Capture(log);
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 2));

        await ArmAsync(capture);
        await Eventually.True(() => log.Prepares == 1, "the log was not told that a capture can start");

        Assert.Equal((0, 0), (log.Starts, log.Stops));

        await CaptureAsync(capture);

        Assert.Equal((1, 1), (log.Starts, log.Stops));
        Assert.Same(log.Data, Assert.Single(_writer.Requests).Runs[0].SensorData2);
    }

    [Fact]
    public async Task The_log_is_handed_the_runs_place_on_the_frames_clock()
    {
        var log = new CountingSensorLog();
        var capture = Capture(log);
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 2));

        await ArmAsync(capture);
        await PresentAsync(capture, TimeSpan.FromSeconds(1));

        // The request falls between two frames, as it does in a game.
        _time.Advance(TimeSpan.FromMilliseconds(5));
        var request = Now;

        await capture.StartAsync();
        await PresentAsync(capture, TimeSpan.FromSeconds(2.5));
        await Eventually.True(() => capture.Status.State == CaptureStates.Processing);
        await PresentAsync(capture, CaptureOrchestrator.GatherLateFrames);
        await capture.Work;

        // The frame in flight at the request is dropped; the run begins with the one after it,
        // 10 ms after the request, and its last frame starts the capture time later.
        var window = Assert.Single(log.Windows)!.Value;
        Assert.Equal(request + 0.010, window.StartSeconds, 3);
        Assert.Equal(2.0, window.DurationSeconds, 3);
    }

    [Fact]
    public async Task Without_sensor_logging_the_log_is_left_alone()
    {
        var log = new CountingSensorLog();
        var capture = Capture(log);
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 2, LogSensors: false));

        await ArmAsync(capture);
        await CaptureAsync(capture);

        Assert.Equal((0, 0, 0), (log.Prepares, log.Starts, log.Stops));
        Assert.Null(Assert.Single(_writer.Requests).Runs[0].SensorData2);
    }

    [Fact]
    public async Task Switching_sensor_logging_on_beside_a_presenting_game_gets_the_log_ready()
    {
        var log = new CountingSensorLog();
        var capture = Capture(log);
        _settings.Set(new CaptureSettingsPatch(LogSensors: false));

        await ArmAsync(capture);
        Assert.Equal(0, log.Prepares);

        _settings.Set(new CaptureSettingsPatch(LogSensors: true));

        await Eventually.True(() => log.Prepares == 1, "the log was not told");
    }

    [Fact]
    public async Task The_setting_at_the_start_decides_and_a_log_that_was_started_is_stopped()
    {
        var log = new CountingSensorLog();
        var capture = Capture(log);
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 2));

        await ArmAsync(capture);

        // Switched off while the capture runs: the log reads hardware until it is stopped.
        await CaptureAsync(capture, afterStart: () =>
        {
            _settings.Set(new CaptureSettingsPatch(LogSensors: false));

            return Task.CompletedTask;
        });

        Assert.Equal((1, 1), (log.Starts, log.Stops));
        Assert.NotNull(Assert.Single(log.Windows));
        Assert.Same(log.Data, Assert.Single(_writer.Requests).Runs[0].SensorData2);
    }

    [Fact]
    public async Task A_capture_without_a_run_stops_the_log_without_asking_for_values()
    {
        var log = new CountingSensorLog();
        var capture = Capture(log);
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 1));

        await ArmAsync(capture);
        await capture.StartAsync();

        // No frame arrives.
        _time.Advance(TimeSpan.FromSeconds(1));
        await Eventually.True(() => capture.Status.State == CaptureStates.Processing);
        _time.Advance(CaptureOrchestrator.GatherLateFrames + CaptureOrchestrator.GatherLateFramesLimit);
        await capture.Work;

        Assert.StartsWith("No run was saved", capture.Status.Message);
        Assert.Equal((1, 1), (log.Starts, log.Stops));
        Assert.Null(Assert.Single(log.Windows));
    }

    [Fact]
    public async Task What_the_log_has_to_say_is_a_line_of_the_capture_log()
    {
        var log = new CountingSensorLog { Data = null, Problem = "No sensor is selected for logging." };
        var capture = Capture(log);
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 2));

        await ArmAsync(capture);
        await CaptureAsync(capture);

        Assert.Contains(capture.Log, entry => entry is { Text: "No sensor is selected for logging.", Level: "warning" });

        // The run is written all the same, without sensors.
        Assert.StartsWith("Run 1 saved", capture.Status.Message);
        Assert.Null(Assert.Single(_writer.Requests).Runs[0].SensorData2);
    }

    [Fact]
    public async Task A_log_that_fails_costs_the_sensors_and_not_the_capture()
    {
        var log = new CountingSensorLog { FailStart = true, FailStop = true };
        var capture = Capture(log);
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 2));

        await ArmAsync(capture);
        await CaptureAsync(capture);

        Assert.StartsWith("Run 1 saved", capture.Status.Message);
        Assert.Null(Assert.Single(_writer.Requests).Runs[0].SensorData2);
        Assert.Equal((1, 1), (log.Starts, log.Stops));
    }

    [Fact]
    public async Task A_shutdown_during_a_capture_stops_the_log()
    {
        var log = new CountingSensorLog();
        var capture = Capture(log);
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 0));

        await ArmAsync(capture);
        await PresentAsync(capture, TimeSpan.FromSeconds(1));
        await capture.StartAsync();
        await PresentAsync(capture, TimeSpan.FromSeconds(1));

        await capture.DisposeAsync();

        Assert.Equal((1, 1), (log.Starts, log.Stops));
        Assert.Null(Assert.Single(log.Windows));
    }

    [Fact]
    public async Task A_run_carries_the_sensors_read_during_it_on_its_own_time_line()
    {
        var telemetry = new FakeTelemetrySource(_time, GpuLoad, CpuPower)
        {
            Value = (id, read) => id == GpuLoad.Id ? 90 + read % 5 : 20,
        };

        var hub = new SensorHub(telemetry, _demand, _events, () => new SensorSettingsDto(250, new Dictionary<string, bool>()), _time);
        var log = new CaptureSensorLog(() => hub, _demand, _time);
        _owned.Add(log);
        _owned.Add(hub);

        var watched = new WatchedStart(log);
        var capture = Capture(watched);
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 2));

        await ArmAsync(capture);

        // Before a capture nothing is read, however long the game presents.
        await PresentAsync(capture, TimeSpan.FromSeconds(3));
        Assert.Empty(telemetry.Reads);
        Assert.False(hub.IsPolling);

        // The log starts off the capture's thread; the fake clock must not run ahead of its first read.
        await CaptureAsync(capture, afterStart: () => watched.Started);

        var run = (SessionRun)Assert.Single(_writer.Requests).Runs[0];
        var sensors = run.SensorData2;
        var times = sensors.MeasureTime.Values.ToArray();
        var duration = run.CaptureData.TimeInSeconds[^1];

        // Two seconds at four reads a second, the first right at the start.
        Assert.Equal(2.0, duration, 2);
        Assert.InRange(times.Length, 8, 9);
        Assert.InRange(times[0], 0, 0.25);
        Assert.All(times, time => Assert.InRange(time, 0, duration));
        Assert.All(times.Zip(times.Skip(1), (earlier, later) => later - earlier), gap => Assert.Equal(0.25, gap, 3));
        Assert.Equal(times[^1], sensors.BetweenMeasureTime.Values.Sum(), 3);

        // Both sensors, index for index with the times, as 1.x reads them.
        Assert.Equal(new[] { GpuLoad.Id, CpuPower.Id }, sensors.Keys.Skip(2));
        Assert.Equal(times.Length, sensors.GpuUsage.Length);
        Assert.All(sensors.GpuUsage, load => Assert.InRange(load, 90, 94));
        Assert.All(sensors.CpuPower, power => Assert.Equal(20, power));

        // With the capture over, nothing needs the sensors: they are not read on.
        Assert.False(log.IsRecording);
        _time.Advance(TimeSpan.FromSeconds(6));

        Assert.False(hub.IsPolling);

        var reads = telemetry.Reads.Count;
        _time.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(reads, telemetry.Reads.Count);
    }

    /// <summary>Says when the log it wraps has started, first read included.</summary>
    private sealed class WatchedStart(ICaptureSensorLog inner) : ICaptureSensorLog
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;

        public ValueTask PrepareAsync(CancellationToken cancellationToken = default) => inner.PrepareAsync(cancellationToken);

        public async ValueTask StartAsync(CancellationToken cancellationToken = default)
        {
            await inner.StartAsync(cancellationToken);
            _started.TrySetResult();
        }

        public ValueTask<CaptureSensorLogResult> StopAsync(CaptureSensorWindow? window, CancellationToken cancellationToken = default) =>
            inner.StopAsync(window, cancellationToken);
    }

    /// <summary>A sensor log that counts what the capture tells it.</summary>
    private sealed class CountingSensorLog : ICaptureSensorLog
    {
        private readonly Lock _gate = new();
        private readonly List<CaptureSensorWindow?> _windows = [];
        private int _prepares;
        private int _starts;
        private int _stops;

        public SessionSensorData2? Data { get; init; } = new();

        public string? Problem { get; init; }

        public bool FailStart { get; init; }

        public bool FailStop { get; init; }

        public int Prepares => Volatile.Read(ref _prepares);

        public int Starts => Volatile.Read(ref _starts);

        public int Stops => Volatile.Read(ref _stops);

        public IReadOnlyList<CaptureSensorWindow?> Windows
        {
            get
            {
                lock (_gate)
                {
                    return [.. _windows];
                }
            }
        }

        public ValueTask PrepareAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _prepares);

            return ValueTask.CompletedTask;
        }

        public ValueTask StartAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _starts);

            return FailStart ? throw new InvalidOperationException("The sensors did not start.") : ValueTask.CompletedTask;
        }

        public ValueTask<CaptureSensorLogResult> StopAsync(CaptureSensorWindow? window, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _stops);

            lock (_gate)
            {
                _windows.Add(window);
            }

            if (FailStop)
            {
                throw new InvalidOperationException("The sensors did not stop.");
            }

            return ValueTask.FromResult(window is null ? CaptureSensorLogResult.None : new CaptureSensorLogResult(Data, Problem));
        }
    }
}
