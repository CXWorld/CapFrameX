using CapFrameX.Contracts.Overlay;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Overlay.Rtss;
using CapFrameX.Service.Windows.Overlay.Tests.Rtss;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Windows.Overlay.Tests;

public sealed class WindowsOverlayBackendTests : IAsyncDisposable
{
    private const string Scene = """{"version":1,"root":{"type":"panel"}}""";
    private const string Other = """{"version":1,"root":{"type":"text","text":"Größe"}}""";
    private const int Game = 4711;
    private const int NextGame = 4712;

    private readonly PublishedOverlay _published = new();
    private readonly FakePolicy _policy = new();
    private readonly FakeTimeProvider _time = new();
    private readonly List<FakeRenderer> _renderers = [];
    private readonly WindowsOverlayBackend _backend;
    private readonly List<FakeWindow> _windows = [];
    private readonly FakeDisplays _displays = new();
    private readonly FakeRtss _rtss = new();
    private readonly FakeRtssServer _rtssServer = new();
    private OverlayOptions _options = new();
    private bool _windowsComeAtOnce = true;
    private bool _legacyRuns;
    private int _changes;

    public WindowsOverlayBackendTests()
    {
        _backend = Create();
        _backend.StateChanged += () => _changes++;
    }

    private FakeRenderer Renderer => _renderers[^1];

    private FakeWindow Window => _windows[^1];

    public async ValueTask DisposeAsync()
    {
        await _backend.DisposeAsync();
        _rtss.Dispose();
    }

