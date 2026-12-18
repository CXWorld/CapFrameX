using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Shared.Tests.Capture;
using CapFrameX.Service.Shared.Tests.Telemetry;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>
/// The piece that drives the platform's overlay, on a fake one: which design, in which process, with
/// which values, and what is read for it - nothing while nothing is shown.
/// </summary>
public sealed class OverlayCoordinatorTests : IAsyncLifetime
{
    private const int GamePid = 4242;
    private const string Aqualine = "AQUALINE-GeForce-RTX";

    private static readonly SensorDescriptor[] Sensors =
    [
        Sensor("/intel/load", "Intel UHD Graphics 770", SensorHardwareKinds.Gpu, "load", "GPU Core", WellKnownMetrics.GpuLoad),
        Sensor("/nvidia/load", "NVIDIA RTX A2000 8GB Laptop GPU", SensorHardwareKinds.Gpu, "load", "GPU Core", WellKnownMetrics.GpuLoad),
        Sensor("/cpu/load", "Core i5", SensorHardwareKinds.Cpu, "load", "CPU Total", WellKnownMetrics.CpuLoad),
        Sensor("/cpu/fan", "Core i5", SensorHardwareKinds.Cpu, "fan", "CPU Fan", null),
    ];

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeOverlayBackend _backend = new();
    private readonly FakeCaptureSettings _settings = new();
    private readonly RecordingEvents _events = new();
    private readonly DemandRegistry _demand;
    private readonly FakeFrameSource _source;
    private readonly FakeTelemetrySource _telemetry;
    private readonly CaptureProcessList _processes;
    private readonly CaptureOrchestrator _capture;
    private readonly SensorHub _hub;
    private readonly OverlayCoordinator _overlay;
    private int _hubsAskedFor;

    public OverlayCoordinatorTests()
    {
        var analysis = new AnalysisSettings();
        var catalog = new ProcessCatalog([], new Dictionary<string, string?>());

        _demand = new DemandRegistry(_time, TimeSpan.FromSeconds(5));
        _source = new FakeFrameSource(_time);
        _telemetry = new FakeTelemetrySource(_time, Sensors);
        _processes = new CaptureProcessList(_source, new CaptureIgnoreList(catalog), catalog, _demand, _time);
        _capture = new CaptureOrchestrator(
            _source, _processes, new RunHistory(analysis, _settings), _settings, new RecordingWriter(), catalog, _events, _time);
        _hub = new SensorHub(_telemetry, _demand, _events, () => new SensorSettingsDto(250, new Dictionary<string, bool>()), _time);
        _overlay = new OverlayCoordinator(
            _backend,
            new OverlayPresets(Path.Combine(AppContext.BaseDirectory, OverlayPresets.FolderName)),
            _processes,
            _capture,
            () =>
            {
                _hubsAskedFor++;

                return _hub;
            },
            _demand,
            _settings,
            _events,
            analysis,
            _time);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _overlay.DisposeAsync();
        await _capture.DisposeAsync();
        await _processes.DisposeAsync();
        await _hub.DisposeAsync();
        _demand.Dispose();
    }

    private static SensorDescriptor Sensor(string id, string hardware, string kind, string type, string name, string? metric) =>
        new(id, name, hardware, "%", metric) { HardwareId = hardware, HardwareKind = kind, Type = type };

    private Task<OverlayCommandResult> Show(string? design = Aqualine, bool? visible = null) =>
        _overlay.SetAsync(new OverlayActiveRequest(design, visible));

    private Task SensorsFound() =>
        Eventually.True(() => LeasedSensors().Length > 0, "the sensors were never found");

    private async Task PlayAsync()
    {
        _source.Processes.Add(new PresentingProcess(GamePid, "Game", "Vulkan")
        {
            Activity = Activities.Of(),
            GpuName = "NVIDIA RTX A2000 8GB Laptop GPU",
        });

        _time.Advance(TimeSpan.FromSeconds(1));
        await Eventually.True(() => _backend.Target == GamePid, "the overlay never heard of the game");
    }

