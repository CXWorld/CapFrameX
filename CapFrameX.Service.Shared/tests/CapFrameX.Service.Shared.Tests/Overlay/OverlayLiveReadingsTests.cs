using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Shared.Tests.Capture;
using CapFrameX.Service.Shared.Tests.Telemetry;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>The preview of a design with what this PC reads: what it says, and that it stops reading when nobody looks.</summary>
public sealed class OverlayLiveReadingsTests : IAsyncLifetime
{
    private const int GamePid = 4242;

    private static readonly SensorDescriptor[] Sensors =
    [
        Sensor("/intel/load", "Intel UHD Graphics 770", SensorHardwareKinds.Gpu, WellKnownMetrics.GpuLoad),
        Sensor("/nvidia/load", "NVIDIA RTX A2000 8GB Laptop GPU", SensorHardwareKinds.Gpu, WellKnownMetrics.GpuLoad),
        Sensor("/cpu/load", "Core i5", SensorHardwareKinds.Cpu, WellKnownMetrics.CpuLoad),
        Sensor("/cpu/other", "Core i5", SensorHardwareKinds.Cpu, null),
    ];

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeCaptureSettings _settings = new();
    private readonly AnalysisSettings _analysis = new();
    private readonly DemandRegistry _demand;
    private readonly FakeFrameSource _source;
    private readonly FakeTelemetrySource _telemetry;
    private readonly CaptureProcessList _processes;
    private readonly CaptureOrchestrator _capture;
    private readonly SensorHub _hub;
    private readonly OverlayLiveReadings _live;
    private int _hubsAskedFor;

    public OverlayLiveReadingsTests()
    {
        var catalog = new ProcessCatalog([], new Dictionary<string, string?>());
        var events = new RecordingEvents();

        _demand = new DemandRegistry(_time, TimeSpan.Zero);
        _source = new FakeFrameSource(_time);
        _telemetry = new FakeTelemetrySource(_time, Sensors) { Value = (id, read) => id == "/nvidia/load" ? 90 + (read * 0.001) : 30 + (read * 0.001) };
        _processes = new CaptureProcessList(_source, new CaptureIgnoreList(catalog), catalog, _demand, _time);
        _capture = new CaptureOrchestrator(
            _source, _processes, new RunHistory(_analysis, _settings), _settings, new RecordingWriter(), catalog, events, _time);
        _hub = new SensorHub(_telemetry, _demand, events, () => new SensorSettingsDto(250, new Dictionary<string, bool>()), _time);
        _live = new OverlayLiveReadings(
            _processes,
            _capture,
            () =>
            {
                _hubsAskedFor++;

                return _hub;
            },
            _demand,
            _analysis,
            key => key == "captureStatus" ? "Ready" : null,
            _time);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _live.Dispose();
        await _capture.DisposeAsync();
        await _processes.DisposeAsync();
        await _hub.DisposeAsync();
        _demand.Dispose();
    }

    private static SensorDescriptor Sensor(string id, string hardware, string kind, string? metric) =>
        new(id, id, hardware, "%", metric) { HardwareId = hardware, HardwareKind = kind, Type = "load" };

