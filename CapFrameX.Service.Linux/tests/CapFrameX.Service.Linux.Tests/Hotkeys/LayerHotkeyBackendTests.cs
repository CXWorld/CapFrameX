using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Capture.Hotkeys;
using CapFrameX.Service.Linux.Capture.Protocol;
using CapFrameX.Service.Linux.Tests.Daemon;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Linux.Tests.Hotkeys;

/// <summary>The hotkeys the layers read: what is registered, what a press does, and when they work.</summary>
public sealed class LayerHotkeyBackendTests
{
    private readonly FakeLayers _layers = new();
    private readonly FakeTimeProvider _time = new();
    private readonly LayerHotkeyBackend _backend;

    public LayerHotkeyBackendTests() => _backend = new LayerHotkeyBackend(_layers, _time);

    private sealed class FakeLayers : ILayerHotkeys
    {
        public PlatformAvailability Availability { get; set; } = PlatformAvailability.Available;

        public bool? DaemonKnowsHotkeys { get; set; }

        public IReadOnlyList<LayerHotkeyProcess> HotkeyProcesses { get; set; } = [];

        public IReadOnlyList<LayerHotkey> Hotkeys { get; private set; } = [];

        public event Action<LayerHotkeyPress>? HotkeyPressed;

        public void SetHotkeys(IReadOnlyList<LayerHotkey> hotkeys) => Hotkeys = hotkeys;

        public void Press(uint id, int processId = 7) => HotkeyPressed?.Invoke(new LayerHotkeyPress(processId, id, 1));
    }

    /// <summary>Counts the calls of a hotkey's action, which run on the thread pool.</summary>
    private sealed class Counter
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Press() => Interlocked.Increment(ref _count);

