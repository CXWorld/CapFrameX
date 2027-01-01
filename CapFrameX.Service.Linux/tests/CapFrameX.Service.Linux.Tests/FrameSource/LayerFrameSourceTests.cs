using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Capture.FrameSource;
using CapFrameX.Service.Linux.Capture.Protocol;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Linux.Tests.FrameSource;

/// <summary>
/// The Linux frame source against a layer link that lives in memory: starting the link on demand,
/// listing the processes that present, handing each subscriber its process' frames, and surviving
/// a link that goes away.
/// </summary>
/// <remarks>
/// No daemon, no layer and no Linux is involved here; what the link does on a real system is the
/// business of <c>DaemonLayerLinkTests</c>, and of a test run on Linux that does not exist yet.
/// </remarks>
public sealed class LayerFrameSourceTests
{
    private const int Game = 15240;
    private const int Launcher = 1880;

    private const string InspectedPath = "/opt/stk/bin/supertuxkart";

    private static readonly FrameMetrics DisplayTiming =
        FrameMetrics.DisplayChange | FrameMetrics.RenderComplete | FrameMetrics.UntilDisplayed;

    private sealed class FakeLink : ILayerLink
    {
        public int Starts;
        public int Stops;

        /// <summary>Every request and release, in order.</summary>
        public List<string> Calls { get; } = [];

        /// <summary>What is requested right now.</summary>
        public HashSet<int> Requested { get; } = [];

        public ILayerLinkListener? Listener { get; private set; }

        public PlatformAvailability Availability { get; set; } = PlatformAvailability.Available;

        public string Version { get; set; } = string.Empty;

        public FrameMetrics Metrics { get; set; }

        public void Start(ILayerLinkListener listener)
        {
            Starts++;
            Listener = listener;
        }

        public void Stop()
        {
            Stops++;
            Listener = null;
            Requested.Clear();
        }

        public void RequestFrames(int processId)
        {
            Calls.Add($"request {processId}");
            Requested.Add(processId);
        }

        public void ReleaseFrames(int processId)
        {
            Calls.Add($"release {processId}");
            Requested.Remove(processId);
        }

        public void Announce(
            int processId,
            string name,
            string? path = null,
            FrameMetrics metrics = FrameMetrics.None,
            string engine = "",
            bool isWine = false,
            string gpu = "",
            string? driver = null) =>
            Listener!.OnProcessAppeared(new LayerProcess(processId, name)
            {
                GpuName = gpu,
                GpuDriver = driver,
                ExecutablePath = path,
                Metrics = metrics,
                Engine = engine,
                IsWine = isWine,
            });

        public void Exit(int processId) => Listener!.OnProcessExited(processId);

        public void Deliver(params FrameSample[] frames) => Listener!.OnFrames(frames);

        /// <summary>Loses the other side, as a link does: stopped, everything forgotten, reported once.</summary>
        public void Lose(string reason)
        {
            var listener = Listener!;

            Listener = null;
            Requested.Clear();
            listener.OnLinkLost(reason);
        }
    }

    private sealed class FakeInspector : IProcessInspector
    {
        public HashSet<int> Dead { get; } = [];

        public List<int> AskedWhetherAlive { get; } = [];

        public List<int> AskedForPath { get; } = [];

        public bool IsAlive(int processId)
        {
            AskedWhetherAlive.Add(processId);

            return !Dead.Contains(processId);
        }

        public string? ExecutablePath(int processId)
        {
            AskedForPath.Add(processId);

            return processId == Game ? InspectedPath : null;
        }
    }

    private static (LayerFrameSource Source, FakeLink Link, FakeInspector Inspector, FakeTimeProvider Time) Create()
    {
        var link = new FakeLink();
        var inspector = new FakeInspector();
        var time = new FakeTimeProvider();

        return (new LayerFrameSource(link, inspector, time), link, inspector, time);
    }