    private string[] Leased() => [.. _demand.ActiveKeys.Where(key => key.StartsWith("sensor[", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    private void Play() => _source.Processes.Add(new PresentingProcess(GamePid, "Game", "Vulkan")
    {
        Activity = Activities.Of(),
        GpuName = "NVIDIA RTX A2000 8GB Laptop GPU",
    });

    /// <summary>Asks every tenth of a second, as a preview that moves does, until the answer has what a test waits for.</summary>
    private async Task<OverlayLiveSample> Until(Func<OverlayLiveSample, bool> ready, params string[] keys)
    {
        OverlayLiveSample? answer = null;

        await Eventually.True(
            () =>
            {
                _time.Advance(TimeSpan.FromSeconds(0.1));

                return ready(answer = _live.Read(keys));
            },
            "the readings never came");

        return answer!;
    }

    [Fact]
    public async Task Nothing_is_read_until_somebody_looks_and_soon_after_the_last_look()
    {
        _time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal((0, 0), (_hubsAskedFor, _source.WatchesStarted));
        Assert.Empty(_demand.ActiveKeys);

        var sample = await Until(answer => answer.Sample.Values.ContainsKey("cpuLoad"), "cpuLoad", "fps", "captureStatus", "ping");

        // Only the sensor the design reads, and nothing that is made up.
        Assert.Equal(["sensor[/cpu/load]"], Leased());
        Assert.Equal(["captureStatus", "cpuLoad"], sample.Sample.Values.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("Ready", sample.Sample.Values["captureStatus"]);
        Assert.Null(sample.Game);
        Assert.Empty(sample.Sample.Frames);
        Assert.True(_processes.Watching);

        _time.Advance(TimeSpan.FromSeconds(4));
        Assert.True(_live.IsReading);

        _time.Advance(OverlayLiveReadings.Linger);
        Assert.False(_live.IsReading);
        Assert.Empty(_demand.ActiveKeys);

        // And again.
        await Until(answer => answer.Sample.Values.ContainsKey("cpuLoad"), "cpuLoad");
    }

    [Fact]
    public async Task The_values_change_once_per_second_as_in_the_game()
    {
        var first = (await Until(answer => answer.Sample.Values.ContainsKey("cpuLoad"), "cpuLoad")).Sample.Values["cpuLoad"];
        var changes = 0;

        for (var picture = 0; picture < 50; picture++)
        {
            _time.Advance(TimeSpan.FromSeconds(0.1));

            // The hub reads on a thread of its own.
            await Task.Delay(1);

            if (_live.Read(["cpuLoad"]).Sample.Values["cpuLoad"] is var value && !value.Equals(first))
            {
                changes++;
                first = value;
            }
        }

        Assert.InRange(changes, 3, 6);
    }

    [Fact]
    public async Task The_frames_are_those_of_the_game_and_its_card_is_the_one_that_is_read()
    {
        Play();

        var sample = await Until(answer => answer is { Game: not null, Sample.Values: var values } && values.TryGetValue("gpuLoad", out var load) && (double)load > 80, "gpuLoad", "fps");
        Assert.Equal("Game", sample.Game);
        Assert.Equal(["sensor[/nvidia/load]"], Leased());

        await Eventually.True(() => _source.SubscriptionsOf(GamePid).Count == 1, "nobody counts the game's frames");
        var before = _capture.FramesReceived;
        _source.Present(GamePid, 10, TimeSpan.FromSeconds(2));
        await Eventually.True(() => _capture.FramesReceived >= before + 200, "frames went missing");

        sample = await Until(answer => answer.Sample.Values.ContainsKey("fps"), "gpuLoad", "fps");
        Assert.Equal(100, (double)sample.Sample.Values["fps"], 1);
        Assert.InRange(sample.Sample.Frames.Count, 195, 201);
        Assert.All(sample.Sample.Frames, frame => Assert.Equal(10, frame.FrameTimeMs, 3));

        _source.Processes.Clear();
        sample = await Until(answer => answer.Game is null, "gpuLoad", "fps");
        Assert.Empty(sample.Sample.Frames);
        Assert.False(sample.Sample.Values.ContainsKey("fps"));
    }

    /// <summary>An editor changes the design while it is looked at, and another window looks at another one.</summary>
    [Fact]
    public async Task Another_reading_is_leased_beside_the_others_which_keep_their_values()
    {
        var sample = await Until(answer => answer.Sample.Values.ContainsKey("cpuLoad"), "cpuLoad");

        var next = _live.Read(["cpuLoad", "gpuLoad"]);
        Assert.Equal(["sensor[/cpu/load]", "sensor[/intel/load]"], Leased());
        Assert.True(next.Sample.Values.ContainsKey("cpuLoad"));
        Assert.Equal((double)sample.Sample.Values["cpuLoad"], (double)next.Sample.Values["cpuLoad"], 1);

        // What only the first one asks for is not in the answer to the second, and is let go when nobody asks any more.
        Assert.False(_live.Read(["gpuLoad"]).Sample.Values.ContainsKey("cpuLoad"));

        for (var picture = 0; picture < 80; picture++)
        {
            _time.Advance(TimeSpan.FromSeconds(0.1));
            _live.Read(["gpuLoad"]);
        }

        Assert.Equal(["sensor[/intel/load]"], Leased());
    }
}