        public Task Is(int count) => Eventually.Until(() => Count == count, $"press {count}");
    }

    [Fact]
    public async Task Registered_hotkeys_are_named_to_the_layers_until_they_are_released()
    {
        var capture = await _backend.RegisterAsync("F11", () => { });
        var reset = await _backend.RegisterAsync("alt + r", () => { });

        Assert.Equal([0xffc8u, 'r'], _layers.Hotkeys.Select(hotkey => hotkey.Keysym));
        Assert.Equal([0u, LayerProtocol.ModifierAlt], _layers.Hotkeys.Select(hotkey => hotkey.Modifiers));
        Assert.NotEqual(_layers.Hotkeys[0].Id, _layers.Hotkeys[1].Id);

        await capture.DisposeAsync();
        await capture.DisposeAsync();
        Assert.Equal('r', Assert.Single(_layers.Hotkeys).Keysym);

        await _backend.DisposeAsync();
        Assert.Empty(_layers.Hotkeys);
        await reset.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await _backend.RegisterAsync("F9", () => { }));
    }

    [Fact]
    public async Task A_press_runs_its_action_and_no_other()
    {
        var capture = new Counter();
        var reset = new Counter();
        await _backend.RegisterAsync("F11", capture.Press);
        await _backend.RegisterAsync("Alt+R", reset.Press);

        _layers.Press(_layers.Hotkeys[1].Id);
        await reset.Is(1);
        _layers.Press(_layers.Hotkeys[0].Id);
        await capture.Is(1);
        _layers.Press(4711);

        Assert.Equal((1, 1), (capture.Count, reset.Count));
    }

    /// <summary>A game and a helper that draws into its window may both report one press.</summary>
    [Fact]
    public async Task Two_reports_close_together_are_one_press()
    {
        var capture = new Counter();
        await _backend.RegisterAsync("F11", capture.Press);
        var id = _layers.Hotkeys[0].Id;

        _layers.Press(id, processId: 7);
        _time.Advance(TimeSpan.FromMilliseconds(249));
        _layers.Press(id, processId: 8);
        _time.Advance(TimeSpan.FromMilliseconds(1));
        _layers.Press(id);

        await capture.Is(2);
        Assert.Equal(2, capture.Count);
    }

    [Fact]
    public async Task A_press_after_the_release_does_nothing_and_an_action_that_fails_stops_nothing()
    {
        var capture = new Counter();
        var registration = await _backend.RegisterAsync("F11", capture.Press);
        var old = _layers.Hotkeys[0].Id;
        await registration.DisposeAsync();
        await _backend.RegisterAsync("F11", () =>
        {
            capture.Press();

            throw new InvalidOperationException("The capture is not there.");
        });

        _layers.Press(old);
        _layers.Press(_layers.Hotkeys[0].Id);
        await capture.Is(1);
        _time.Advance(TimeSpan.FromSeconds(1));
        _layers.Press(_layers.Hotkeys[0].Id);
        await capture.Is(2);
    }

    [Fact]
    public async Task What_cannot_be_registered_says_why()
    {
        await Assert.ThrowsAsync<ArgumentException>(async () => await _backend.RegisterAsync("F99", () => { }));
        await _backend.RegisterAsync("Ctrl+F11", () => { });

        var taken = await Assert.ThrowsAsync<InvalidOperationException>(async () => await _backend.RegisterAsync("control+f11", () => { }));
        Assert.Contains("already used", taken.Message, StringComparison.Ordinal);

        for (var key = 1; key < LayerProtocol.MaxHotkeys; key++)
        {
            await _backend.RegisterAsync($"F{key}", () => { });
        }

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await _backend.RegisterAsync("F12", () => { }));
        Assert.Equal(LayerProtocol.MaxHotkeys, _layers.Hotkeys.Count);
    }

    /// <summary>The daemon and the game may come after the service, so a registration never waits for them.</summary>
    [Fact]
    public async Task Without_a_daemon_it_gives_the_reason_and_takes_registrations_all_the_same()
    {
        _layers.Availability = PlatformAvailability.Unavailable("The capture daemon is not running.");

        Assert.False(_backend.Availability.IsAvailable);
        Assert.EndsWith("The capture daemon is not running.", _backend.Availability.Reason, StringComparison.Ordinal);
        Assert.True(_backend.AcceptsRegistrations);
        await _backend.RegisterAsync("F11", () => { });
        Assert.Single(_layers.Hotkeys);

        _layers.Availability = PlatformAvailability.Available;
        Assert.True(_backend.Availability.IsAvailable);
    }

    [Fact]
    public void An_older_daemon_is_a_reason_once_it_is_known()
    {
        Assert.True(_backend.Availability.IsAvailable);
        _layers.DaemonKnowsHotkeys = true;
        Assert.True(_backend.Availability.IsAvailable);
        _layers.DaemonKnowsHotkeys = false;
        Assert.Contains("from before the hotkeys", _backend.Availability.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LayerHotkeyState.Read, true, null)]
    [InlineData(LayerHotkeyState.Unknown, false, null)]
    [InlineData(LayerHotkeyState.Outdated, false, "Restart Game.exe")]
    [InlineData(LayerHotkeyState.Failed, false, "neither an X11 nor a Wayland window")]
    [InlineData(LayerHotkeyState.Failed, true, "does not let the CapFrameX layer read the keys of Game.exe")]
    public void The_game_that_runs_decides(LayerHotkeyState state, bool knownWindow, string? reason)
    {
        _layers.HotkeyProcesses = [new LayerHotkeyProcess("Game.exe", state, knownWindow)];

        Assert.Equal(reason is null, _backend.Availability.IsAvailable);

        if (reason is not null)
        {
            Assert.Contains(reason, _backend.Availability.Reason, StringComparison.Ordinal);
        }

        // Beside a game whose keys are read, one that cannot be read is not the whole truth.
        _layers.HotkeyProcesses = [.. _layers.HotkeyProcesses, new LayerHotkeyProcess("vkcube", LayerHotkeyState.Read, true)];
        Assert.True(_backend.Availability.IsAvailable);
    }

    [Fact]
    public void Its_name_says_where_the_hotkeys_work() =>
        Assert.Equal("Hotkeys while the game has the focus", _backend.Name);

    /// <summary>The game gets the key too, and Unreal games switch to a window on F11 with any modifier.</summary>
    [Fact]
    public void The_game_gets_the_key_too_so_the_default_is_not_F11()
    {
        IHotkeyBackend backend = _backend;

        Assert.True(backend.KeysReachTheGame);
        Assert.Equal("F10", backend.DefaultCaptureGesture);
        Assert.True(HotkeyGesture.TryParse(backend.DefaultCaptureGesture, out var gesture) && LinuxKeys.TryTranslate(gesture, 1, out _));
    }
}