    private static FrameSample Frame(int processId, double seconds, double frameMs = 8.33, double? displayMs = null, double? untilDisplayedMs = null) => new()
    {
        ProcessId = processId,
        TimeInSeconds = seconds,
        MsBetweenPresents = frameMs,
        MsBetweenDisplayChange = displayMs,
        MsUntilDisplayed = untilDisplayedMs,
    };

    /// <summary>A frame as a layer of protocol 2 delivers it: with its CPU time and its swap chain.</summary>
    private static FrameSample LayerFrame(int processId, double seconds, string? presentMode = null) =>
        Frame(processId, seconds) with { MsCpuBusy = 7.5, MsInPresentApi = 0.83, SwapChainId = 1, Runtime = "Vulkan", PresentMode = presentMode };

    private static async Task<List<FrameSample>> Drain(IFrameSubscription subscription)
    {
        var frames = new List<FrameSample>();

        // Ends at once when the source completed the subscription; a test that hangs here found a
        // subscription that was not.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await foreach (var frame in subscription.Frames.WithCancellation(timeout.Token))
        {
            frames.Add(frame);
        }

        return frames;
    }

    [Fact]
    public async Task Nothing_is_started_before_the_source_is_watched()
    {
        var (source, link, _, time) = Create();

        Assert.Equal("CXVulkanLayer", source.Info.Name);
        Assert.True(source.Availability.IsAvailable);
        Assert.Empty(await source.GetPresentingProcessesAsync());
        source.CompletePass();
        time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(0, link.Starts);
        Assert.False(source.IsRunning);
    }

    [Fact]
    public async Task The_link_starts_with_the_first_user_and_stops_with_the_last()
    {
        var (source, link, _, _) = Create();

        var first = await source.WatchAsync();
        var second = await source.WatchAsync();
        var subscription = await source.SubscribeAsync(Game);

        Assert.Equal(1, link.Starts);
        Assert.True(source.IsRunning);

        await first.DisposeAsync();
        await first.DisposeAsync();
        await second.DisposeAsync();
        Assert.Equal(0, link.Stops);

        await subscription.DisposeAsync();
        await subscription.DisposeAsync();
        Assert.Equal(1, link.Stops);
        Assert.False(source.IsRunning);

        await using var again = await source.WatchAsync();
        Assert.Equal(2, link.Starts);
    }

    [Fact]
    public async Task A_subscription_alone_starts_the_link_and_asks_for_its_process()
    {
        var (source, link, _, _) = Create();

        var subscription = await source.SubscribeAsync(Game);

        Assert.Equal(1, link.Starts);
        Assert.Equal(["request 15240"], link.Calls);

        await subscription.DisposeAsync();

        Assert.Equal(1, link.Stops);
    }

    [Fact]
    public void Without_the_layer_side_the_source_says_why_and_asking_starts_nothing()
    {
        var (source, link, _, _) = Create();
        link.Availability = PlatformAvailability.Unavailable("The CapFrameX capture daemon is not running: its socket does not exist.");

        Assert.False(source.Availability.IsAvailable);
        Assert.Contains("daemon is not running", source.Availability.Reason);
        Assert.Equal(0, link.Starts);
    }