    private string[] LeasedSensors() =>
        [.. _demand.ActiveKeys.Where(key => key.StartsWith("sensor[", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    [Fact]
    public void Before_a_design_is_applied_nothing_is_watched_read_or_asked()
    {
        _time.Advance(TimeSpan.FromSeconds(30));

        Assert.Equal(OverlayStates.Off, _overlay.State.State);
        Assert.Empty(_backend.Calls);
        Assert.Equal(0, _source.WatchesStarted);
        Assert.Equal(0, _hubsAskedFor);
        Assert.Empty(_telemetry.Reads);
        Assert.Empty(_demand.ActiveKeys);
    }

    [Fact]
    public async Task A_design_goes_to_the_backend_with_its_place_and_values_before_it_is_visible()
    {
        var result = await Show();

        Assert.True(result.Accepted, result.Problem);
        Assert.Equal((Aqualine, "AQUALINE - GeForce RTX", true), (result.State.ProfileId, result.State.ProfileName, result.State.Visible));
        Assert.Equal((OverlayStates.Waiting, "No game is presenting."), (result.State.State, result.State.Detail));

        // The values before the target: a game is never told to show an overlay without any.
        Assert.Equal(["options", "scene", "values"], _backend.Calls.Take(3));
        Assert.DoesNotContain("\"editor\"", _backend.Template);
        Assert.True(_backend.Visible);
        Assert.Contains(_events.Events, entry => entry.Type == BridgeEventTypes.OverlayStateChanged);
    }

    [Fact]
    public async Task The_game_that_would_be_captured_shows_it_with_the_readings_of_its_GPU()
    {
        await Show();
        await PlayAsync();
        await Eventually.True(
            () =>
            {
                _time.Advance(OverlayCoordinator.RefreshInterval);

                return LeasedSensors().Contains("sensor[/nvidia/load]");
            },
            "the game's GPU was never read");

        // Those the design shows, and not the fan nobody asked for; the other GPU's only until its lease ran out.
        _time.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal(["sensor[/cpu/load]", "sensor[/nvidia/load]"], LeasedSensors());

        await Eventually.True(() => _source.SubscriptionsOf(GamePid).Count == 1, "nobody counts the game's frames");
        var before = _capture.FramesReceived;
        _source.Present(GamePid, 10, TimeSpan.FromSeconds(3));
        await Eventually.True(() => _capture.FramesReceived >= before + 300, "frames went missing");
        _time.Advance(OverlayCoordinator.RefreshInterval);
        await Eventually.True(() => _backend.Values.ContainsKey("fps"), "the frame rate never arrived");

        Assert.Equal(100, (double)_backend.Values["fps"]!, 1);
        Assert.Equal("RTX A2000", (string)_backend.Values["gpuNameShort"]!);
        Assert.True(_backend.Values.ContainsKey("gpuLoad"));

        _backend.Report(new OverlayBackendState(OverlayDelivery.Drawing, OverlayDeliveryPaths.VulkanLayer, null, 2560, 1440));

        var state = _overlay.State;
        Assert.Equal(OverlayStates.Drawing, state.State);
        Assert.Equal((GamePid, "Game", 2560, 1440), (state.TargetProcessId, state.TargetProcessName, state.Width, state.Height));
        Assert.Contains("cpuPower", state.UnboundKeys);
        Assert.Contains(_events.Events, entry => entry.Payload is OverlayStateDto { State: OverlayStates.Drawing });
    }

    [Fact]
    public async Task The_values_are_renewed_once_per_second()
    {
        await Show();
        await SensorsFound();
        await Eventually.True(() => _backend.ValuesPublished >= 2, "the first values with sensors never came");

        var before = _backend.ValuesPublished;

        for (var tick = 1; tick <= 10; tick++)
        {
            _time.Advance(OverlayCoordinator.RefreshInterval);
            await Eventually.True(() => _backend.ValuesPublished >= before + tick, "a refresh was left out");
        }

        Assert.Equal(10, _backend.ValuesPublished - before);
    }

    [Fact]
    public async Task Switched_off_it_keeps_its_place_and_nothing_is_read_for_it()
    {
        await Show();
        await SensorsFound();

        var result = await Show(design: null, visible: false);

        Assert.True(result.Accepted);
        Assert.Equal((OverlayStates.Hidden, Aqualine, false), (result.State.State, result.State.ProfileId, result.State.Visible));
        Assert.False(_backend.Visible);
        Assert.NotNull(_backend.Template);

        _time.Advance(TimeSpan.FromSeconds(6)); // the grace of a lease
        var (values, reads) = (_backend.ValuesPublished, _telemetry.Reads.Count);
        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.Empty(_demand.ActiveKeys);
        Assert.Equal((values, reads), (_backend.ValuesPublished, _telemetry.Reads.Count));
        await Eventually.True(() => _source.ActiveWatches == 0, "the process list is still watched");

        Assert.True((await Show(design: null, visible: true)).State.Visible);
        Assert.True(_backend.Visible);
        Assert.True(_backend.ValuesPublished > values);
    }

    [Fact]
    public async Task Hidden_for_a_while_it_comes_back_in_the_same_game_without_letting_go_of_it()
    {
        await Show();
        await PlayAsync();
        await Show(design: null, visible: false);

        // Nobody watches the process list any more, so it knows no target; the game is still there.
        _time.Advance(TimeSpan.FromSeconds(10));
        await Eventually.True(() => !_processes.Watching, "the process list is still watched");
        await Show(design: null, visible: true);

        for (var second = 0; second < 6; second++)
        {
            var published = _backend.ValuesPublished;
            _time.Advance(OverlayCoordinator.RefreshInterval);
            await Eventually.True(() => _backend.ValuesPublished > published, "a refresh was left out");
        }

        Assert.Equal([GamePid], _backend.Targets);
        Assert.Equal(GamePid, _overlay.State.TargetProcessId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_game_that_ended_is_the_target_no_more(bool whileHidden)
    {
        await Show();
        await PlayAsync();

        if (whileHidden)
        {
            await Show(design: null, visible: false);
            _time.Advance(TimeSpan.FromSeconds(10));
            await Eventually.True(() => !_processes.Watching, "the process list is still watched");
        }

        _source.Processes.Clear();

        if (whileHidden)
        {
            await Show(design: null, visible: true);
        }

        await Eventually.True(
            () =>
            {
                _time.Advance(OverlayCoordinator.RefreshInterval);

                return _backend.Target is null;
            },
            "the ended game stayed the target");

        Assert.Equal((OverlayStates.Waiting, "No game is presenting."), (_overlay.State.State, _overlay.State.Detail));
    }

    [Fact]
    public async Task An_empty_id_ends_the_overlay()
    {
        await Show();
        var result = await Show(string.Empty);

        Assert.Equal((OverlayStates.Off, (string?)null), (result.State.State, result.State.ProfileId));
        Assert.Null(_backend.Template);
        Assert.Null(_backend.Target);

        _time.Advance(TimeSpan.FromSeconds(6));
        Assert.Empty(_demand.ActiveKeys);
    }

    [Fact]
    public async Task A_capture_hides_it_when_the_settings_say_so()
    {
        _settings.Set(new CaptureSettingsPatch(HideOverlayWhileCapturing: true, CaptureTimeSeconds: 0, StartDelaySeconds: 0));
        await Show();
        await PlayAsync();
        await Eventually.True(() => _capture.Status.State == CaptureStates.Armed, "the capture never armed");

        Assert.True((await _capture.StartAsync()).Accepted);
        await Eventually.True(() => !_backend.Visible, "the overlay stayed in the capture");
        Assert.Equal((OverlayStates.Hidden, "Hidden while the capture records."), (_overlay.State.State, _overlay.State.Detail));

        await _capture.StopAsync();
        await Eventually.True(() => _backend.Visible, "the overlay did not come back");
    }

    [Fact]
    public async Task A_design_nobody_knows_and_a_machine_without_an_overlay_change_nothing()
    {
        var unknown = await Show("nothing");
        Assert.Equal((false, true), (unknown.Accepted, unknown.Unknown));

        _backend.Availability = PlatformAvailability.Unavailable("The daemon is not running.");
        var refused = await Show();

        Assert.Equal((false, false, "The daemon is not running."), (refused.Accepted, refused.Unknown, refused.Problem));
        Assert.Equal(OverlayStates.Off, refused.State.State);
        Assert.Empty(_backend.Calls);
    }

    [Fact]
    public async Task A_design_the_backend_refuses_leaves_the_one_before_it()
    {
        await Show();
        _backend.Refusal = "too large";

        var result = await Show("Capture-Session");

        Assert.Equal((false, "too large"), (result.Accepted, result.Problem));
        Assert.Equal((Aqualine, true), (result.State.ProfileId, result.State.Visible));
        Assert.True(_demand.IsActive(DemandKeys.Overlay));
        Assert.Equal(1, _backend.Calls.Count(call => call == "scene"));
    }

    [Fact]
    public async Task Another_design_reads_its_own_sensors()
    {
        await Show();
        await SensorsFound();
        await Show("Performance-Strip");
        _time.Advance(TimeSpan.FromSeconds(6));

        // Frame rates only.
        Assert.Empty(LeasedSensors());
        Assert.True(_demand.IsActive(DemandKeys.Overlay));
    }
}
