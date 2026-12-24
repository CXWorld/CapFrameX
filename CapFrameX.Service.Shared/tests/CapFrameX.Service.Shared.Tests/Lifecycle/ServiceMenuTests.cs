using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Application.Lifecycle;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Shared.Tests.Capture;
using CapFrameX.Service.Shared.Tests.Overlay;
using CapFrameX.Service.Shared.Tests.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Lifecycle;

/// <summary>
/// The tray icon's menu on the real orchestrator and the real coordinator: what it offers when, that looking at it asks for nothing,
/// and that a line does what it said when it was read.
/// </summary>
public sealed class ServiceMenuTests : IAsyncLifetime
{
    private const int GamePid = 4242;
    private const string Design = "AQUALINE-GeForce-RTX";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
    private readonly TemporaryFolder _folder = new();
    private readonly FakeOverlayBackend _backend = new();
    private readonly FakeCaptureSettings _settings = new();
    private readonly RecordingEvents _events = new();
    private readonly Lifetime _lifetime = new();
    private readonly OverlaySelection _selection;
    private readonly DemandRegistry _demand;
    private readonly FakeFrameSource _source;
    private readonly CaptureProcessList _processes;
    private readonly CaptureOrchestrator _capture;
    private readonly SensorHub _hub;
    private readonly ServiceProvider _services;
    private readonly ServiceMenu _menu;
    private int _coordinators;
    private IDisposable? _lease;

    public ServiceMenuTests()
    {
        var analysis = new AnalysisSettings();
        var catalog = new ProcessCatalog([], new Dictionary<string, string?>());

        _demand = new DemandRegistry(_time, TimeSpan.FromSeconds(5));
        _source = new FakeFrameSource(_time);
        _processes = new CaptureProcessList(_source, new CaptureIgnoreList(catalog), catalog, _demand, _time);
        _capture = new CaptureOrchestrator(
            _source, _processes, new RunHistory(analysis, _settings), _settings, new RecordingWriter(), catalog, _events, _time);
        _hub = new SensorHub(
            new FakeTelemetrySource(_time, []), _demand, _events, () => new SensorSettingsDto(250, new Dictionary<string, bool>()), _time);
        _selection = new OverlaySelection(_folder);

        _services = new ServiceCollection()
            .AddSingleton(_capture)
            .AddSingleton(_ =>
            {
                _coordinators++;

                return new OverlayCoordinator(
                    _backend, new OverlayPresets(Path.Combine(AppContext.BaseDirectory, OverlayPresets.FolderName)), _processes, _capture,
                    () => _hub, _demand, _settings, _events, analysis, _time, selection: _selection);
            })
            .BuildServiceProvider();

        _menu = new ServiceMenu(_services, _selection, _lifetime, NullLogger<ServiceMenu>.Instance);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _lease?.Dispose();
        await _services.DisposeAsync();
        await _capture.DisposeAsync();
        await _processes.DisposeAsync();
        await _hub.DisposeAsync();
        _demand.Dispose();
        _folder.Dispose();
    }

    private TrayMenuItem Line(string text) => _menu.Items().Single(item => item.Text == text);

    private async Task ArmAsync()
    {
        _source.Processes.Add(new PresentingProcess(GamePid, "Game", "DXGI") { Activity = Activities.Of() });
        _lease = _processes.Acquire();

        await Eventually.True(() => _capture.Status.State == CaptureStates.Armed, "the capture never armed");
        await Eventually.True(() => _source.SubscriptionsOf(GamePid).Count == 1, "nothing subscribed to the target");
    }

    [Fact]
    public void Looking_at_the_menu_asks_for_nothing()
    {
        // No lease, no PresentMon, no renderer - not even with a game that could be captured.
        _source.Processes.Add(new PresentingProcess(GamePid, "Game", "DXGI") { Activity = Activities.Of() });

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(
                ["Open CapFrameX", "", "Start capture", "Show overlay", "", "Exit"], _menu.Items().Select(item => item.Text));
            Assert.Equal("CapFrameX - no game", _menu.Tip());
        }