    [Fact]
    public async Task A_process_is_listed_once_it_presents_not_when_the_layer_loads()
    {
        var (source, link, _, _) = Create();
        await using var watch = await source.WatchAsync();

        link.Announce(Game, "supertuxkart");
        link.Announce(Launcher, "steamwebhelper", path: "/home/gamer/.steam/steam/ubuntu12_64/steamwebhelper");

        // The layer is loaded into every Vulkan process; only frames say that one presents.
        Assert.Empty(await source.GetPresentingProcessesAsync());
        Assert.Equal(["request 15240", "request 1880"], link.Calls);

        link.Deliver(Frame(Game, 100.000), Frame(Game, 100.008));

        var listed = Assert.Single(await source.GetPresentingProcessesAsync());
        Assert.Equal(Game, listed.ProcessId);
        Assert.Equal("supertuxkart", listed.ProcessName);
        Assert.Equal("Vulkan", listed.GraphicsApi);

        // A link that names no path leaves the system to be asked.
        Assert.Equal(InspectedPath, listed.ExecutablePath);

        link.Deliver(Frame(Launcher, 100.010, 16.6));

        var processes = (await source.GetPresentingProcessesAsync()).OrderBy(p => p.ProcessId).ToList();
        Assert.Equal(["steamwebhelper", "supertuxkart"], processes.Select(p => p.ProcessName));

        // A path the link knows wins over asking the system.
        Assert.EndsWith("steamwebhelper", processes[0].ExecutablePath);
    }

    [Fact]
    public async Task A_later_announcement_updates_what_is_known_of_a_process()
    {
        var (source, link, _, _) = Create();
        await using var watch = await source.WatchAsync();

        link.Announce(Game, "supertuxkart-1.");
        link.Deliver(Frame(Game, 10));
        link.Announce(
            Game, "supertuxkart-1.4-linux", path: "/opt/stk/bin/supertuxkart-1.4-linux", engine: "DXVK",
            gpu: "Intel(R) UHD Graphics 770 (ADL-S GT1)", driver: "Mesa 25.1.5");

        var listed = Assert.Single(await source.GetPresentingProcessesAsync());
        Assert.Equal("supertuxkart-1.4-linux", listed.ProcessName);
        Assert.Equal("/opt/stk/bin/supertuxkart-1.4-linux", listed.ExecutablePath);
        Assert.Equal("DXVK", listed.GraphicsApi);
        Assert.Equal(["request 15240"], link.Calls);

        Assert.Equal(("Intel(R) UHD Graphics 770 (ADL-S GT1)", "Mesa 25.1.5"), (listed.GpuName, listed.GpuDriver));

        // A later one that names no path takes none away, nor the GPU and its driver.
        link.Announce(Game, "supertuxkart-1.4-linux");

        listed = Assert.Single(await source.GetPresentingProcessesAsync());
        Assert.Equal(("Intel(R) UHD Graphics 770 (ADL-S GT1)", "Mesa 25.1.5"), (listed.GpuName, listed.GpuDriver));
        Assert.Equal("/opt/stk/bin/supertuxkart-1.4-linux", listed.ExecutablePath);
        Assert.Equal("Vulkan", listed.GraphicsApi);
    }

    [Theory]
    [InlineData("vkd3d", "D3D12 (vkd3d)")]
    [InlineData("VKD3D", "D3D12 (vkd3d)")]
    [InlineData("DXVK", "DXVK")]
    [InlineData("dxvk", "DXVK")]
    [InlineData("", "Vulkan")]
    [InlineData("UnrealEngine", "Vulkan")]
    [InlineData("vkd3d-like", "Vulkan")]
    [InlineData(" DXVK", "Vulkan")]
    public async Task The_graphics_api_of_a_process_is_what_its_engine_says(string engine, string api)
    {
        var (source, link, _, _) = Create();
        await using var watch = await source.WatchAsync();

        var subscription = await source.SubscribeAsync(Game);

        link.Announce(Game, "Game.exe", engine: engine);
        link.Deliver(Frame(Game, 1));

        Assert.Equal(api, Assert.Single(await source.GetPresentingProcessesAsync()).GraphicsApi);
        Assert.Equal(api, LayerFrameSource.GraphicsApiOf(engine));

        // The frames say it too, and with them a capture.
        link.Lose("over");
        Assert.Equal(api, Assert.Single(await Drain(subscription)).Runtime);
    }

    [Fact]
    public void A_process_whose_engine_nobody_named_is_a_Vulkan_program()
    {
        Assert.Equal("Vulkan", LayerFrameSource.GraphicsApiOf(null));
    }

