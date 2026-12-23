using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Capture;

/// <summary>The capture's hotkeys: what they register, what a press does, what a settings change does.</summary>
public sealed class CaptureHotkeysTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new();
    private readonly DemandRegistry _demand;
    private readonly FakeFrameSource _source;
    private readonly FakeCaptureSettings _settings = new();
    private readonly CaptureProcessList _list;
    private readonly RunHistory _history;
    private readonly CaptureOrchestrator _capture;
    private readonly FakeHotkeys _backend = new();

    public CaptureHotkeysTests()
    {
        _demand = new DemandRegistry(_time, TimeSpan.FromSeconds(5));
        _source = new FakeFrameSource(_time);
        var catalog = new ProcessCatalog([], new Dictionary<string, string?>());
        _list = new CaptureProcessList(_source, new CaptureIgnoreList(catalog), catalog, _demand, _time);
        _history = new RunHistory(new AnalysisSettings(), _settings);
        _capture = new CaptureOrchestrator(_source, _list, _history, _settings, new RecordingWriter(), catalog, new RecordingEvents(), _time);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _capture.DisposeAsync();
        await _list.DisposeAsync();
        _demand.Dispose();
    }

    private sealed class FakeHotkeys : IHotkeyBackend
    {
        public Dictionary<string, Action> Registered { get; } = [];

        public HashSet<string> Taken { get; } = [];

        public PlatformAvailability Availability { get; set; } = PlatformAvailability.Available;

        /// <summary>Set, it takes registrations whatever its availability is, as the Linux backend does.</summary>
        public bool? Accepts { get; set; }

        public bool AcceptsRegistrations => Accepts ?? Availability.IsAvailable;

        public bool KeysReachTheGame { get; set; }

        public ValueTask<IAsyncDisposable> RegisterAsync(string gesture, Action onPressed, CancellationToken cancellationToken = default)
        {
            // As the real ones.
            if (!HotkeyGesture.TryParse(gesture, out _))
            {
                throw new ArgumentException($"'{gesture}' is not a hotkey Windows can register.", nameof(gesture));
            }

            if (Taken.Contains(gesture))
            {
                throw new InvalidOperationException($"{gesture} is already taken by another program.");
            }

            Registered[gesture] = onPressed;

            return ValueTask.FromResult<IAsyncDisposable>(new Unregister(() => Registered.Remove(gesture)));
        }

        public void Press(string gesture) => Registered[gesture]();

        public string Describe(string gesture) => gesture;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private sealed class Unregister(Action action) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                action();

                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class Warnings : ILogger<CaptureHotkeys>
    {
        public List<string> Said { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel level) => level >= LogLevel.Warning;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(level))
            {
                Said.Add(formatter(state, exception));
            }
        }
    }

    private CaptureHotkeys Create(IHotkeyBackend? backend, ILogger<CaptureHotkeys>? logger = null) =>
        new(_capture, _history, _list, _settings, backend, logger);

    [Fact]
    public async Task The_capture_and_reset_hotkeys_of_the_settings_are_registered_at_start()
    {
        await using var hotkeys = Create(_backend);

        await hotkeys.StartAsync(CancellationToken.None);

        Assert.Equal(["Alt+R", "F11"], _backend.Registered.Keys.Order());
        Assert.True(hotkeys.CaptureHotkeyRegistered);
    }

    [Fact]
    public async Task A_registered_capture_hotkey_keeps_the_frame_source_running_and_a_press_captures()
    {
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 0));
        _source.Processes.Add(new PresentingProcess(7, "Game"));
        await using var hotkeys = Create(_backend);

        await hotkeys.StartAsync(CancellationToken.None);

        // No view is open: the hotkey alone keeps the source watched and the target armed.
        await Eventually.True(() => _capture.Status.State == CaptureStates.Armed, "the hotkey did not arm the capture");

        _backend.Press("F11");
        await Eventually.True(() => _capture.Status.State == CaptureStates.Capturing, "the press did not start a capture");

        _backend.Press("F11");
        await Eventually.True(() => _capture.Status.State == CaptureStates.Processing, "the second press did not stop it");
    }

    [Fact]
    public async Task The_reset_hotkey_empties_the_history()
    {
        await using var hotkeys = Create(_backend);
        await hotkeys.StartAsync(CancellationToken.None);
        var changes = 0;
        _history.Changed += _ => changes++;

        _backend.Press("Alt+R");

        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task A_changed_gesture_is_registered_in_place_of_the_old_one()
    {
        await using var hotkeys = Create(_backend);
        await hotkeys.StartAsync(CancellationToken.None);

        _settings.Set(new CaptureSettingsPatch(Hotkey: "Ctrl+F9"));

        await Eventually.True(() => _backend.Registered.ContainsKey("Ctrl+F9") && !_backend.Registered.ContainsKey("F11"), "the new gesture was not registered");
    }

    [Fact]
    public async Task A_gesture_another_program_holds_is_reported_and_watches_nothing()
    {
        _backend.Taken.Add("F11");
        await using var hotkeys = Create(_backend);

        await hotkeys.StartAsync(CancellationToken.None);

        Assert.False(hotkeys.CaptureHotkeyRegistered);
        Assert.Contains(hotkeys.Problems, problem => problem.Contains("already taken", StringComparison.Ordinal));
        Assert.True(_backend.Registered.ContainsKey("Alt+R"));
        Assert.Equal(0, _source.WatchesStarted);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData(" ", null)]
    public async Task No_hotkey_in_the_settings_file_is_no_fault(string capture, string? reset)
    {
        var warnings = new Warnings();
        _settings.Load(new PersistedCaptureSettings { Hotkey = capture, ResetHistoryHotkey = reset! });
        await using var hotkeys = Create(_backend, warnings);

        await hotkeys.StartAsync(CancellationToken.None);

        Assert.Empty(_backend.Registered);
        Assert.False(hotkeys.CaptureHotkeyRegistered);
        Assert.Empty(hotkeys.Problems);
        Assert.Empty(warnings.Said);
        Assert.Equal(0, _source.WatchesStarted);

        // One nobody can press still is one, and the other is registered all the same.
        _settings.Load(new PersistedCaptureSettings { Hotkey = "Ctrl+Banana", ResetHistoryHotkey = "Alt+R" });
        await Eventually.True(() => _backend.Registered.ContainsKey("Alt+R"), "the reset hotkey was not registered");

        Assert.Contains("Ctrl+Banana", Assert.Single(warnings.Said), StringComparison.Ordinal);
        await Eventually.True(() => hotkeys.Problems.Count == 1, "the problem was not reported");
    }

    [Fact]
    public async Task Without_a_backend_or_with_an_unavailable_one_nothing_is_registered()
    {
        await using var none = Create(null);
        await none.StartAsync(CancellationToken.None);

        _backend.Availability = PlatformAvailability.Unavailable("No portal.");
        await using var unavailable = Create(_backend);
        await unavailable.StartAsync(CancellationToken.None);

        Assert.Empty(_backend.Registered);
        Assert.Equal(0, _source.WatchesStarted);
    }

    /// <summary>On Linux the daemon and the game may come after the service.</summary>
    [Fact]
    public async Task A_backend_that_works_only_later_is_registered_with_at_start()
    {
        _backend.Availability = PlatformAvailability.Unavailable("The daemon is not running.");
        _backend.Accepts = true;
        await using var hotkeys = Create(_backend);

        await hotkeys.StartAsync(CancellationToken.None);

        Assert.Equal(["Alt+R", "F11"], _backend.Registered.Keys.Order());
        Assert.True(hotkeys.CaptureHotkeyRegistered);
    }

    [Fact]
    public void The_capability_is_what_the_backend_says_at_that_moment()
    {
        IHotkeyBackend backend = _backend;
        var capabilities = new CaptureCapabilities(_source, backend);

        CapabilityDto Hotkeys() => Assert.Single(capabilities.GetCapabilities(), capability => capability.Id == CapabilityIds.Hotkeys);

        Assert.Equal(("Global hotkeys", CapabilityStates.Available, null), (Hotkeys().Name, Hotkeys().State, Hotkeys().Reason));

        _backend.Availability = PlatformAvailability.Unavailable("The game has to be restarted.");

        Assert.Equal((CapabilityStates.Unavailable, "The game has to be restarted."), (Hotkeys().State, Hotkeys().Reason));
    }

    /// <summary>On Linux the game gets the key as well; the settings say so through this capability.</summary>
    [Fact]
    public void Where_the_game_gets_the_key_too_a_capability_says_so()
    {
        var capabilities = new CaptureCapabilities(_source, _backend);

        Assert.DoesNotContain(capabilities.GetCapabilities(), capability => capability.Id == CaptureCapabilities.HotkeysReachTheGameCapability);

        _backend.KeysReachTheGame = true;
        var note = Assert.Single(capabilities.GetCapabilities(), capability => capability.Id == CaptureCapabilities.HotkeysReachTheGameCapability);

        Assert.Equal(CapabilityStates.Available, note.State);
        Assert.Contains("F11", note.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stopping_releases_the_hotkeys_and_the_frame_source()
    {
        var hotkeys = Create(_backend);
        await hotkeys.StartAsync(CancellationToken.None);
        await Eventually.True(() => _source.ActiveWatches == 1);

        await hotkeys.StopAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(5));

        Assert.Empty(_backend.Registered);
        await Eventually.True(() => _source.ActiveWatches == 0, "the source kept running");
    }
    [Fact]
    public async Task Stopping_gives_the_hotkeys_back_when_the_hosts_patience_is_already_over()
    {
        // The host cancels the token once its shutdown time is over; an exception here ended the service with a crash.
        await using var hotkeys = Create(_backend);
        await hotkeys.StartAsync(CancellationToken.None);
        Assert.Equal(2, _backend.Registered.Count);

        await hotkeys.StopAsync(new CancellationToken(canceled: true));

        Assert.Empty(_backend.Registered);
        Assert.False(hotkeys.CaptureHotkeyRegistered);

        // And the frame source with them.
        _time.Advance(TimeSpan.FromSeconds(5));
        await Eventually.True(() => _source.ActiveWatches == 0, "the hotkey kept the frame source running");
    }
}