        Assert.Empty(_demand.ActiveKeys);
        Assert.Equal(0, _source.WatchesStarted);
        Assert.Equal(0, _coordinators);
        Assert.Equal(["Exit"], _menu.Items().Where(item => item.Enabled).Select(item => item.Text));
    }

    [Fact]
    public void Open_is_the_main_line_and_grey_where_there_is_no_window()
    {
        var open = Assert.Single(_menu.Items(), item => item.IsDefault);

        Assert.Equal("Open CapFrameX", open.Text);
        Assert.False(open.Enabled);

        using var services = new ServiceCollection().AddSingleton(_capture).AddSingleton<IPlatformLifecycle>(new Lifecycle()).BuildServiceProvider();
        Assert.False(MenuOf(services).Items().Single(item => item.IsDefault).Enabled);
    }

    [Fact]
    public async Task Open_opens_the_window_once_for_a_double_click_and_again_later()
    {
        var lifecycle = new Lifecycle { HasWindow = true };
        await using var services = new ServiceCollection()
            .AddSingleton(_capture).AddSingleton<IPlatformLifecycle>(lifecycle).AddSingleton<TimeProvider>(_time).BuildServiceProvider();
        var menu = MenuOf(services);
        var open = menu.Items().Single(item => item.IsDefault);
        Assert.True(open.Enabled);

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => menu.ChooseAsync(open.Id)));
        Assert.Equal(1, lifecycle.Opened);

        _time.Advance(ServiceMenu.SameOpen - TimeSpan.FromMilliseconds(1));
        await menu.ChooseAsync(open.Id);
        Assert.Equal(1, lifecycle.Opened);

        _time.Advance(TimeSpan.FromMilliseconds(1));
        await Eventually.True(() => { menu.ChooseAsync(open.Id).Wait(); return lifecycle.Opened == 2; }, "it was not opened again");
    }

    [Fact]
    public async Task A_window_that_could_not_be_opened_is_tried_again_at_the_next_click()
    {
        var lifecycle = new Lifecycle { HasWindow = true, Fails = true };
        await using var services = new ServiceCollection()
            .AddSingleton(_capture).AddSingleton<IPlatformLifecycle>(lifecycle).AddSingleton<TimeProvider>(_time).BuildServiceProvider();
        var menu = MenuOf(services);

        // It is in the log, and nobody's end.
        await menu.ChooseAsync(ServiceMenu.Open);
        Assert.Equal(0, lifecycle.Opened);

        lifecycle.Fails = false;
        _time.Advance(ServiceMenu.SameOpen);
        await Eventually.True(() => { menu.ChooseAsync(ServiceMenu.Open).Wait(); return lifecycle.Opened == 1; }, "it was not tried again");
    }

    private ServiceMenu MenuOf(IServiceProvider services) => new(services, _selection, _lifetime, NullLogger<ServiceMenu>.Instance);

    [Fact]
    public async Task A_capture_is_started_and_stopped_as_the_hotkey_does()
    {
        await ArmAsync();
        Assert.Equal("CapFrameX - ready to capture Game", _menu.Tip());
        var start = Line("Start capture");
        Assert.True(start.Enabled);

        _menu.Menu.Choose(start.Id);
        await Eventually.True(() => _capture.Status.State == CaptureStates.Capturing, "it did not start");

        Assert.Equal("CapFrameX - capturing Game", _menu.Tip());
        var stop = Line("Stop capture");
        Assert.DoesNotContain(_menu.Items(), item => item.Text == "Start capture");

        _menu.Menu.Choose(stop.Id);
        await Eventually.True(() => _capture.Status.State == CaptureStates.Processing, "it did not stop");
        Assert.False(Line("Start capture").Enabled);
    }

    [Fact]
    public async Task A_line_that_was_read_too_long_ago_does_not_do_the_opposite()
    {
        // The capture ended by itself while the menu was open. A toggle would start another one.
        await ArmAsync();

        await _menu.ChooseAsync(ServiceMenu.StopCapture);

        Assert.Equal(CaptureStates.Armed, _capture.Status.State);
    }

    [Fact]
    public async Task A_capture_that_waits_out_its_delay_can_be_canceled()
    {
        _settings.Set(new CaptureSettingsPatch(StartDelaySeconds: 5));
        await ArmAsync();
        await _capture.StartAsync();

        await _menu.ChooseAsync(Line("Cancel capture").Id);

        Assert.Equal(CaptureStates.Armed, _capture.Status.State);
        Assert.Equal("Capture canceled.", _capture.Status.Message);
    }

    [Fact]
    public async Task The_overlay_is_switched_with_the_check_mark()
    {
        var overlay = _services.GetRequiredService<OverlayCoordinator>();
        Assert.True((await overlay.SetAsync(new OverlayActiveRequest(Design))).Accepted);

        Assert.True(Line("Show overlay") is { Enabled: true, Checked: true });
        await _menu.ChooseAsync(Line("Show overlay").Id);
        Assert.False(overlay.State.Visible);

        Assert.True(Line("Show overlay") is { Enabled: true, Checked: false });
        await _menu.ChooseAsync(Line("Show overlay").Id);
        Assert.True(overlay.State.Visible);
        Assert.Equal(Design, overlay.State.ProfileId);
    }

    [Fact]
    public async Task Without_an_overlay_to_show_its_line_is_grey()
    {
        var overlay = _services.GetRequiredService<OverlayCoordinator>();
        Assert.True((await overlay.SetAsync(new OverlayActiveRequest(Design))).Accepted);

        _backend.Availability = PlatformAvailability.Unavailable("CapFrameX 1.x is running.");

        Assert.False(Line("Show overlay").Enabled);
    }

    [Fact]
    public async Task Exit_tells_the_window_and_the_next_service_takes_that_back()
    {
        await using var services = new ServiceCollection().AddSingleton(_capture).AddSingleton<IAppPaths>(_folder).BuildServiceProvider();
        var file = Path.Combine(_folder.RuntimeDirectory, ServiceExitFile.FileName);

        await MenuOf(services).ChooseAsync(ServiceMenu.Exit);
        Assert.True(File.Exists(file));
        Assert.True(_lifetime.ApplicationStopping.IsCancellationRequested);

        // A window that finds the new service must not find the end of the old one with it.
        ServiceEndpointFile.Publish(_folder, 17337);
        Assert.False(File.Exists(file));

        // Neither the end of a service by itself nor that of the session is the user's.
        ServiceEndpointFile.Revoke(_folder);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Exit_ends_the_service_as_the_API_does()
    {
        await _menu.ChooseAsync(Line("Exit").Id);

        Assert.True(_lifetime.ApplicationStopping.IsCancellationRequested);
    }

    [Fact]
    public async Task An_unknown_line_and_one_that_fails_do_nothing()
    {
        await _services.DisposeAsync();

        await _menu.ChooseAsync("format c:");
        await _menu.ChooseAsync(ServiceMenu.StartCapture);

        Assert.False(_lifetime.ApplicationStopping.IsCancellationRequested);
    }

    [Fact]
    public async Task A_desktop_without_a_place_for_the_icon_is_no_reason_not_to_run()
    {
        var lifecycle = new Lifecycle();
        var icon = new TrayIconService(lifecycle, _menu, NullLogger<TrayIconService>.Instance);

        await icon.StartAsync(default);
        Assert.Equal(1, lifecycle.Shown);
        await icon.StopAsync(default);
        Assert.Equal(0, lifecycle.Shown);

        lifecycle.Fails = true;
        await icon.StartAsync(default);
        await icon.StopAsync(default);
    }

    private sealed class Lifecycle : IPlatformLifecycle
    {
        public int Shown;

        public bool Fails { get; set; }

        public PlatformAvailability Autostart => PlatformAvailability.Available;

        public bool StartsWithSystem => false;

        public bool HasWindow { get; init; }

        public int Opened;

        public PlatformAvailability Window => HasWindow ? PlatformAvailability.Available : PlatformAvailability.Unavailable("There is none.");

        public void OpenWindow()
        {
            if (Fails)
            {
                throw new InvalidOperationException("No Explorer runs the desktop.");
            }

            Interlocked.Increment(ref Opened);
        }

        public void SetAutostart(bool enabled)
        {
        }

        public IDisposable ShowTrayIcon(TrayMenu menu)
        {
            if (Fails)
            {
                throw new InvalidOperationException("No taskbar.");
            }

            Shown++;

            return new Icon(this);
        }

        private sealed class Icon(Lifecycle owner) : IDisposable
        {
            public void Dispose() => owner.Shown--;
        }
    }

    private sealed class Lifetime : IHostApplicationLifetime
    {
        private readonly CancellationTokenSource _stopping = new();

        public CancellationToken ApplicationStarted => default;

        public CancellationToken ApplicationStopping => _stopping.Token;

        public CancellationToken ApplicationStopped => default;

        public void StopApplication() => _stopping.Cancel();
    }
}