    [Fact]
    public async Task A_Windows_program_the_link_names_no_path_for_gets_none_from_the_system_either()
    {
        var (source, link, inspector, _) = Create();
        await using var watch = await source.WatchAsync();

        // The system would name Wine's loader, the same file for every game.
        link.Announce(Game, "Game.exe", isWine: true, engine: "DXVK");
        link.Announce(Launcher, "Launcher.exe", path: "/games/Launcher/Launcher.exe", isWine: true);
        link.Deliver(Frame(Game, 1), Frame(Launcher, 1));

        var processes = (await source.GetPresentingProcessesAsync()).OrderBy(p => p.ProcessId).ToList();

        Assert.Equal("/games/Launcher/Launcher.exe", processes[0].ExecutablePath);
        Assert.Null(processes[1].ExecutablePath);
        Assert.Empty(inspector.AskedForPath);
    }

    [Fact]
    public async Task A_process_the_link_reports_as_exited_disappears()
    {
        var (source, link, _, _) = Create();
        await using var watch = await source.WatchAsync();

        link.Announce(Game, "vkcube");
        link.Announce(Launcher, "gamescope");
        link.Deliver(Frame(Game, 1), Frame(Launcher, 1));

        link.Exit(Game);

        Assert.Equal("gamescope", Assert.Single(await source.GetPresentingProcessesAsync()).ProcessName);
        Assert.Equal("release 15240", link.Calls[^1]);
        Assert.DoesNotContain(Game, link.Requested);
    }

    [Fact]
    public async Task A_process_that_exited_silently_is_dropped_by_the_next_pass()
    {
        var (source, link, inspector, _) = Create();
        await using var watch = await source.WatchAsync();

        link.Announce(Game, "vkcube");
        link.Announce(Launcher, "gamescope");
        link.Deliver(Frame(Game, 1), Frame(Launcher, 1));
        source.CompletePass();

        // The link said nothing - a transport that reports no exits, a report that got lost. The
        // system knows anyway.
        inspector.Dead.Add(Game);
        source.CompletePass();

        Assert.Equal("gamescope", Assert.Single(await source.GetPresentingProcessesAsync()).ProcessName);
        Assert.DoesNotContain(Game, link.Requested);
    }

    [Fact]
    public async Task A_process_that_presented_since_the_last_pass_is_not_asked_about()
    {
        var (source, link, inspector, _) = Create();
        await using var watch = await source.WatchAsync();

        link.Announce(Game, "vkcube");
        link.Announce(Launcher, "gamescope");
        link.Deliver(Frame(Game, 1));

        // Even a system that claims it is gone: its frames are the better proof.
        inspector.Dead.Add(Game);
        source.CompletePass();

        Assert.Equal([Launcher], inspector.AskedWhetherAlive);
        Assert.Single(await source.GetPresentingProcessesAsync());

        // Idle for a whole pass, it is asked about like the others.
        source.CompletePass();

        Assert.Empty(await source.GetPresentingProcessesAsync());
    }

    [Fact]
    public async Task The_pass_runs_once_per_second_while_the_source_is_watched()
    {
        var (source, link, inspector, time) = Create();
        var watch = await source.WatchAsync();

        link.Announce(Game, "vkcube");
        inspector.Dead.Add(Game);

        time.Advance(LayerFrameSource.PassInterval);

        Assert.Equal([Game], inspector.AskedWhetherAlive);
        Assert.DoesNotContain(Game, link.Requested);

        await watch.DisposeAsync();
        inspector.AskedWhetherAlive.Clear();
        time.Advance(TimeSpan.FromSeconds(10));

        Assert.Empty(inspector.AskedWhetherAlive);
    }