    private WindowsOverlayBackend Create() => new(
        _published.Names,
        () =>
        {
            _renderers.Add(new FakeRenderer(_published));

            return _renderers[^1];
        },
        (processId, ready) =>
        {
            _windows.Add(new FakeWindow { IsRunning = _windowsComeAtOnce });

            return new HookFreeRenderer(
                processId, _ => _windows[^1], _displays.Displays, ready, _time, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        },
        _policy,
        () => _legacyRuns,
        _time,
        createRtss: changed => new RtssRenderer(_rtss.Open(), _rtssServer.Server, changed, _time, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance),
        hasRtss: () => _rtssServer.Installed is not null);

    /// <summary>In the order of <c>OverlayCoordinator.ApplyAsync</c>.</summary>
    private async Task ShowAsync(string scene = Scene, string values = """{"fps":60}""", int target = Game)
    {
        await _backend.SetOptionsAsync(_options);
        await _backend.ApplyAsync(scene);
        await _backend.PublishValuesAsync(values);
        await _backend.SetTargetAsync(target);
        await _backend.SetVisibleAsync(true);
    }

    private async Task ChooseAsync(OverlayWay way, string? display = null)
    {
        _options = new OverlayOptions(Way: way, Display: display);
        await _backend.SetOptionsAsync(_options);
    }

    private const string Rows = """{"version":1,"root":{"type":"panel","children":[{"type":"metric","key":"fps","label":"FPS"}]}}""";

    private const string OurPlace = "CapFrameX 2.0 (1000)";

    [Fact]
    public async Task Rtss_shows_the_readings_and_nothing_of_ours_is_in_the_game()
    {
        await ShowAsync(Rows);
        Assert.True(Renderer.Switches[^1].Visible);
        _rtss.AddGame(0, Game, 2560, 1440);

        await ChooseAsync(OverlayWay.Rtss);

        Assert.Equal(OurPlace, _rtss.Owner(1));
        Assert.Contains("60", _rtss.TextOf(1));
        Assert.Equal(new OverlayBackendState(OverlayDelivery.Drawing, OverlayDeliveryPaths.Rtss, null, 2560, 1440), _backend.State);
        Assert.True(Renderer.Disposed);
        Assert.False(_published.AnythingExists);
        Assert.Empty(_windows);

        // Another refresh, another number.
        await _backend.PublishValuesAsync("""{"fps":61}""");
        Assert.Contains("61", _rtss.TextOf(1));
    }

    [Theory]
    [InlineData(OverlayWay.InGame)]
    [InlineData(OverlayWay.HookFree)]
    public async Task After_a_change_to_another_way_nothing_is_left_in_rtss(OverlayWay way)
    {
        _options = new OverlayOptions(Way: OverlayWay.Rtss);
        await ShowAsync(Rows);
        Assert.Equal(OurPlace, _rtss.Owner(1));

        await ChooseAsync(way);

        Assert.Equal((string.Empty, string.Empty), (_rtss.Owner(1), _rtss.TextOf(1)));
        await _backend.PublishValuesAsync("""{"fps":61}""");
        Assert.Equal(string.Empty, _rtss.Owner(1));
    }

    [Fact]
    public async Task Hidden_without_a_game_and_at_the_end_nothing_is_left_in_rtss()
    {
        _options = new OverlayOptions(Way: OverlayWay.Rtss);
        await ShowAsync(Rows);

        await _backend.SetVisibleAsync(false);
        await _backend.PublishValuesAsync("""{"fps":61}""");
        Assert.Equal((string.Empty, OverlayDelivery.Hidden), (_rtss.Owner(1), _backend.State.Delivery));

        await _backend.SetVisibleAsync(true);
        Assert.Equal(OurPlace, _rtss.Owner(1));

        await _backend.SetTargetAsync(null);
        await _backend.PublishValuesAsync("""{"fps":62}""");
        Assert.Equal((string.Empty, OverlayDelivery.Waiting), (_rtss.Owner(1), _backend.State.Delivery));

        await _backend.SetTargetAsync(NextGame);
        Assert.Equal(OurPlace, _rtss.Owner(1));

        await _backend.ApplyAsync(null);
        Assert.Equal((string.Empty, OverlayBackendState.Off), (_rtss.Owner(1), _backend.State));

        await ShowAsync(Rows);
        Assert.Equal(OurPlace, _rtss.Owner(1));
        await _backend.DisposeAsync();
        Assert.Equal(string.Empty, _rtss.Owner(1));
    }

    [Fact]
    public async Task Rtss_is_left_to_version_one_as_well()
    {
        _options = new OverlayOptions(Way: OverlayWay.Rtss);
        await ShowAsync(Rows);

        _legacyRuns = true;
        await _backend.PublishValuesAsync("""{"fps":61}""");

        Assert.Equal(string.Empty, _rtss.Owner(1));
        Assert.Contains("1.x is running", _backend.State.Detail);
    }

    [Fact]
    public async Task Rtss_is_offered_where_it_is_and_where_it_was_chosen()
    {
        Assert.Equal([OverlayWay.InGame, OverlayWay.HookFree, OverlayWay.Rtss], _backend.Ways);

        _rtssServer.Installed = null;
        Assert.Equal([OverlayWay.InGame, OverlayWay.HookFree], _backend.Ways);

        // Whoever chose it sees that it is missing, also without a game, and gets nothing else in its place.
        _rtss.Sign(0);
        _options = new OverlayOptions(Way: OverlayWay.Rtss);
        await ShowAsync(Rows, target: 0);
        Assert.Contains(OverlayWay.Rtss, _backend.Ways);
        Assert.Equal((OverlayDelivery.Failed, OverlayDeliveryPaths.Rtss), (_backend.State.Delivery, _backend.State.Path));
        Assert.Contains("not installed", _backend.State.Detail);
        await _backend.SetTargetAsync(Game);
        Assert.Empty(_renderers);
        Assert.Empty(_windows);
    }

    [Fact]
    public async Task Nothing_exists_before_an_overlay_is_to_be_seen_and_nothing_after_its_end()
    {
        await _backend.SetTargetAsync(Game);
        await _backend.SetVisibleAsync(true);
        await _backend.PublishValuesAsync("{}");
        await _backend.SetOptionsAsync(new OverlayOptions(150));

        Assert.False(_published.AnythingExists);
        Assert.Empty(_renderers);
        Assert.Equal(OverlayBackendState.Off, _backend.State);

        await _backend.ApplyAsync(Scene);

        Assert.Equal(Game, _published.Design?.Target);

        await _backend.ApplyAsync(null);

        Assert.False(_published.AnythingExists);
        Assert.True(Renderer.Disposed);
        Assert.Equal(OverlayBackendState.Off, _backend.State);
    }

    [Fact]
    public async Task A_design_that_is_switched_off_or_has_no_game_creates_no_shared_memory()
    {
        await _backend.ApplyAsync(Scene);
        await _backend.PublishValuesAsync("{}");
        await _backend.SetTargetAsync(Game);

        Assert.False(_published.AnythingExists);
        Assert.Equal(OverlayDelivery.Hidden, _backend.State.Delivery);

        await _backend.SetTargetAsync(null);
        await _backend.SetVisibleAsync(true);

        Assert.False(_published.AnythingExists);
        Assert.Equal(OverlayDelivery.Waiting, _backend.State.Delivery);
    }

    [Fact]
    public async Task The_game_reads_the_design_its_values_and_the_options()
    {
        await _backend.SetOptionsAsync(new OverlayOptions(250, OverlayAnchor.BottomRight, 12, 34, ScaleWithResolution: true));
        await _backend.ApplyAsync(Other);
        await _backend.PublishValuesAsync("""{"name":"Größe 中文"}""");
        await _backend.SetTargetAsync(Game);
        await _backend.SetVisibleAsync(true);

        var design = Assert.NotNull(_published.Design);

        Assert.Equal((Game, true, Other, """{"name":"Größe 中文"}"""), (design.Target, design.Enabled, design.Template, design.Values));

        // Bit 3 with the zoom in bits 16 to 23, bit 5 for the resolution, and bit 7, which the channel always sets.
        Assert.Equal((Game, 0, 8u | (250u << 16) | 32u | 128u), _published.Metrics);
        Assert.Equal((3, 12, 34), (_published.Placement?.Anchor, _published.Placement?.X, _published.Placement?.Y));
    }

    [Fact]
    public async Task A_show_publishes_before_the_renderer_may_draw()
    {
        await ShowAsync();

        Assert.Equal((true, Game, Game), Renderer.Switches[^1]);
        Assert.DoesNotContain(Renderer.Switches, at => at.Visible && at.DesignTarget != Game);
    }

    [Fact]
    public async Task A_hide_stops_the_renderer_before_the_overlay_is_withdrawn()
    {
        await ShowAsync();
        Renderer.Switches.Clear();

        await _backend.SetVisibleAsync(false);

        Assert.Equal([(false, Game, Game)], Renderer.Switches);
        Assert.Equal(0, _published.Metrics?.Target);
        Assert.False(_published.Design?.Enabled);
        Assert.Equal(OverlayDelivery.Hidden, _backend.State.Delivery);
    }

    [Fact]
    public async Task The_end_stops_the_renderer_first_as_well()
    {
        await ShowAsync();
        Renderer.Switches.Clear();

        await _backend.ApplyAsync(null);

        Assert.Equal((false, Game, Game), Renderer.Switches[0]);
    }

    [Fact]
    public async Task A_design_is_shown_again_after_a_hide_with_everything_it_had()
    {
        await ShowAsync();
        var before = _published.Design;
        var place = _published.Placement;

        await _backend.SetVisibleAsync(false);
        await _backend.SetVisibleAsync(true);

        // The same numbers: the renderer in the game kept the scene. The place is told again, in case it did not.
        Assert.Equal(before?.TemplateRevision, _published.Design?.TemplateRevision);
        Assert.Equal(before?.Template, _published.Design?.Template);
        Assert.NotEqual(place?.Sequence, _published.Placement?.Sequence);
    }

    [Fact]
    public async Task Another_design_goes_out_in_one_piece_with_its_values()
    {
        await ShowAsync();

        await _backend.ApplyAsync(Other);

        Assert.Equal((Scene, """{"fps":60}"""), (_published.Design?.Template, _published.Design?.Values));

        await _backend.PublishValuesAsync("""{"name":"x"}""");

        Assert.Equal((Other, """{"name":"x"}"""), (_published.Design?.Template, _published.Design?.Values));
    }

    [Fact]
    public async Task Only_the_values_keep_the_overlay_alive()
    {
        await ShowAsync();
        var first = Assert.NotNull(_published.Design);

        await _backend.PublishValuesAsync("""{"fps":60}""");
        var second = Assert.NotNull(_published.Design);

        Assert.Equal(first.ValuesRevision, second.ValuesRevision);
        Assert.True(second.WrittenAt > first.WrittenAt);

        await _backend.PublishValuesAsync("""{"fps":61}""");
        var third = Assert.NotNull(_published.Design);

        Assert.True(third.ValuesRevision > second.ValuesRevision);

        // A service whose refreshes stand still leaves the overlay to the reader's expiry.
        _time.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(third.WrittenAt, _published.Design?.WrittenAt);
    }

    [Fact]
    public async Task Another_game_gets_the_overlay_and_the_one_before_is_forgotten()
    {
        await ShowAsync();

        await _backend.SetTargetAsync(NextGame);

        Assert.Equal((NextGame, NextGame, NextGame), (_published.Design?.Target, _published.Metrics?.Target, Renderer.Target));
        Assert.Equal([Game], _policy.Forgotten);

        await _backend.SetTargetAsync(null);

        Assert.Equal((0, 0, 0), (_published.Design?.Target, _published.Metrics?.Target, Renderer.Target));
        Assert.Equal(OverlayDelivery.Waiting, _backend.State.Delivery);
    }

    [Fact]
    public async Task Options_reach_a_shown_overlay_at_once()
    {
        await ShowAsync();

        await _backend.SetOptionsAsync(new OverlayOptions(80, OverlayAnchor.TopCenter, 1, 2));

        Assert.Equal(80u, (_published.Metrics?.Flags >> 16) & 0xFF);
        Assert.Equal((4, 1, 2), (_published.Placement?.Anchor, _published.Placement?.X, _published.Placement?.Y));
    }

    [Fact]
    public async Task A_design_larger_than_the_channel_is_refused_and_the_one_before_stays()
    {
        await ShowAsync();
        var large = $$"""{"version":1,"picture":"{{new string('a', WindowsOverlayBackend.MaximumSceneBytes)}}"}""";

        var refusal = await Assert.ThrowsAsync<OverlaySceneException>(() => _backend.ApplyAsync(large).AsTask());

        Assert.Contains("1.0 MB", refusal.Message);
        await _backend.PublishValuesAsync("{}");
        Assert.Equal(Scene, _published.Design?.Template);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nothing")]
    [InlineData("[1]")]
    public async Task What_is_no_design_is_refused(string json) =>
        await Assert.ThrowsAsync<OverlaySceneException>(() => _backend.ApplyAsync(json).AsTask());

    [Fact]
    public async Task Values_larger_than_the_channel_are_left_out()
    {
        await ShowAsync();

        await _backend.PublishValuesAsync($$"""{"a":"{{new string('a', WindowsOverlayBackend.MaximumSceneBytes)}}"}""");

        Assert.Equal("""{"fps":60}""", _published.Design?.Values);
    }

    [Fact]
    public async Task While_version_1_runs_the_overlay_is_unavailable_and_nothing_is_touched()
    {
        _legacyRuns = true;

        Assert.False(_backend.Availability.IsAvailable);
        Assert.Contains("CapFrameX 1.x", _backend.Availability.Reason);

        await ShowAsync();

        Assert.False(_published.AnythingExists);
        Assert.Empty(_renderers);
        Assert.Equal((OverlayDelivery.Waiting, LegacyApplication.Reason), (_backend.State.Delivery, _backend.State.Detail));
    }

    [Fact]
    public async Task Version_1_takes_the_overlay_over_unhidden_and_gives_it_back_when_it_ends()
    {
        await ShowAsync();
        var first = Renderer;
        first.Switches.Clear();

        _legacyRuns = true;
        _time.Advance(WindowsOverlayBackend.WatchInterval);

        // Not hidden: the event is version 1's as well now.
        Assert.Empty(first.Switches);
        Assert.True(first.Disposed);
        Assert.False(_published.AnythingExists);
        Assert.Equal(LegacyApplication.Reason, _backend.State.Detail);

        await _backend.PublishValuesAsync("""{"fps":75}""");

        Assert.False(_published.AnythingExists);

        _legacyRuns = false;
        _time.Advance(WindowsOverlayBackend.WatchInterval);

        Assert.Equal((Game, """{"fps":75}"""), (_published.Design?.Target, _published.Design?.Values));
        Assert.Equal((true, Game, Game), Renderer.Switches[^1]);
        Assert.Equal(OverlayDelivery.Drawing, _backend.State.Delivery);
        Assert.True(_backend.Availability.IsAvailable);
    }

    [Fact]
    public async Task A_game_with_an_anti_cheat_gets_nothing_in_it_and_a_window_above_it()
    {
        _policy.Verdicts[Game] = new TargetVerdict(false, "anti-cheat module beclient.dll is loaded", Final: true);

        await ShowAsync();

        Assert.False(_published.AnythingExists);
        Assert.Equal(0, Renderer.Target);
        Assert.Equal((OverlayDelivery.Drawing, "hookFree"), (_backend.State.Delivery, _backend.State.Path));
        Assert.Contains("beclient.dll", _backend.State.Detail);
        Assert.Contains("show", Window.Told);
    }

    [Fact]
    public async Task A_later_judgement_holds_at_once()
    {
        _policy.Verdicts[Game] = new TargetVerdict(false, "module scan returned no modules");
        await ShowAsync();

        Assert.Equal(OverlayDelivery.Waiting, _backend.State.Delivery);

        _policy.Judge(Game, new TargetVerdict(true));

        Assert.Equal(Game, _published.Design?.Target);
        Assert.Equal(OverlayDelivery.Drawing, _backend.State.Delivery);

        _policy.Judge(Game, new TargetVerdict(false, "anti-cheat module x", Final: true));

        Assert.Equal(0, _published.Metrics?.Target);
        Assert.Equal((OverlayDelivery.Drawing, "hookFree"), (_backend.State.Delivery, _backend.State.Path));
    }

    [Fact]
    public async Task The_state_follows_the_renderer_once_per_second_while_the_overlay_is_shown()
    {
        await ShowAsync();

        Assert.Equal(new OverlayBackendState(OverlayDelivery.Drawing, "vulkanLayer", null, 2560, 1440), _backend.State);

        _changes = 0;
        Renderer.Status = new HookOverlayStatus(EHookOverlayStatus.Idle, runtime: "Vulkan", detail: "paused");
        _time.Advance(WindowsOverlayBackend.WatchInterval);

        Assert.Equal((OverlayDelivery.Waiting, "paused", 1), (_backend.State.Delivery, _backend.State.Detail, _changes));

        _time.Advance(WindowsOverlayBackend.WatchInterval);

        Assert.Equal(1, _changes);

        await _backend.SetVisibleAsync(false);
        var looks = Renderer.Looks;
        _time.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(looks, Renderer.Looks);
    }

    [Theory]
    [InlineData(EHookOverlayStatus.Active, OverlayDelivery.Drawing)]
    [InlineData(EHookOverlayStatus.Hidden, OverlayDelivery.Hidden)]
    [InlineData(EHookOverlayStatus.Error, OverlayDelivery.Failed)]
    [InlineData(EHookOverlayStatus.Unavailable, OverlayDelivery.Failed)]
    [InlineData(EHookOverlayStatus.Blocked, OverlayDelivery.Unreachable)]
    [InlineData(EHookOverlayStatus.RestartPending, OverlayDelivery.Unreachable)]
    [InlineData(EHookOverlayStatus.Disabled, OverlayDelivery.Waiting)]
    [InlineData(EHookOverlayStatus.Waiting, OverlayDelivery.Waiting)]
    [InlineData(EHookOverlayStatus.Injecting, OverlayDelivery.Waiting)]
    [InlineData(EHookOverlayStatus.Injected, OverlayDelivery.Waiting)]
    [InlineData(EHookOverlayStatus.Initializing, OverlayDelivery.Waiting)]
    [InlineData(EHookOverlayStatus.Idle, OverlayDelivery.Waiting)]
    [InlineData(EHookOverlayStatus.Probing, OverlayDelivery.Waiting)]
    public void Every_status_of_version_1_has_its_delivery(EHookOverlayStatus status, OverlayDelivery delivery) =>
        Assert.Equal(delivery, WindowsOverlayBackend.Describe(new HookOverlayStatus(status)).Delivery);

    [Fact]
    public void The_list_of_statuses_is_complete() =>
        Assert.Equal(13, Enum.GetValues<EHookOverlayStatus>().Length); // a new one of 1.9 needs a line above

    [Fact]
    public async Task A_service_that_was_restarted_numbers_its_designs_anew()
    {
        await ShowAsync();
        var before = Assert.NotNull(_published.Design);
        await _backend.DisposeAsync();

        await using var next = Create();
        await next.ApplyAsync(Scene);
        await next.PublishValuesAsync("{}");
        await next.SetTargetAsync(Game);
        await next.SetVisibleAsync(true);

        // The game may have kept the shared memory, and with it the old numbers.
        Assert.True(_published.Design?.TemplateRevision > before.TemplateRevision);
        Assert.True(_published.Design?.ValuesRevision > before.ValuesRevision);
    }

    [Fact]
    public async Task After_the_end_a_design_is_refused_and_everything_else_ignored()
    {
        await _backend.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => _backend.ApplyAsync(Scene).AsTask());
        await _backend.SetTargetAsync(Game);
        await _backend.SetVisibleAsync(true);
        await _backend.PublishValuesAsync("{}");

        Assert.False(_published.AnythingExists);
    }

    private const string WithDisplayTimes = """
        { "version": 1, "root": { "type": "panel", "children": [ { "type": "text", "text": "x" }, { "type": "panel", "children": [
            { "type": "chart", "series": "frametimes", "lines": [ { "kind": "value", "series": "frametimes" }, { "kind": "stutter", "series": "displaytimes" } ] } ] } ] } }
        """;

    private void Present(double atMs, double? displayed = 16, int process = Game, double frame = 16) => _backend.OnFrame(
        new FrameSample { ProcessId = process, TimeInSeconds = atMs / 1000, MsBetweenPresents = frame, MsBetweenDisplayChange = displayed, Runtime = "DXGI" });

    private IEnumerable<double> Times => _published.Frames!.Select(frame => Math.Round(frame.At, 6));

    [Theory]
    [InlineData("""{"version":1,"root":{"type":"chart","series":"displaytimes"}}""", true)]
    [InlineData("""{"version":1,"root":{"type":"chart","series":"frametimes","lines":[{"series":"frametimes"},{"kind":"stutter","series":"displaytimes"}]}}""", true)]
    [InlineData(WithDisplayTimes, true)]
    [InlineData("""{"version":1,"root":{"type":"chart","series":"frametimes","lines":[{"kind":"stutter","series":"frametimes"}]}}""", false)]
    [InlineData("""{"version":1,"root":{"type":"chart","series":"framespersecond"}}""", false)]
    [InlineData("""{"version":1,"root":{"type":"text","series":"displaytimes","text":"displaytimes"}}""", false)]
    [InlineData("""{"version":1,"root":{"type":"panel","editor":{"children":[{"type":"chart","series":"displaytimes"}]},"children":[]}}""", false)]
    public async Task The_charts_draw_presentmons_frames_where_a_design_shows_display_times(string scene, bool expected)
    {
        await ShowAsync(scene);
        Present(1000);

        Assert.Equal(expected, _published.Frames is not null);
        Assert.Equal(expected ? 1u : 0u, _published.Metrics?.Flags & 1);

        // 1.9's delay, in steps of 50 ms: they come in waves, and the renderer's own delay is shorter than those.
        Assert.Equal(expected ? 50u : 0u, _published.Metrics?.Flags >> 24);
        Assert.Equal(expected ? 16u : 0u, _published.Metrics?.Flags & 16);

        await _backend.ApplyAsync(null);
        Assert.False(_published.AnythingExists);
    }

    [Fact]
    public async Task Every_frame_of_the_target_that_was_one_is_in_the_ring()
    {
        await ShowAsync(WithDisplayTimes);

        // Two of a pair begin together: the generated one long after the pair before, the real one right behind it.
        Present(1000, displayed: 10, frame: 19.9);
        Present(1000, displayed: 11, frame: 0.1);
        Present(1020, displayed: null);
        Present(1040, displayed: 0);
        Present(1060, displayed: 20_000);

        Present(1080, frame: 0);
        Present(1080, frame: double.NaN);
        Present(1080, frame: 10_000);
        Present(0);
        Present(1080, process: NextGame);

        Assert.Equal([(1000, 19.9, 10), (1000, 0.1, 11), (1020, 16, 0), (1040, 16, 0), (1060, 16, 0)], _published.Frames!.Select(
            frame => (Math.Round(frame.At, 6), frame.Frame, frame.Displayed)));

        // The renderer hears of all of them, and looks for itself which are the target's.
        Assert.Equal(10, Renderer.Frames.Count);
    }

    [Fact]
    public async Task The_ring_goes_on_through_a_hide_and_never_into_another_game()
    {
        await ShowAsync(WithDisplayTimes);
        Present(1000);
        await _backend.SetVisibleAsync(false);
        Present(1016);
        await _backend.SetVisibleAsync(true);
        Present(1032);

        Assert.Equal([1000, 1016, 1032], Times);

        // The game holds the ring open, as the hook in it does.
        using var held = System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting(_published.Names.Frames);

        await _backend.SetTargetAsync(NextGame);
        Assert.Empty(_published.Frames!);
        Present(1048);
        Present(1050, process: NextGame);
        Assert.Equal([1050], Times);

        // Also where the target changes while nothing is shown.
        await _backend.SetVisibleAsync(false);
        await _backend.SetTargetAsync(Game);
        Present(1064, process: NextGame);
        Present(1066);
        await _backend.SetVisibleAsync(true);
        Assert.Empty(_published.Frames!);
        Present(1080);
        Assert.Equal([1080], Times);
    }

    [Fact]
    public async Task The_ring_ends_with_the_design_that_needs_it()
    {
        await ShowAsync(WithDisplayTimes);
        await _backend.ApplyAsync(Scene);
        await _backend.PublishValuesAsync("{}");

        Assert.Null(_published.Frames);
        Assert.Equal(0u, _published.Metrics?.Flags & 1);

        await _backend.ApplyAsync(WithDisplayTimes);
        await _backend.PublishValuesAsync("{}");
        Present(1000);
        Assert.Equal([1000], Times);

        // A game the overlay must stay out of.
        _policy.Judge(Game, new TargetVerdict(false, "anti-cheat", Final: true));
        Assert.Null(_published.Frames);
        _policy.Judge(Game, new TargetVerdict(true));
        Assert.NotNull(_published.Frames);

        // 1.x writes a ring of that name as well.
        _legacyRuns = true;
        await _backend.PublishValuesAsync("{}");
        Assert.Null(_published.Frames);
        Present(1016);
    }

    [Fact]
    public async Task A_reason_that_may_pass_makes_no_window()
    {
        _policy.Verdicts[Game] = new TargetVerdict(false, "module scan failed (299)");

        await ShowAsync();
        _time.Advance(TimeSpan.FromMinutes(1));

        Assert.Empty(_windows);
        Assert.Equal(OverlayDelivery.Waiting, _backend.State.Delivery);
    }

    [Fact]
    public async Task A_game_nothing_can_draw_in_gets_a_window_once_that_is_known()
    {
        await ShowAsync();
        Assert.Empty(_windows);

        // Direct3D 9, as its pictures say.
        Renderer.NeverDraws = true;
        _time.Advance(WindowsOverlayBackend.WatchInterval);

        Assert.Equal(["start", $"scene {Scene.Length} {{\"fps\":60}}", "place 1 0 30 30", "size 1 False", "show"], Window.News());
        Assert.Equal((OverlayDelivery.Drawing, "hookFree"), (_backend.State.Delivery, _backend.State.Path));
        Assert.Contains("Direct3D 9", _backend.State.Detail);

        // Nothing is left in the game for it, and the renderer goes on looking.
        Assert.Equal(0, _published.Metrics?.Target);
        Assert.False(Renderer.Switches[^1].Visible);
        Assert.Equal(Game, Renderer.Target);

        // Another game of the usual kind: the window goes, and the overlay is in the game again.
        Renderer.NeverDraws = false;
        await _backend.SetTargetAsync(NextGame);

        Assert.True(Window.Disposed);
        Assert.Equal(NextGame, _published.Metrics?.Target);
        Assert.Equal("vulkanLayer", _backend.State.Path);

        // None at all.
        Renderer.NeverDraws = true;
        _time.Advance(WindowsOverlayBackend.WatchInterval);
        Assert.Equal(2, _windows.Count);
        await _backend.SetTargetAsync(null);
        Assert.True(Window.Disposed);
        Assert.Equal(OverlayDelivery.Waiting, _backend.State.Delivery);
    }

    [Fact]
    public async Task The_window_stays_through_a_hide_and_goes_with_the_design()
    {
        _policy.Verdicts[Game] = new TargetVerdict(false, "anti-cheat", Final: true);

        // Switched off, there is none yet.
        await _backend.ApplyAsync(Scene);
        await _backend.SetTargetAsync(Game);
        Assert.Empty(_windows);

        await _backend.PublishValuesAsync("""{"fps":60}""");
        await _backend.SetVisibleAsync(true);
        Window.News();
        await _backend.SetVisibleAsync(false);

        Assert.Equal(["hide Cloak"], Window.News());
        Assert.Equal(OverlayDelivery.Hidden, _backend.State.Delivery);

        await _backend.PublishValuesAsync("""{"fps":61}""");
        await _backend.SetVisibleAsync(true);

        Assert.Equal(["""values {"fps":61}""", "show"], Window.News());
        Assert.Single(_windows);

        await _backend.ApplyAsync(null);
        Assert.True(Window.Disposed);
        Assert.Equal(OverlayBackendState.Off, _backend.State);
    }

    [Fact]
    public async Task A_window_that_was_chosen_takes_the_place_of_everything_in_the_game()
    {
        await ShowAsync();
        var inGame = Renderer;

        await ChooseAsync(OverlayWay.HookFree);

        Assert.False(_published.AnythingExists);
        Assert.False(inGame.Switches[^1].Visible); // the hook in the game is told before it is let go
        Assert.True(inGame.Disposed);
        Assert.Equal((OverlayDelivery.Drawing, "hookFree", null), (_backend.State.Delivery, _backend.State.Path, _backend.State.Detail));

        // It goes to another display as it is.
        await ChooseAsync(OverlayWay.HookFree, @"\\.\DISPLAY1");
        Assert.Contains("place 0 0 30 30", Assert.Single(_windows).Told);

        await ChooseAsync(OverlayWay.InGame);
        Assert.True(Window.Disposed);
        Assert.Equal(2, _renderers.Count);
        Assert.Equal(Game, _published.Metrics?.Target);
        Assert.Equal("vulkanLayer", _backend.State.Path);

        // For a design that is chosen later as well, and without a look into the game.
        await _backend.ApplyAsync(null);
        await ChooseAsync(OverlayWay.HookFree);
        var asked = _policy.Asked;
        await ShowAsync();
        Assert.Equal((2, 2, asked), (_renderers.Count, _windows.Count, _policy.Asked));
    }

    [Fact]
    public async Task What_became_of_the_window_is_said()
    {
        _windowsComeAtOnce = false;
        _displays.Planes = 1;
        await ChooseAsync(OverlayWay.HookFree);
        await ShowAsync();

        Assert.Equal((OverlayDelivery.Waiting, null), (_backend.State.Delivery, _backend.State.Warning));

        // It comes up on a thread of its own, and is shown then and not with the next values.
        Window.IsRunning = true;
        _time.Advance(HookFreeRenderer.StartInterval);

        Assert.Equal(OverlayDelivery.Drawing, _backend.State.Delivery);
        Assert.Contains("(MPO)", _backend.State.Warning);

        Window.Takes = false;
        await _backend.ApplyAsync(Other);
        await _backend.PublishValuesAsync("{}");
        Assert.Equal((OverlayDelivery.Rejected, null), (_backend.State.Delivery, _backend.State.Warning));

        Window.Takes = true;
        await _backend.ApplyAsync(Scene);
        await _backend.PublishValuesAsync("{}");
        Assert.Equal(OverlayDelivery.Drawing, _backend.State.Delivery);

        // Its thread ended.
        Window.IsRunning = false;
        await _backend.PublishValuesAsync("{}");
        Assert.Equal(OverlayDelivery.Failed, _backend.State.Delivery);
    }

    [Fact]
    public async Task A_window_that_never_comes_is_not_waited_for_forever()
    {
        _windowsComeAtOnce = false;
        await ChooseAsync(OverlayWay.HookFree);
        await ShowAsync();
        _time.Advance(HookFreeRenderer.StartPatience);

        Assert.Equal((OverlayDelivery.Failed, "hookFree"), (_backend.State.Delivery, _backend.State.Path));
    }

    [Fact]
    public async Task The_window_goes_when_version_1_starts_and_comes_back()
    {
        await ChooseAsync(OverlayWay.HookFree);
        await ShowAsync();
        _legacyRuns = true;
        _time.Advance(WindowsOverlayBackend.WatchInterval);
        Assert.True(Window.Disposed);

        _legacyRuns = false;
        _time.Advance(WindowsOverlayBackend.WatchInterval);
        Assert.Equal(2, _windows.Count);
        Assert.Equal(OverlayDelivery.Drawing, _backend.State.Delivery);
    }
}
