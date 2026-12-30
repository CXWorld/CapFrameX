using System.Text.Json;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Application.Power;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Application.SystemInfo;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Shared.Tests.Capture;
using CapFrameX.Service.Shared.Tests.Power;
using CapFrameX.Service.Shared.Tests.Server;
using CapFrameX.Service.Shared.Tests.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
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
        Sensor("/cpu/core/1", "Core i5", SensorHardwareKinds.Cpu, "load", "Core #1", null),
        Sensor("/cpu/core/2", "Core i5", SensorHardwareKinds.Cpu, "load", "Core #2", null),
    ];

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeOverlayBackend _backend = new();
    private readonly FakeCaptureSettings _settings = new();
    private readonly Placement _placement = new();
    private readonly RecordingEvents _events = new();
    private readonly DemandRegistry _demand;
    private readonly FakeFrameSource _source;
    private readonly FakeTelemetrySource _telemetry;
    private readonly CaptureProcessList _processes;
    private readonly CaptureOrchestrator _capture;
    private readonly SensorHub _hub;
    private readonly TemporaryFolder _folder = new();
    private readonly AnalysisSettings _analysis = new();
    private readonly OverlayProfiles _profiles;
    private readonly RunHistory _history;
    private OverlayCoordinator _overlay;
    private int _hubsAskedFor;

    public OverlayCoordinatorTests()
    {
        var analysis = _analysis;
        var catalog = new ProcessCatalog([], new Dictionary<string, string?>());

        _demand = new DemandRegistry(_time, TimeSpan.FromSeconds(5));
        _source = new FakeFrameSource(_time);
        _telemetry = new FakeTelemetrySource(_time, Sensors);
        _processes = new CaptureProcessList(_source, new CaptureIgnoreList(catalog), catalog, _demand, _time);
        _capture = new CaptureOrchestrator(
            _source, _processes, _history = new RunHistory(analysis, _settings), _settings, new RecordingWriter(), catalog, _events, _time);
        _hub = new SensorHub(_telemetry, _demand, _events, () => new SensorSettingsDto(250, new Dictionary<string, bool>()), _time);
        _profiles = new OverlayProfiles(_folder, Presets, _events);
        _overlay = Coordinator();
    }

    private static OverlayPresets Presets { get; } = new(Path.Combine(AppContext.BaseDirectory, OverlayPresets.FolderName));

    private OverlayCoordinator Coordinator() => new(
        _backend,
        Presets,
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
        _analysis,
        _time,
        logger: null,
        _profiles,
        new OverlaySelection(_folder),
        _history,
        new Platform(),
        _placement,
        new OverlayShownDesigns(cancellationToken => _hub.GetSensorsAsync(cancellationToken), new TwoCores()));

    /// <summary>Lays a design out for this processor of two cores. The real one is 1.x's model, which has tests of its own.</summary>
    private sealed class TwoCores : IOverlayCoreLayout
    {
        public string LayOut(string json, IReadOnlyList<SensorDescriptor> sensors) => json.Replace("role:cpu-loads/9", "role:cpu-loads/2", StringComparison.Ordinal);
    }

    /// <summary>A design that was saved on a PC with more cores.</summary>
    private string NineCores() => _profiles.Create(new CreateOverlayProfileRequest($"Cores {_profiles.All.Count}", JsonDocument.Parse("""
        { "version": 1, "name": "Cores", "root": { "type": "panel", "children": [
            { "type": "panel", "editor": { "kind": "group", "groupKey": "role:cpu-loads" }, "children": [ { "type": "bar", "key": "role:cpu-loads/9" } ] } ] } }
        """).RootElement)).Profile!.Id;

    [Fact]
    public async Task A_design_that_names_the_mainboard_the_memory_and_the_driver_has_them_read()
    {
        // The frame source does not name the driver, as PresentMon does not; the sensors do.
        _telemetry.Sensors = [.. Sensors.Select(sensor => sensor.HardwareId.Contains("nvidia", StringComparison.OrdinalIgnoreCase) || sensor.HardwareName.Contains("NVIDIA", StringComparison.Ordinal)
            ? sensor with { HardwareDriver = "595.71" } : sensor with { IsIntegrated = true })];
        _source.Processes.Add(new PresentingProcess(GamePid, "Game", "DXGI") { Activity = Activities.Of() });
        using var lease = _processes.Acquire();
        await Eventually.True(() => _overlay.SessionValue("processName") is "Game");

        var provider = new Pc();
        var overlay = new OverlayCoordinator(
            _backend, Presets, _processes, _capture, () => _hub, _demand, _settings, _events, _analysis, _time,
            system: new SystemInformation(provider, cancellationToken => _hub.GetSensorsAsync(cancellationToken), _time));
        await using var _ = overlay;
        Assert.Equal(0, provider.Readings);

        Assert.Contains("mainboardName", OverlayBinding.SessionKeys);
        Assert.Contains("ramDescription", OverlayBinding.SessionKeys);
        await Eventually.True(() => overlay.SessionValue("mainboardName") is "MSI MS-14T2");
        Assert.Equal("32GB (8x4GB) 8533MT/s", overlay.SessionValue("ramDescription"));
        await Eventually.True(() => overlay.SessionValue("gpuDriver") is "595.71");
        Assert.Equal(1, provider.Readings);
    }

    [Fact]
    public async Task What_a_power_measurement_device_says_can_be_shown_while_it_measures()
    {
        using var folder = new PlayedServer();
        var settings = new SettingsStore(
            folder, _analysis, new RecordIndexOptions { CaptureDirectory = folder.LogDirectory },
            new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), _events, NullLogger<SettingsStore>.Instance);
        var meter = new PlayedMeter(_time);
        await using var power = new PowerMeasurement([meter], settings, _events, _time, NullLogger<PowerMeasurement>.Instance);
        await using var overlay = new OverlayCoordinator(_backend, Presets, _processes, _capture, () => _hub, _demand, _settings, _events, _analysis, _time, power: power);

        Assert.Superset(PowerMeasurement.OverlayKeys.ToHashSet(), overlay.MoreReadings.ToHashSet());
        Assert.DoesNotContain("pmdGpuPower", _overlay.MoreReadings);
        Assert.Null(overlay.SessionValue("pmdSystemPower"));

        await power.StartAsync("played", "COM7");
        meter.Measure(TimeSpan.FromSeconds(1), _ => (300, 120));
        Assert.Equal(420d, overlay.SessionValue("pmdSystemPower"));

        await power.StopAsync();
        Assert.Null(overlay.SessionValue("pmdSystemPower"));
    }

    private sealed class Pc : ISystemInfoProvider
    {
        public int Readings;

        public async IAsyncEnumerable<SystemDescription> ReadAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Readings);
            await Task.Yield();

            yield return new SystemDescription { Mainboard = "MSI MS-14T2", Memory = "32GB (8x4GB) 8533MT/s", OperatingSystem = "Test OS" };
        }

        public SystemDescription ReadChanging() => new();
    }

    private sealed class Placement : IOverlaySettings
    {
        public OverlayOptions Options { get; private set; } = new();

        public bool SwitchedOff { get; private set; }

        public event Action? Changed;

        public void Set(OverlayOptions options)
        {
            Options = options;
            Changed?.Invoke();
        }

        public void Switch(bool off)
        {
            SwitchedOff = off;
            Changed?.Invoke();
        }
    }

    private sealed class Platform : IPlatformInfo
    {
        public string Id => "test";

        public string Description => "Pop!_OS 24.04 LTS";

        public string Architecture => "X64";

        public string ExecutableExtension => string.Empty;
    }

    /// <summary>The service ends and starts again.</summary>
    private async Task RestartAsync()
    {
        await _overlay.DisposeAsync();
        await _backend.ApplyAsync(null);
        _overlay = Coordinator();
        await _overlay.RestoreAsync();
    }

    private string Profile(string key, string name = "Mine") => _profiles.Create(new CreateOverlayProfileRequest(name, Design(key, name))).Profile!.Id;

    private static JsonElement Design(string key, string name = "Mine") => JsonSerializer.SerializeToElement(new
    {
        version = 1,
        name,
        root = new { type = "panel", children = new[] { new { type = "metric", key } } },
    });

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _overlay.DisposeAsync();
        await _capture.DisposeAsync();
        await _processes.DisposeAsync();
        await _hub.DisposeAsync();
        _demand.Dispose();
        _folder.Dispose();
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
            GpuDriver = "595.71.05",
        });

        _time.Advance(TimeSpan.FromSeconds(1));
        await Eventually.True(() => _backend.Target == GamePid, "the overlay never heard of the game");
    }

    private string[] LeasedSensors() =>
        [.. _demand.ActiveKeys.Where(key => key.StartsWith("sensor[", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task What_the_service_knows_about_the_target_the_session_and_the_system_is_shown()
    {
        string[] keys =
        [
            "metric/GPUDriver", "metric/Resolution", "metric/HookOverlayStatus", "metric/OS", "metric/SystemTime",
            "metric/RunHistoryTable", "metric/RunHistory", "metric/RunHistoryCount", "metric/RunHistoryOutlierCount", "metric/RunHistoryAggregation",
            "metric/OnlineStutteringPercentage", "metric/OnlineGpuActiveTimePercentageDeviation",
        ];

        var design = JsonSerializer.SerializeToElement(new
        {
            version = 1,
            name = "All",
            root = new { type = "panel", children = keys.Select(key => new { type = "metric", key }).ToArray() },
        });

        var shown = await Show(_profiles.Create(new CreateOverlayProfileRequest("All", design)).Profile!.Id);
        Assert.Empty(shown.State.UnboundKeys);
        await PlayAsync();

        // A run before anything is captured, then one, with the game stuttering in between.
        await NextValues(values => (string?)values["metric/GPUDriver"] == "595.71.05");
        var values = _backend.Values;
        Assert.Equal("Pop!_OS 24.04 LTS", (string?)values["metric/OS"]);
        Assert.Equal(_time.GetLocalNow().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), (string?)values["metric/SystemTime"]);
        Assert.Equal((0d, 0d), ((double)values["metric/RunHistoryCount"]!, (double)values["metric/RunHistoryOutlierCount"]!));
        Assert.Equal("RH1\t1\t3\t1\t1\nC\tAvg\tP1\tP0.2\nT\tResult\tOff", (string?)values["metric/RunHistoryTable"]);

        // Nothing is made up: no run, no result, no picture size while nothing is drawn.
        Assert.All(["metric/RunHistory", "metric/RunHistoryAggregation", "metric/Resolution"], key => Assert.False(values.ContainsKey(key), key));

        _history.Add(new CapturedRun(_time.GetUtcNow(), "Game", new SessionRun { CaptureData = Frames(10) }, 6));
        _backend.Report(new OverlayBackendState(OverlayDelivery.Drawing, OverlayDeliveryPaths.VulkanLayer, null, 2560, 1440));

        await NextValues(values => values.ContainsKey("metric/RunHistory"));
        values = _backend.Values;
        Assert.Equal(("2560x1440", "Active", 1d), ((string?)values["metric/Resolution"], (string?)values["metric/HookOverlayStatus"], (double)values["metric/RunHistoryCount"]!));
        Assert.Equal("Avg=100.0 FPS | P1=100.0 FPS | P0.2=100.0 FPS", (string?)values["metric/RunHistory"]);
        Assert.Contains("\nR\t100.0\t100.0\t100.0\t-\t0\n", (string?)values["metric/RunHistoryTable"], StringComparison.Ordinal);

        // The runs are the same after a change of what they are compared by; the table says which column it is.
        _settings.Set(new CaptureSettingsPatch(RelatedMetric: "average"));
        await NextValues(values => ((string?)values["metric/RunHistoryTable"])!.StartsWith("RH1\t1\t3\t1\t0\n", StringComparison.Ordinal));
        _history.Reset();
        await NextValues(values => (double)values["metric/RunHistoryCount"]! == 0 && !values.ContainsKey("metric/RunHistory"));

        await Eventually.True(() => _source.SubscriptionsOf(GamePid).Count == 1, "nobody counts the game's frames");
        var before = _capture.FramesReceived;
        _source.Present(GamePid, 10, TimeSpan.FromSeconds(0.9));
        _source.Present(GamePid, 100, TimeSpan.FromSeconds(0.1));
        await Eventually.True(() => _capture.FramesReceived >= before + 91, "frames went missing");
        await NextValues(values => values.ContainsKey("metric/OnlineStutteringPercentage"));
        Assert.Equal(10, (double)_backend.Values["metric/OnlineStutteringPercentage"]!, 1);
        Assert.Equal(20, (double)_backend.Values["metric/OnlineGpuActiveTimePercentageDeviation"]!, 1);
    }

    private static SessionCaptureData Frames(double frameMs, int frames = 600)
    {
        var data = new SessionCaptureData(frames);

        for (var index = 0; index < frames; index++)
        {
            data.MsBetweenPresents[index] = frameMs;
            data.TimeInSeconds[index] = index * frameMs / 1000;
        }

        return data;
    }

    /// <summary>Refreshes until the published values have what a test waits for.</summary>
    private Task NextValues(Func<System.Text.Json.Nodes.JsonObject, bool> ready) => Eventually.True(
        () =>
        {
            _time.Advance(OverlayCoordinator.RefreshInterval);

            return ready(_backend.Values);
        },
        "the values never came");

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
    public async Task A_profile_of_the_user_is_shown_like_a_shipped_design()
    {
        var result = await Show(Profile("metric/OnlineAverage"));

        Assert.True(result.Accepted, result.Problem);
        Assert.Equal(("Mine", "Mine", true), (result.State.ProfileId, result.State.ProfileName, result.State.Visible));
        Assert.Empty(result.State.UnboundKeys);
        Assert.Contains("metric/OnlineAverage", _backend.Template);
    }

    [Fact]
    public async Task A_change_of_the_active_profile_is_shown_at_once_and_a_hidden_one_stays_hidden()
    {
        var id = Profile("fps");
        await Show(id);

        _profiles.Update(id, new UpdateOverlayProfileRequest("Yours", Design("cpuLoad")));
        await _overlay.FollowProfileAsync(id);
        Assert.Contains("cpuLoad", _backend.Template);
        Assert.Equal(("Yours", true), (_overlay.State.ProfileName, _overlay.State.Visible));

        await Show(design: null, visible: false);
        _profiles.Update(id, new UpdateOverlayProfileRequest(Design: Design("gpuLoad")));
        await _overlay.FollowProfileAsync(id);
        Assert.Contains("gpuLoad", _backend.Template);
        Assert.Equal((false, OverlayStates.Hidden), (_overlay.State.Visible, _overlay.State.State));
        Assert.False(_backend.Visible);
    }

    [Fact]
    public async Task A_change_of_another_profile_leaves_the_overlay_alone()
    {
        await Show(Profile("fps"));
        var other = Profile("cpuLoad", "Other");
        var before = _backend.Calls.Count(call => call == "scene");

        _profiles.Delete(other);
        await _overlay.FollowProfileAsync(other);

        Assert.Equal(before, _backend.Calls.Count(call => call == "scene"));
        Assert.Equal("Mine", _overlay.State.ProfileId);
    }

    [Fact]
    public async Task The_overlay_ends_with_the_profile_it_shows_and_does_not_come_back()
    {
        var id = Profile("fps");
        await Show(id);

        _profiles.Delete(id);
        await _overlay.FollowProfileAsync(id);

        Assert.Equal((null, OverlayStates.Off), (_overlay.State.ProfileId, _overlay.State.State));
        Assert.Null(_backend.Template);

        await RestartAsync();
        Assert.Equal(OverlayStates.Off, _overlay.State.State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_was_active_is_active_again_after_a_restart(bool visible)
    {
        var id = Profile("fps");
        await Show(id);
        await Show(design: null, visible);

        await RestartAsync();

        Assert.Equal((id, visible), (_overlay.State.ProfileId, _overlay.State.Visible));
        Assert.NotNull(_backend.Template);
        Assert.Equal(visible, _backend.Visible);

        await Show("");
        await RestartAsync();
        Assert.Equal(OverlayStates.Off, _overlay.State.State);
    }

    [Fact]
    public async Task A_shipped_design_comes_back_as_well_and_a_choice_made_first_wins()
    {
        await Show();
        await RestartAsync();
        Assert.Equal(Aqualine, _overlay.State.ProfileId);

        // Somebody ends the overlay before the service came to show the last one.
        await _overlay.DisposeAsync();
        _overlay = Coordinator();
        new OverlaySelection(_folder).Write(new SelectedOverlay(Aqualine));
        await Show("");
        new OverlaySelection(_folder).Write(new SelectedOverlay(Aqualine));
        await _overlay.RestoreAsync();
        Assert.Equal(OverlayStates.Off, _overlay.State.State);
    }

    [Fact]
    public async Task A_design_that_cannot_be_shown_yet_comes_back_when_it_can()
    {
        await Show();
        await _overlay.DisposeAsync();
        await _backend.ApplyAsync(null);
        _overlay = Coordinator();
        _backend.Availability = PlatformAvailability.Unavailable("CapFrameX 1.x is running.");

        var services = new ServiceCollection().AddSingleton(_overlay).BuildServiceProvider();
        using var restore = new OverlayRestore(new OverlaySelection(_folder), services, _time, NullLogger<OverlayRestore>.Instance);
        await restore.StartAsync(CancellationToken.None);
        await Until(() => _time.Advance(OverlayRestore.RetryInterval), () => _backend.AvailabilityAsked > 2);

        Assert.False(restore.ExecuteTask!.IsCompleted);
        Assert.Equal(OverlayStates.Off, _overlay.State.State);

        _backend.Availability = PlatformAvailability.Available;
        await Until(() => _time.Advance(OverlayRestore.RetryInterval), () => restore.ExecuteTask.IsCompleted);

        Assert.Equal(Aqualine, _overlay.State.ProfileId);
        Assert.NotNull(_backend.Template);
    }

    [Fact]
    public async Task A_choice_ends_the_wait_for_the_design_that_was_active_last()
    {
        await Show();
        await _overlay.DisposeAsync();
        await _backend.ApplyAsync(null);
        _overlay = Coordinator();
        _backend.Availability = PlatformAvailability.Unavailable("CapFrameX 1.x is running.");

        Assert.False(await _overlay.RestoreAsync());
        await Show("");
        _backend.Availability = PlatformAvailability.Available;

        Assert.True(await _overlay.RestoreAsync());
        Assert.Equal(OverlayStates.Off, _overlay.State.State);
    }

    /// <summary>Lets the clock run until something has happened on another thread.</summary>
    private static async Task Until(Action tick, Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            tick();
            await Task.Delay(5);
        }

        Assert.True(done());
    }

    [Fact]
    public async Task A_design_that_is_gone_or_damaged_after_a_restart_is_no_fault()
    {
        var id = Profile("fps");
        await Show(id);

        File.WriteAllText(Path.Combine(_profiles.Folder, id + ".json"), "{ damaged");
        await RestartAsync();
        Assert.Equal(OverlayStates.Off, _overlay.State.State);

        // Put back, it is shown the next time: what was chosen is still remembered.
        File.WriteAllText(Path.Combine(_profiles.Folder, id + ".json"), Design("fps").GetRawText());
        await RestartAsync();
        Assert.Equal(id, _overlay.State.ProfileId);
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
    public async Task Size_and_place_are_the_users_and_not_the_designs()
    {
        var design = JsonSerializer.SerializeToElement(new
        {
            version = 1,
            name = "Mine",
            anchor = "bottom_left",
            marginX = 12,
            marginY = 12,
            root = new { type = "panel", children = new[] { new { type = "metric", key = "fps" } } },
        });

        // Nobody is told while there is no overlay.
        _placement.Set(new OverlayOptions(120, OverlayAnchor.TopRight, 40, 50));
        Assert.Empty(_backend.Calls);

        await Show(_profiles.Create(new CreateOverlayProfileRequest("Mine", design)).Profile!.Id);
        Assert.Equal(new OverlayOptions(120, OverlayAnchor.TopRight, 40, 50), _backend.Options);

        // A change reaches the overlay that is shown, and its design is not sent again for it.
        _placement.Set(new OverlayOptions(80, OverlayAnchor.TopCenter, 0, 10, true));
        await Eventually.True(() => _backend.Options == new OverlayOptions(80, OverlayAnchor.TopCenter, 0, 10, true), "the change was not handed on");
        Assert.Equal(1, _backend.Calls.Count(call => call == "scene"));
    }

    private string Mine(string more = "", string key = "fps") => _profiles.Create(new CreateOverlayProfileRequest($"Mine {_profiles.All.Count}", JsonDocument.Parse(
        $$"""{ "version": 1, "name": "Mine", {{more}} "root": { "type": "panel", "children": [ { "type": "metric", "key": "{{key}}" } ] } }""").RootElement)).Profile!.Id;

    [Fact]
    public async Task Switched_off_in_the_settings_nothing_of_it_is_left_and_the_design_stays_chosen()
    {
        var id = Mine();
        await Show(id);
        await PlayAsync();
        _backend.Report(new OverlayBackendState(OverlayDelivery.Drawing, OverlayDeliveryPaths.Hook));

        _placement.Switch(off: true);
        await Eventually.True(() => _backend.Template is null, "the overlay is still there");
        await Eventually.True(() => _backend.Target is null, "it still has a target");
        await Eventually.True(() => _overlay.State.State == OverlayStates.Off, "the state does not say so");

        Assert.Equal((id, "The overlay is switched off in its settings.", null), (_overlay.State.ProfileId, _overlay.State.Detail, _overlay.State.DeliveryPath));
        Assert.False(_backend.Visible);
        _time.Advance(TimeSpan.FromSeconds(6)); // the grace of a lease
        Assert.Empty(_demand.ActiveKeys);

        // Another design may be chosen meanwhile, and hidden or not. Nobody draws it.
        var other = Mine(key: "fpsP1");
        await Show(other);
        await RestartAsync();
        Assert.Equal((OverlayStates.Off, other), (_overlay.State.State, _overlay.State.ProfileId));
        Assert.Null(_backend.Template);

        _placement.Switch(off: false);
        await Eventually.True(() => _backend.Template?.Contains("fpsP1", StringComparison.Ordinal) == true, "it did not come back");
        await Eventually.True(() => _backend.Visible, "it is not shown");
        await PlayAsync();
        Assert.Equal((OverlayStates.Drawing, true), (_overlay.State.State, _overlay.State.Visible));
    }

    [Fact]
    public async Task Hidden_it_is_hidden_after_it_was_switched_off_and_on()
    {
        await Show(visible: false);
        _placement.Switch(off: true);
        await Eventually.True(() => _overlay.State.State == OverlayStates.Off, "it is not off");
        _placement.Switch(off: false);
        await Eventually.True(() => _overlay.State.State == OverlayStates.Hidden, "it is not hidden");

        Assert.NotNull(_backend.Template);
        Assert.False(_backend.Visible);
    }

    [Fact]
    public async Task A_design_chosen_while_it_was_off_that_cannot_be_drawn_ends_it()
    {
        _placement.Switch(off: true);
        _backend.Refusal = "It is too large.";
        Assert.True((await Show()).Accepted);

        _placement.Switch(off: false);
        await Eventually.True(() => _overlay.State.ProfileId is null, "it is still active");
        Assert.Equal((OverlayStates.Off, null), (_overlay.State.State, _overlay.State.Detail));
    }

    private string Named(string name) => _profiles.Create(new CreateOverlayProfileRequest(name, JsonDocument.Parse("""
        { "version": 1, "root": { "type": "panel", "children": [
            { "type": "metric", "key": "cpuNameShort" }, { "type": "metric", "key": "cpuLoad" }, { "type": "metric", "key": "gpuLoad" } ] } }
        """).RootElement)).Profile!.Id;

    /// <summary>The first values of an overlay are all it knows of this PC: none is ever seen with gaps that close a moment later.</summary>
    [Fact]
    public async Task Shown_again_it_has_its_names_and_sensors_at_once_and_none_of_the_time_before()
    {
        _telemetry.Value = (id, read) => id == "/nvidia/load" ? 1000 + read : read;
        await Show(Named("One"));
        await PlayAsync();
        await NextValues(values => (double?)values["gpuLoad"] > 1000);
        await Show(design: null, visible: false);
        _time.Advance(TimeSpan.FromSeconds(6)); // the grace of a lease
        Assert.Empty(LeasedSensors());
        var (reads, published) = (_telemetry.Reads.Count, _backend.AllValues.Count);

        await Show(design: null, visible: true);

        var first = _backend.AllValues[published];
        Assert.Equal("Core i5", (string?)first["cpuNameShort"]);
        Assert.Equal(reads + 1, (double?)first["cpuLoad"]);
        Assert.Equal(1000 + reads + 1, (double?)first["gpuLoad"]); // of the GPU the game is on, though nobody has asked for the game since

        // The same for another design, whose scene goes out only with that.
        published = _backend.AllValues.Count;
        await Show(Named("Two"));
        Assert.Equal(["cpuLoad", "cpuNameShort", "gpuLoad"], _backend.AllValues[published].Select(value => value.Key).Order());
        Assert.Equal(["sensor[/cpu/load]", "sensor[/nvidia/load]"], LeasedSensors());
    }

    [Fact]
    public async Task It_does_not_wait_long_for_sensors_that_take_their_time()
    {
        await Show(Named("One"));
        await SensorsFound();
        await Show(design: null, visible: false);
        _time.Advance(TimeSpan.FromSeconds(6));

        var answer = new TaskCompletionSource();
        _telemetry.Answered = answer.Task;
        var published = _backend.AllValues.Count;

        await Show(design: null, visible: true).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(_backend.Visible);
        Assert.Equal(["cpuNameShort"], _backend.AllValues[published].Select(value => value.Key));

        answer.SetResult();
        await NextValues(values => values.ContainsKey("cpuLoad"));
    }

    [Fact]
    public async Task Sensors_that_cannot_be_read_keep_no_overlay_from_being_shown()
    {
        await Show(Named("One"));
        await SensorsFound();
        await Show(design: null, visible: false);
        _telemetry.Failure = new InvalidOperationException("the driver is gone");

        await Show(design: null, visible: true).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(_backend.Visible);
    }

    /// <summary>The way and the display go the way of size and place, to an overlay that is shown as well.</summary>
    [Fact]
    public async Task Another_way_reaches_an_overlay_that_is_shown()
    {
        await Show();
        _placement.Set(new OverlayOptions(Way: OverlayWay.HookFree, Display: "2"));

        await Eventually.True(() => _backend.Options is { Way: OverlayWay.HookFree, Display: "2" }, "the change was not handed on");
        Assert.Equal(1, _backend.Calls.Count(call => call == "scene"));
    }

    [Fact]
    public async Task A_design_that_spares_an_OLED_screen_walks_and_no_other_does()
    {
        _placement.Set(new OverlayOptions(MarginX: 100, MarginY: 50));
        await Show(Mine("""
            "pixelShift": { "intervalSeconds": 60, "radius": 2 },
            """));

        // Three by three places in a serpentine, each beside the one before it, and never nearer to the edge than the user has it.
        var places = new List<(int X, int Y)>();

        for (var minute = 0; minute < 9; minute++)
        {
            places.Add((_backend.Options!.MarginX - 100, _backend.Options.MarginY - 50));
            await PassAsync(60);
        }

        Assert.Equal([(0, 0), (0, 1), (0, 2), (1, 0), (1, 1), (1, 2), (2, 0), (2, 1), (2, 2)], places.Order());
        Assert.All(places.Zip(places.Skip(1)), step => Assert.True(Math.Abs(step.First.X - step.Second.X) + Math.Abs(step.First.Y - step.Second.Y) is 1 or 4, step.ToString())); // 4: from the last place to the first

        // Between two steps nobody is told anything.
        var told = _backend.Calls.Count(call => call == "options");
        await PassAsync(30);
        Assert.InRange(_backend.Calls.Count(call => call == "options") - told, 0, 1);

        // The user's place moves with it, and a design without it is where the user has it.
        _placement.Set(new OverlayOptions(MarginX: 300, MarginY: 300));
        await Eventually.True(() => _backend.Options is { MarginX: >= 300 and <= 302, MarginY: >= 300 and <= 302 }, "the place was not taken over");
        await Show(Mine());
        Assert.Equal((300, 300), (_backend.Options!.MarginX, _backend.Options.MarginY));
    }

    private async Task PassAsync(int seconds)
    {
        for (var second = 0; second < seconds; second++)
        {
            var published = _backend.ValuesPublished;
            _time.Advance(TimeSpan.FromSeconds(1));
            await Eventually.True(() => _backend.ValuesPublished > published, "no refresh");
        }
    }

    [Fact]
    public async Task What_only_the_game_can_tell_is_shown_while_it_does()
    {
        _backend.Game["upscalerVersion"] = "DLSS 310.7.130";
        _backend.Game["frameGenerationFactor"] = null;
        var id = _profiles.Create(new CreateOverlayProfileRequest("Mine", JsonDocument.Parse("""
            { "version": 1, "root": { "type": "panel", "children": [
                { "type": "metric", "key": "upscalerVersion" }, { "type": "metric", "key": "metric/FrameGenerationFactor" }, { "type": "metric", "key": "frameGenerationStatus" } ] } }
            """).RootElement)).Profile!.Id;

        await Show(id);
        await PlayAsync();
        await NextValues(values => (string?)values["upscalerVersion"] == "DLSS 310.7.130");
        Assert.DoesNotContain("metric/FrameGenerationFactor", _backend.Values.Select(value => value.Key));

        // One this backend knows nothing of is no reading of this PC.
        Assert.Equal(["frameGenerationStatus"], _overlay.State.UnboundKeys);

        _backend.Game["frameGenerationFactor"] = "3x";
        await NextValues(values => (string?)values["metric/FrameGenerationFactor"] == "3x");
    }

    /// <summary>How many cores a group has is up to the processor, and no file is changed for it.</summary>
    [Fact]
    public async Task A_group_of_cores_is_shown_with_those_of_this_processor()
    {
        var id = NineCores();
        var file = _profiles.Get(id).Profile!.Revision;

        // Found already, as with any design but the first: it is drawn once.
        await _hub.GetSensorsAsync();
        await Show(id);
        await SensorsFound();
        Assert.Contains("role:cpu-loads/2", _backend.Template);
        Assert.Equal(1, _backend.Calls.Count(call => call == "scene"));
        Assert.Equal(["sensor[/cpu/core/2]"], LeasedSensors());
        Assert.Empty(_overlay.State.UnboundKeys);
        Assert.Equal(file, _profiles.Get(id).Profile!.Revision);

        // Switched off and on again it is the same one.
        await Show(design: null, visible: false);
        await Show(design: null, visible: true);
        Assert.Equal(1, _backend.Calls.Count(call => call == "scene"));
    }

    [Fact]
    public async Task While_the_hardware_is_looked_for_the_design_is_shown_as_it_was_saved()
    {
        var found = new TaskCompletionSource();
        _telemetry.Found = found.Task;

        await Show(NineCores());
        Assert.Contains("role:cpu-loads/9", _backend.Template);
        Assert.True(_backend.Visible);
        Assert.True(_backend.ValuesPublished > 0);

        found.SetResult();
        await SensorsFound();
        Assert.Contains("role:cpu-loads/2", _backend.Template);
        Assert.Equal(2, _backend.Calls.Count(call => call == "scene"));
        Assert.Equal(["sensor[/cpu/core/2]"], LeasedSensors());
    }

    [Fact]
    public async Task A_design_chosen_before_the_hardware_was_found_stays_the_one_that_is_shown()
    {
        var found = new TaskCompletionSource();
        _telemetry.Found = found.Task;

        await Show(NineCores());
        await Show(Aqualine);
        found.SetResult();
        await SensorsFound();

        Assert.DoesNotContain("role:", _backend.Template);
        Assert.Equal(2, _backend.Calls.Count(call => call == "scene"));
    }

    [Fact]
    public async Task A_design_that_is_switched_off_looks_for_no_hardware()
    {
        var id = NineCores();

        await Show(id, visible: false);
        Assert.Equal(0, _telemetry.Enumerations);
        Assert.Contains("role:cpu-loads/9", _backend.Template);

        await Show(design: null, visible: true);
        await SensorsFound();
        Assert.Contains("role:cpu-loads/2", _backend.Template);
        Assert.Equal(["sensor[/cpu/core/2]"], LeasedSensors());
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

    [Fact]
    public async Task Another_design_goes_on_with_the_frames_of_the_same_game()
    {
        await Show();
        await PlayAsync();
        await Eventually.True(() => _source.SubscriptionsOf(GamePid).Count == 1, "nobody counts the game's frames");
        _source.Present(GamePid, 10, TimeSpan.FromSeconds(3));
        await Eventually.True(() => _capture.FramesReceived >= 300, "frames went missing");
        _time.Advance(OverlayCoordinator.RefreshInterval);
        await Eventually.True(() => _backend.Values.ContainsKey("fps"), "the frame rate never arrived");

        // Its first values have the frame rate, and nobody stopped listening to the game in between.
        await Show("Performance-Strip");

        Assert.Equal(100, (double)_backend.Values["fps"]!, 1);
        Assert.Single(_source.SubscriptionsOf(GamePid));

    }

    [Theory]
    [InlineData(true, 6, true)]
    [InlineData(false, 6, false)]
    [InlineData(true, 0, true)]
    public async Task Switched_on_again_it_has_the_frame_rates_at_once_where_the_frames_went_on(bool hotkey, int seconds, bool atOnce)
    {
        // A registered capture hotkey keeps the frames of the target coming, whatever becomes of the overlay.
        using var watched = hotkey ? _processes.Acquire() : null;

        await Show();
        await PlayAsync();
        await Eventually.True(() => _source.SubscriptionsOf(GamePid).Count == 1, "nobody counts the game's frames");
        _source.Present(GamePid, 10, TimeSpan.FromSeconds(3));
        await Eventually.True(() => _capture.FramesReceived >= 300, "frames went missing");
        await Show(null, false);

        for (var second = 0; second < seconds; second++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));

            if (hotkey)
            {
                var received = _capture.FramesReceived;
                _source.Present(GamePid, 20, TimeSpan.FromSeconds(1));
                await Eventually.True(() => _capture.FramesReceived >= received + 50, "frames went missing");
            }
        }

        if (!hotkey)
        {
            await Eventually.True(() => !_processes.Watching, "the process list is still watched");
        }

        await Show(null, true);

        // The frames of now, not those from before it was switched off.
        Assert.Equal(atOnce, _backend.Values.ContainsKey("fpsCurrent"));

        if (atOnce)
        {
            Assert.Equal(seconds > 0 ? 50 : 100, (double)_backend.Values["fpsCurrent"]!, 1);
        }
    }

    [Fact]
    public async Task The_backend_hears_of_every_frame_once_and_nobody_reads_the_game_for_that()
    {
        async Task Present(int expected)
        {
            var received = _capture.FramesReceived;
            _source.Present(GamePid, 10, TimeSpan.FromSeconds(1));
            await Eventually.True(() => _capture.FramesReceived >= received + 100, "frames went missing");
            await Eventually.True(() => _backend.Frames >= expected, "the backend did not hear of them");
            Assert.Equal(expected, _backend.Frames);
        }

        // The capture hotkey has the game read already.
        using (_processes.Acquire())
        {
            _source.Processes.Add(new PresentingProcess(GamePid, "Game", "DXGI") { Activity = Activities.Of() });
            _time.Advance(TimeSpan.FromSeconds(1));
            await Eventually.True(() => _source.SubscriptionsOf(GamePid).Count == 1, "nobody reads the game");
            await Present(0);

            await Show();
            Assert.Single(_source.SubscriptionsOf(GamePid));
            await Present(100);

            // Another design hears of them once as well, and a chart goes on while the overlay is switched off.
            await Show("Performance-Strip");
            await Present(200);
            await Show(design: null, visible: false);
            _time.Advance(TimeSpan.FromSeconds(10));
            await Present(300);
            Assert.Single(_source.SubscriptionsOf(GamePid));
        }

        // With the last one who needs them, the frames end, whatever the overlay would hear of.
        _time.Advance(TimeSpan.FromSeconds(10));
        await Eventually.True(() => !_processes.Watching, "an overlay that is switched off has the game read");

        // And without a design it hears of none.
        await Show(design: string.Empty, visible: null);
        using var again = _processes.Acquire();
        _time.Advance(TimeSpan.FromSeconds(1));
        await Eventually.True(() => _source.SubscriptionsOf(GamePid).Count == 1, "nobody reads the game");
        await Present(300);
    }

    [Fact]
    public async Task What_the_overlay_costs_is_said_while_it_is_drawn()
    {
        await Show();
        await PlayAsync();
        _backend.Report(new OverlayBackendState(OverlayDelivery.Drawing, OverlayDeliveryPaths.HookFree, "why", Warning: "a frame later"));

        Assert.Equal((OverlayStates.Drawing, "hookFree", "why", "a frame later"), (_overlay.State.State, _overlay.State.DeliveryPath, _overlay.State.Detail, _overlay.State.Warning));

        await Show(design: null, visible: false);
        Assert.Equal((OverlayStates.Hidden, null), (_overlay.State.State, _overlay.State.Warning));
    }

    [Fact]
    public async Task What_would_fail_in_any_game_is_said_before_there_is_one()
    {
        await Show();
        Assert.Equal((OverlayStates.Waiting, "No game is presenting."), (_overlay.State.State, _overlay.State.Detail));

        _backend.Report(new OverlayBackendState(OverlayDelivery.Failed, OverlayDeliveryPaths.Rtss, "RTSS is not installed."));
        Assert.Equal((OverlayStates.Failed, "rtss", "RTSS is not installed."), (_overlay.State.State, _overlay.State.DeliveryPath, _overlay.State.Detail));

        _backend.Report(new OverlayBackendState(OverlayDelivery.Waiting, OverlayDeliveryPaths.Rtss, "RTSS is starting."));
        Assert.Equal((OverlayStates.Waiting, "No game is presenting."), (_overlay.State.State, _overlay.State.Detail));
    }

    [Fact]
    public async Task Without_frames_it_waits_and_says_why_and_goes_on_by_itself()
    {
        const string gone = "PresentMon ended unexpectedly (exit code 0), so there are no frames. CapFrameX starts it again by itself.";

        await Show();
        await PlayAsync();
        Assert.Equal(GamePid, _backend.Target);
        var game = _source.Processes[0];

        _source.Lose(gone);
        await Eventually.True(
            () =>
            {
                _time.Advance(CaptureProcessList.PollInterval);

                return _overlay.State.Detail == gone;
            },
            "the overlay does not say why it waits");
        Assert.Equal(OverlayStates.Waiting, _overlay.State.State);

        _source.Availability = PlatformAvailability.Available;
        _source.Processes.Add(game);
        await Eventually.True(
            () =>
            {
                _time.Advance(CaptureProcessList.PollInterval);

                return _backend.Target == GamePid && _overlay.State.Detail != gone;
            },
            "the overlay did not go on");
        Assert.NotNull(_backend.Template);
    }
}