    [Fact]
    public async Task A_subscriber_gets_its_process_frames_only_and_in_order()
    {
        var (source, link, _, _) = Create();
        await using var watch = await source.WatchAsync();
        var game = await source.SubscribeAsync(Game);
        var launcher = await source.SubscribeAsync(Launcher);

        link.Announce(Game, "vkcube");
        link.Announce(Launcher, "gamescope");
        link.Deliver(Frame(Game, 1.000), Frame(Launcher, 1.001, 16.6), Frame(Game, 1.008));
        link.Deliver(Frame(Game, 1.016), Frame(Launcher, 1.018, 16.6));

        await game.DisposeAsync();
        await launcher.DisposeAsync();

        var gameFrames = await Drain(game);
        var launcherFrames = await Drain(launcher);

        Assert.Equal(Game, game.ProcessId);
        Assert.Equal([1.000, 1.008, 1.016], gameFrames.Select(frame => frame.TimeInSeconds));
        Assert.All(gameFrames, frame => Assert.Equal(Game, frame.ProcessId));
        Assert.Equal([1.001, 1.018], launcherFrames.Select(frame => frame.TimeInSeconds));
    }

    [Fact]
    public async Task Two_subscribers_of_one_process_both_get_every_frame()
    {
        var (source, link, _, _) = Create();
        var first = await source.SubscribeAsync(Game);
        var second = await source.SubscribeAsync(Game);

        link.Announce(Game, "vkcube");
        link.Deliver(Frame(Game, 1), Frame(Game, 2));

        await first.DisposeAsync();
        link.Deliver(Frame(Game, 3));
        await second.DisposeAsync();

        Assert.Equal(2, (await Drain(first)).Count);
        Assert.Equal(3, (await Drain(second)).Count);
        Assert.Single(link.Calls, call => call == "request 15240");
    }

    [Fact]
    public async Task A_subscription_ends_when_its_process_exits()
    {
        var (source, link, inspector, _) = Create();
        await using var watch = await source.WatchAsync();
        var reported = await source.SubscribeAsync(Game);
        var silent = await source.SubscribeAsync(Launcher);

        link.Announce(Game, "vkcube");
        link.Announce(Launcher, "gamescope");
        link.Deliver(Frame(Game, 1), Frame(Launcher, 1));
        source.CompletePass();

        link.Exit(Game);
        inspector.Dead.Add(Launcher);
        source.CompletePass();

        Assert.Single(await Drain(reported));
        Assert.Single(await Drain(silent));
        Assert.Empty(link.Requested);

        // Disposing what the source already ended is harmless and still counts the user down.
        await reported.DisposeAsync();
        await silent.DisposeAsync();
        Assert.Equal(0, link.Stops);
    }

    [Fact]
    public async Task A_lost_link_ends_the_subscriptions_and_empties_the_list_without_throwing()
    {
        var (source, link, _, _) = Create();
        await using var watch = await source.WatchAsync();
        var subscription = await source.SubscribeAsync(Game);

        link.Announce(Game, "vkcube", metrics: DisplayTiming);
        link.Deliver(Frame(Game, 1, displayMs: 8.3));

        link.Lose("The CapFrameX capture daemon closed the connection.");

        Assert.Single(await Drain(subscription));
        Assert.Empty(await source.GetPresentingProcessesAsync());
        Assert.Equal(FrameMetrics.None, source.Info.AvailableMetrics);
        Assert.False(source.IsRunning);

        // The link would be tried again at once. Why the frames stopped is what a capture that ran asks for.
        Assert.True(link.Availability.IsAvailable);
        Assert.Equal("The CapFrameX capture daemon closed the connection.", source.Availability.Reason);

        // The link stopped by itself; it is not stopped again.
        Assert.Equal(0, link.Stops);
        await subscription.DisposeAsync();
    }

    [Fact]
    public async Task While_it_is_watched_the_source_tries_a_lost_link_again_with_every_pass()
    {
        var (source, link, _, time) = Create();
        await using var watch = await source.WatchAsync();

        link.Announce(Game, "vkcube");
        link.Deliver(Frame(Game, 1));
        link.Lose("The CapFrameX capture daemon closed the connection.");

        time.Advance(LayerFrameSource.PassInterval);

        Assert.Equal(2, link.Starts);
        Assert.True(source.IsRunning);
        Assert.True(source.Availability.IsAvailable);

        // Still nothing there: the link gives up again, and the next pass tries again.
        link.Lose("The CapFrameX capture daemon is not running: its socket does not exist.");
        time.Advance(LayerFrameSource.PassInterval);

        Assert.Equal(3, link.Starts);

        link.Announce(Game, "vkcube");
        link.Deliver(Frame(Game, 30));

        Assert.Equal("vkcube", Assert.Single(await source.GetPresentingProcessesAsync()).ProcessName);
        Assert.Equal(["request 15240", "request 15240"], link.Calls);
    }

    [Fact]
    public async Task After_a_lost_link_the_source_comes_back_when_it_is_watched_again()
    {
        var (source, link, _, _) = Create();
        var watch = await source.WatchAsync();

        link.Lose("The CapFrameX capture daemon closed the connection.");
        await watch.DisposeAsync();

        Assert.Equal(0, link.Stops);

        await using var again = await source.WatchAsync();
        link.Announce(Game, "vkcube");
        link.Deliver(Frame(Game, 1));

        Assert.Equal(2, link.Starts);
        Assert.Single(await source.GetPresentingProcessesAsync());
    }

    [Fact]
    public async Task A_subscription_made_while_the_link_is_down_gets_frames_once_it_is_back()
    {
        var (source, link, _, _) = Create();
        await using var watch = await source.WatchAsync();
        link.Lose("The CapFrameX capture daemon closed the connection.");

        var subscription = await source.SubscribeAsync(Game);
        Assert.Empty(link.Calls);

        source.CompletePass();

        Assert.Equal(["request 15240"], link.Calls);

        link.Deliver(Frame(Game, 5));
        await subscription.DisposeAsync();

        Assert.Single(await Drain(subscription));
    }

    [Fact]
    public async Task What_a_stopped_link_still_reports_is_ignored()
    {
        var (source, link, _, _) = Create();
        var watch = await source.WatchAsync();
        var stale = link.Listener!;

        await watch.DisposeAsync();
        await using var again = await source.WatchAsync();

        // A reader of the first start that was still under way.
        stale.OnProcessAppeared(new LayerProcess(Game, "vkcube"));
        stale.OnFrames([Frame(Game, 1)]);
        stale.OnProcessExited(Launcher);
        stale.OnLinkLost("late");

        Assert.Empty(await source.GetPresentingProcessesAsync());
        Assert.Empty(link.Calls);
        Assert.True(source.IsRunning);
    }

    [Fact]
    public async Task The_statistics_of_a_process_are_counted_in_passes()
    {
        var (source, link, _, time) = Create();
        await using var watch = await source.WatchAsync();

        link.Announce(Game, "vkcube");
        link.Announce(Launcher, "gamescope");

        for (var pass = 0; pass < 4; pass++)
        {
            for (var frame = 0; frame < 120; frame++)
            {
                link.Deliver(Frame(Game, pass + frame / 120d, 8.33));
            }

            if (pass == 0)
            {
                link.Deliver(Frame(Launcher, 0.5, 16.6));
            }

            // A second passes: the source's own timer closes the pass.
            time.Advance(LayerFrameSource.PassInterval);
        }

        // The second that is still filling counts for neither rate.
        link.Deliver(Frame(Game, 4, 8.33));

        var processes = (await source.GetPresentingProcessesAsync()).OrderBy(p => p.ProcessId).ToList();
        var launcher = processes[0].Activity!;
        var game = processes[1].Activity!;

        Assert.Equal(120, game.PresentsPerSecond);
        Assert.Equal(0, game.IdleSeconds);
        Assert.Equal(48, game.RecentFrameTimes.Count);
        Assert.All(game.RecentFrameTimes, frameTime => Assert.Equal(8.33, frameTime));

        // The layer measures no GPU time and knows no generated frames, and these frames named no
        // present mode.
        Assert.Null(game.GpuBusyShare);
        Assert.Null(game.PresentMode);
        Assert.Null(game.DominantPresentMode);
        Assert.False(game.HasGeneratedFrames);

        Assert.Equal(0, launcher.PresentsPerSecond);
        Assert.Equal(4, launcher.IdleSeconds);
    }

    [Fact]
    public async Task A_process_without_frames_yet_has_no_statistics_and_is_not_listed()
    {
        var (source, link, _, _) = Create();
        await using var watch = await source.WatchAsync();

        link.Announce(Game, "vkcube");
        source.CompletePass();
        source.CompletePass();

        Assert.Empty(await source.GetPresentingProcessesAsync());
    }

    [Fact]
    public async Task The_source_is_named_as_the_records_name_it_and_has_no_version_without_one()
    {
        var (source, link, _, _) = Create();

        Assert.Equal(new FrameSourceInfo("CXVulkanLayer", string.Empty, FrameMetrics.None), source.Info);

        link.Version = "2.1.0";

        Assert.Equal("2.1.0", source.Info.Version);
        await source.DisposeAsync();
    }

    [Fact]
    public async Task A_display_metric_counts_once_the_layer_claimed_it_and_a_frame_carried_it()
    {
        var (source, link, _, _) = Create();
        await using var watch = await source.WatchAsync();

        link.Announce(Game, "vkcube", metrics: DisplayTiming);

        Assert.Equal(FrameMetrics.None, source.Info.AvailableMetrics);

        // A layer claims what its frames have room for, and leaves the display times at zero until
        // it measures them: frames without the values prove nothing.
        link.Deliver(Frame(Game, 1));

        Assert.Equal(FrameMetrics.None, source.Info.AvailableMetrics);

        link.Deliver(Frame(Game, 1.008, displayMs: 8.3, untilDisplayedMs: 11.2));

        Assert.Equal(FrameMetrics.DisplayChange | FrameMetrics.UntilDisplayed, source.Info.AvailableMetrics);

        // A later frame without them takes nothing back.
        link.Deliver(Frame(Game, 1.016));

        Assert.Equal(FrameMetrics.DisplayChange | FrameMetrics.UntilDisplayed, source.Info.AvailableMetrics);

        link.Exit(Game);

        Assert.Equal(FrameMetrics.None, source.Info.AvailableMetrics);
    }

    [Fact]
    public async Task A_display_metric_the_layer_did_not_claim_is_not_claimed_for_it()
    {
        var (source, link, _, _) = Create();
        await using var watch = await source.WatchAsync();
        var subscription = await source.SubscribeAsync(Game);

        link.Announce(Game, "vkcube");
        link.Deliver(Frame(Game, 1, displayMs: 8.3));

        Assert.Equal(FrameMetrics.None, source.Info.AvailableMetrics);

        // The value itself is not withheld from the capture.
        await subscription.DisposeAsync();
        Assert.Equal(8.3, Assert.Single(await Drain(subscription)).MsBetweenDisplayChange);

        // The claim may arrive later, with another announcement.
        link.Announce(Game, "vkcube", metrics: DisplayTiming);

        Assert.Equal(FrameMetrics.DisplayChange, source.Info.AvailableMetrics);
    }

    [Fact]
    public void What_every_frame_of_the_link_carries_is_available_before_a_game_runs()
    {
        // Asked while nothing is watched and nothing presents: "the layer does not deliver the CPU
        // time" would be wrong, and it is what the capability list would say.
        var (source, link, _, _) = Create();

        link.Metrics = FrameMetrics.CpuBusy | FrameMetrics.SwapChain;

        Assert.Equal(FrameMetrics.CpuBusy | FrameMetrics.SwapChain, source.Info.AvailableMetrics);
    }

    [Fact]
    public async Task The_cpu_time_the_swap_chain_and_the_present_mode_count_once_claimed_and_carried()
    {
        var (source, link, _, _) = Create();
        await using var watch = await source.WatchAsync();

        link.Announce(Game, "vkcube", metrics: LayerFrameMapper.Metrics);

        Assert.Equal(FrameMetrics.None, source.Info.AvailableMetrics);

        // Every frame of the layer carries its CPU time and its swap chain; the present mode comes
        // with the first swap chain the process announces.
        link.Deliver(LayerFrame(Game, 1));

        Assert.Equal(FrameMetrics.CpuBusy | FrameMetrics.SwapChain, source.Info.AvailableMetrics);

        link.Deliver(LayerFrame(Game, 1.008, presentMode: "MAILBOX"));

        Assert.Equal(FrameMetrics.CpuBusy | FrameMetrics.SwapChain | FrameMetrics.PresentMode, source.Info.AvailableMetrics);

        // A later frame without it takes nothing back, and the statistics name the latest mode.
        link.Deliver(LayerFrame(Game, 1.016));

        Assert.Equal(FrameMetrics.CpuBusy | FrameMetrics.SwapChain | FrameMetrics.PresentMode, source.Info.AvailableMetrics);
        Assert.Equal("MAILBOX", Assert.Single(await source.GetPresentingProcessesAsync()).Activity!.PresentMode);
    }

    [Fact]
    public async Task What_a_link_did_not_claim_for_a_process_is_not_claimed_for_it_whatever_its_frames_carry()
    {
        var (source, link, _, _) = Create();
        await using var watch = await source.WatchAsync();

        link.Announce(Game, "vkcube");
        link.Announce(Launcher, "gamescope", metrics: FrameMetrics.SwapChain);
        link.Deliver(LayerFrame(Game, 1, presentMode: "FIFO"), LayerFrame(Launcher, 1, presentMode: "FIFO"));

        Assert.Equal(FrameMetrics.SwapChain, source.Info.AvailableMetrics);
    }

    [Fact]
    public async Task Frames_are_asked_for_while_the_list_or_a_subscriber_wants_them()
    {
        var (source, link, _, _) = Create();
        await using var watch = await source.WatchAsync();

        // A process nobody announced: only the subscriber wants it.
        var unannounced = await source.SubscribeAsync(4711);
        Assert.Equal(["request 4711"], link.Calls);

        link.Deliver(Frame(4711, 1));
        Assert.Empty(await source.GetPresentingProcessesAsync());

        await unannounced.DisposeAsync();
        Assert.Equal(["request 4711", "release 4711"], link.Calls);
        Assert.Single(await Drain(unannounced));

        // An announced one stays asked for after its subscriber left: the list still shows it.
        link.Announce(Game, "vkcube");
        var listed = await source.SubscribeAsync(Game);
        await listed.DisposeAsync();

        Assert.Equal(["request 4711", "release 4711", "request 15240"], link.Calls);
        Assert.Contains(Game, link.Requested);
    }

    [Fact]
    public async Task Disposing_the_source_stops_the_link_and_ends_every_subscription()
    {
        var (source, link, _, time) = Create();
        var watch = await source.WatchAsync();
        var subscription = await source.SubscribeAsync(Game);

        link.Announce(Game, "vkcube");
        link.Deliver(Frame(Game, 1));

        await source.DisposeAsync();

        Assert.Equal(1, link.Stops);
        Assert.Single(await Drain(subscription));
        Assert.Empty(await source.GetPresentingProcessesAsync());

        // What is released afterwards finds nothing left to stop.
        await watch.DisposeAsync();
        await subscription.DisposeAsync();
        time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(1, link.Stops);
        Assert.Equal(1, link.Starts);
    }
}
