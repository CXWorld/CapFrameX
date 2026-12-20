using System.Text;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Capture.Daemon;
using CapFrameX.Service.Linux.Capture.FrameSource;
using CapFrameX.Service.Linux.Capture.Hotkeys;
using CapFrameX.Service.Linux.Capture.Protocol;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Linux.Tests.Daemon;

/// <summary>
/// The daemon client against a daemon in memory: what it sends, what it makes of the daemon's
/// messages, and how it takes a daemon that misbehaves or goes away.
/// </summary>
/// <remarks>
/// The messages are the ones <c>capframex_protocol.h</c> defines and the daemon's <c>server.c</c>
/// sends, played by <see cref="FakeDaemon"/> or by hand. That the real daemon sends exactly these,
/// and when, is read from its sources and not observed here: this client meets it on a Linux
/// machine only.
/// </remarks>
public sealed class DaemonLayerLinkTests : IAsyncLifetime
{
    private const int Game = 31337;
    private const int Other = 4711;
    private const int Third = 777;

    private readonly FakeDaemon _daemon = new();
    private readonly RecordingListener _listener = new();
    private readonly RecordingLogger<DaemonLayerLink> _logger = new();
    private readonly List<DaemonLayerLink> _links = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        foreach (var link in _links)
        {
            link.Stop();
        }

        return Task.CompletedTask;
    }

    private DaemonLayerLink Link(TimeProvider? time = null)
    {
        var link = new DaemonLayerLink(_daemon, time, _logger);

        _links.Add(link);

        return link;
    }

    /// <summary>A started link the daemon welcomed, and its connection as the daemon has it.</summary>
    private async Task<(DaemonLayerLink Link, FakeDaemonClient Connection)> Started(TimeProvider? time = null)
    {
        var link = Link(time);

        link.Start(_listener);

        var connection = await _daemon.ClientAsync();

        await Eventually.Until(() => link.Version.Length > 0, "the welcome");

        return (link, connection);
    }

    /// <summary>A welcomed link that asked for the frames of some processes, once the daemon knows it.</summary>
    private async Task<(DaemonLayerLink Link, FakeDaemonClient Connection)> Requested(params int[] processIds)
    {
        var (link, connection) = await Started();

        foreach (var processId in processIds)
        {
            link.RequestFrames(processId);
            await connection.Subscribed(processId);
        }

        return (link, connection);
    }

    private Task Frames(int count, string what) =>
        Eventually.Until(() => _listener.Frames.Count == count, what);

    [Fact]
    public void Without_the_socket_the_link_says_where_it_looked_and_how_to_start_the_daemon()
    {
        var path = Path.Combine(Path.GetTempPath(), "cfx-" + Guid.NewGuid().ToString("N")[..8], "capframex-client.sock");
        var link = new DaemonLayerLink(path);

        var availability = link.Availability;

        Assert.False(availability.IsAvailable);
        Assert.Contains(path, availability.Reason);
        Assert.Contains("systemctl --user start capframex-daemon", availability.Reason);
    }

    [Fact]
    public async Task With_the_socket_the_link_is_available_and_asking_connects_nothing()
    {
        var link = Link();

        for (var i = 0; i < 50; i++)
        {
            Assert.Equal(PlatformAvailability.Available, link.Availability);
        }

        Assert.Equal(string.Empty, link.Version);
        await Eventually.Settle();
        Assert.Empty(_daemon.Clients);
    }

    [Fact]
    public void A_socket_path_no_address_can_hold_is_a_reason_not_an_exception()
    {
        var link = new DaemonLayerLink(Path.Combine(Path.GetTempPath(), new string('x', 300), "capframex-client.sock"));

        Assert.False(link.Availability.IsAvailable);
        Assert.Contains("socket", link.Availability.Reason);

        link.Start(_listener);
        link.Stop();
    }

    [Fact]
    public async Task Nothing_connects_before_the_link_is_started()
    {
        var link = Link();

        link.RequestFrames(Game);
        link.ReleaseFrames(Game);
        link.Stop();

        await Eventually.Settle();
        Assert.Empty(_daemon.Clients);
    }

    [Fact]
    public async Task Starting_connects_once_says_hello_and_takes_the_welcome()
    {
        var (link, connection) = await Started();

        link.Start(_listener);
        await Eventually.Settle();

        // One connection, and on it one message: the hello with the version this client speaks.
        Assert.Single(_daemon.Clients);
        var hello = Assert.Single(connection.Received);
        Assert.Equal(DaemonWire.HelloType, hello.Type);
        Assert.Equal(8, hello.Payload.Length);
        Assert.Equal(2u, BitConverter.ToUInt32(hello.Payload, 0));
        Assert.Equal(0u, BitConverter.ToUInt32(hello.Payload, 4));

        Assert.Equal("daemon 7, protocol 2", link.Version);
        Assert.Equal(PlatformAvailability.Available, link.Availability);
        Assert.Empty(_listener.Lost);
    }

    [Fact]
    public async Task Requests_made_before_the_welcome_are_remembered_and_sent_with_it()
    {
        _daemon.AnswersHello = false;
        var link = Link();

        link.Start(_listener);
        link.RequestFrames(Game);
        link.RequestFrames(Other);
        link.ReleaseFrames(Other);
        link.RequestFrames(Third);

        var connection = await _daemon.ClientAsync();
        await Eventually.Settle();

        // Until the daemon took this client, it is told nothing but the hello.
        Assert.Equal(DaemonWire.HelloType, Assert.Single(connection.Received).Type);
        Assert.Equal(string.Empty, link.Version);

        connection.Send(DaemonWire.Welcome(2, accepted: true, daemonVersion: 12));

        await Eventually.Until(() => connection.Received.Count == 3, "the remembered requests");
        await Eventually.Settle();

        // What was released before the welcome was never asked for.
        Assert.Equal(
            [(DaemonWire.SubscribeType, Third), (DaemonWire.SubscribeType, Game)],
            connection.Requests().OrderBy(request => request.ProcessId));
        Assert.Equal("daemon 12, protocol 2", link.Version);
    }

    [Fact]
    public async Task A_request_and_a_release_go_over_the_one_connection_as_subscribe_and_unsubscribe()
    {
        var (link, connection) = await Started();

        link.RequestFrames(Game);
        link.RequestFrames(Game);
        link.RequestFrames(Other);
        link.ReleaseFrames(Game);
        link.ReleaseFrames(Game);
        link.ReleaseFrames(Third);
        link.RequestFrames(Game);

        await Eventually.Until(() => connection.Received.Count == 5, "four requests after the hello");
        await Eventually.Settle();

        // In the order they were made, each once, and nothing for what was not requested.
        Assert.Equal(
            [
                (DaemonWire.SubscribeType, Game),
                (DaemonWire.SubscribeType, Other),
                (DaemonWire.UnsubscribeType, Game),
                (DaemonWire.SubscribeType, Game),
            ],
            connection.Requests());
        Assert.Equal([Other, Game], connection.Subscriptions.Order());
        Assert.Single(_daemon.Clients);

        // Byte for byte: the header with its 8 bytes of payload, then cfx_process_ref.
        var subscribe = connection.Received[1].Bytes;
        Assert.Equal(24, subscribe.Length);
        Assert.Equal(0x202u, BitConverter.ToUInt32(subscribe, 0));
        Assert.Equal(8u, BitConverter.ToUInt32(subscribe, 4));
        Assert.Equal(Game, BitConverter.ToInt32(subscribe, 16));
        Assert.Equal(0u, BitConverter.ToUInt32(subscribe, 20));

        var unsubscribe = connection.Received[3].Bytes;
        Assert.Equal(24, unsubscribe.Length);
        Assert.Equal(0x203u, BitConverter.ToUInt32(unsubscribe, 0));
        Assert.Equal(8u, BitConverter.ToUInt32(unsubscribe, 4));
        Assert.Equal(Game, BitConverter.ToInt32(unsubscribe, 16));
        Assert.Equal(0u, BitConverter.ToUInt32(unsubscribe, 20));
    }

    [Fact]
    public async Task A_daemon_that_does_not_read_holds_no_caller_up_and_gets_the_requests_in_order_later()
    {
        StallingConnection? stream = null;
        _daemon.ConnectionFactory = (incoming, outgoing) => stream = new StallingConnection(incoming, outgoing);

        var (link, connection) = await Started();
        stream!.Stall();

        // On another thread only so that a call that waits fails this test instead of hanging it.
        var calls = Task.Run(() =>
        {
            for (var processId = 1; processId <= 200; processId++)
            {
                link.RequestFrames(processId);
            }

            link.ReleaseFrames(100);
        });

        await calls.WaitAsync(TimeSpan.FromSeconds(5));
        await Eventually.Settle();
        Assert.Single(connection.Received);

        stream.Resume();

        await Eventually.Until(() => connection.Received.Count == 202, "everything that was queued");

        var requests = connection.Requests();
        Assert.Equal(Enumerable.Range(1, 200), requests.Take(200).Select(request => request.ProcessId));
        Assert.Equal((DaemonWire.UnsubscribeType, 100), requests[200]);
    }

    [Fact]
    public async Task A_process_the_daemon_announces_is_passed_on_as_the_daemon_describes_it()
    {
        await Started();

        _daemon.Announce(DaemonWire.ProcessInfo(Game, "vkcube", executablePath: "/usr/bin/vkcube", launcher: "Steam"));

        await Eventually.Until(() => _listener.Appeared.Count == 1, "the process");

        // A layer says hello before its program created a device: nothing of a swap chain yet.
        Assert.Equal(
            new LayerProcess(Game, "vkcube")
            {
                ExecutablePath = "/usr/bin/vkcube",
                Launcher = "Steam",
                Metrics = LayerFrameMapper.Metrics,
            },
            _listener.Appeared[0]);
        Assert.False(_listener.Appeared[0].IsWine);
        Assert.Null(_listener.Appeared[0].PresentMode);
        Assert.Equal(0, _listener.Appeared[0].Width);
    }

    [Fact]
    public async Task A_process_announced_again_is_reported_again_with_what_changed()
    {
        await Started();

        _daemon.Announce(DaemonWire.ProcessInfo(Game, "vkcube", executablePath: "/usr/bin/vkcube"));
        _daemon.Announce(DaemonWire.ProcessInfo(
            Game, "vkcube", executablePath: "/usr/bin/vkcube", gpuName: "AMD Radeon RX 9070 XT (RADV GFX1201)",
            swapchainCount: 1, width: 3840, height: 2160, presentMode: DaemonWire.Mailbox, vendorId: 0x1002, driverVersion: (25u << 22) | (1 << 12) | 5));
        _daemon.Announce(DaemonWire.ProcessInfo(
            Game, "vkcube", executablePath: "/usr/bin/vkcube", gpuName: "AMD Radeon RX 9070 XT (RADV GFX1201)"));

        await Eventually.Until(() => _listener.Appeared.Count == 3, "the three descriptions");

        var created = _listener.Appeared[1];
        Assert.Equal(Game, created.ProcessId);
        Assert.Equal("AMD Radeon RX 9070 XT (RADV GFX1201)", created.GpuName);
        Assert.Equal("Mesa 25.1.5", created.GpuDriver);
        Assert.Null(_listener.Appeared[2].GpuDriver);
        Assert.Equal((3840, 2160), (created.Width, created.Height));
        Assert.Equal("MAILBOX", created.PresentMode);

        // The swap chain is gone again: the daemon zeroes its fields, and zero is no present mode then.
        Assert.Null(_listener.Appeared[2].PresentMode);
        Assert.Equal(0, _listener.Appeared[2].Width);
        Assert.Empty(_listener.Exited);
    }

    [Fact]
    public async Task A_Windows_program_is_named_by_its_program_and_never_by_Wines_loader()
    {
        await Started();

        const string loader = "/home/gamer/.steam/steam/steamapps/common/Proton 9.0/files/bin/wine64-preloader";

        _daemon.Announce(DaemonWire.ProcessInfo(
            Game, "Cyberpunk2077.exe", executablePath: loader,
            programPath: "/games/steamapps/common/Cyberpunk 2077/bin/x64/Cyberpunk2077.exe",
            flags: DaemonWire.Wine, applicationName: "Cyberpunk2077.exe", engineName: "vkd3d", launcher: "Steam > Proton"));

        // The daemon could not follow the program's drive to a file: no path is better than Wine's.
        _daemon.Announce(DaemonWire.ProcessInfo(
            Other, "Launcher.exe", executablePath: loader, flags: DaemonWire.Wine, engineName: "DXVK"));

        await Eventually.Until(() => _listener.Appeared.Count == 2, "both programs");

        var game = _listener.Appeared[0];
        Assert.Equal("Cyberpunk2077.exe", game.Name);
        Assert.Equal("/games/steamapps/common/Cyberpunk 2077/bin/x64/Cyberpunk2077.exe", game.ExecutablePath);
        Assert.True(game.IsWine);
        Assert.Equal("vkd3d", game.Engine);
        Assert.Equal("Cyberpunk2077.exe", game.ApplicationName);
        Assert.Equal("Steam > Proton", game.Launcher);

        var launcher = _listener.Appeared[1];
        Assert.Equal("Launcher.exe", launcher.Name);
        Assert.Null(launcher.ExecutablePath);
        Assert.True(launcher.IsWine);
        Assert.Equal("DXVK", launcher.Engine);
    }

    [Fact]
    public async Task A_process_the_daemon_could_not_read_keeps_a_name_and_has_no_path()
    {
        await Started();

        _daemon.Announce(DaemonWire.ProcessInfo(Game, string.Empty, applicationName: "vkcube"));
        _daemon.Announce(DaemonWire.ProcessInfo(Other, string.Empty));

        await Eventually.Until(() => _listener.Appeared.Count == 2, "both processes");

        Assert.Equal("vkcube", _listener.Appeared[0].Name);
        Assert.Null(_listener.Appeared[0].ExecutablePath);
        Assert.Equal("Unknown", _listener.Appeared[1].Name);
    }

    [Fact]
    public async Task Text_without_a_terminating_zero_or_that_is_no_utf8_is_read_within_its_field()
    {
        var (_, connection) = await Started();
        var info = DaemonWire.ProcessInfo(Game, string.Empty, executablePath: "/usr/bin/vkcube");

        // The name fills its field to the last byte; the path begins right behind it.
        info.AsSpan(72, 256).Fill((byte)'x');

        // An application name in a code page of its own.
        byte[] latin1 = [(byte)'J', 0xE4, (byte)'g', 0xFF, (byte)'r'];
        latin1.CopyTo(info, 8520);

        connection.Send(DaemonWire.ProcessMessage(info));

        await Eventually.Until(() => _listener.Appeared.Count == 1, "the process");

        var process = _listener.Appeared[0];
        Assert.Equal(new string('x', 256), process.Name);
        Assert.Equal("/usr/bin/vkcube", process.ExecutablePath);
        Assert.Equal("J\uFFFDg\uFFFDr", process.ApplicationName);
        Assert.Empty(_listener.Lost);
    }

    [Fact]
    public async Task A_client_that_comes_late_is_told_the_processes_there_are()
    {
        _daemon.Announce(DaemonWire.ProcessInfo(Game, "vkcube", executablePath: "/usr/bin/vkcube"));
        _daemon.Announce(DaemonWire.ProcessInfo(Other, "gamescope", executablePath: "/usr/bin/gamescope"));

        await Started();

        await Eventually.Until(() => _listener.Appeared.Count == 2, "both processes");

        Assert.Equal([Other, Game], _listener.Appeared.Select(process => process.ProcessId).Order());
    }

    [Fact]
    public async Task A_layer_that_disconnects_is_reported_as_an_exit_and_its_request_stays_until_released()
    {
        var (link, connection) = await Requested(Game);

        _daemon.Announce(DaemonWire.ProcessInfo(Game, "vkcube", swapchainCount: 1, presentMode: DaemonWire.Fifo));
        _daemon.Gone(Game);

        await Eventually.Until(() => _listener.Exited.Count == 1, "the exit");

        Assert.Equal([Game], _listener.Exited);
        Assert.Single(_listener.Appeared);

        // The link itself releases nothing: a subscription may precede its process, and the frame
        // source decides. A process that comes back under the same id is a new one to the link.
        await Eventually.Settle();
        Assert.Equal([(DaemonWire.SubscribeType, Game)], connection.Requests());

        _daemon.Announce(DaemonWire.ProcessInfo(Game, "vkcube"));
        _daemon.Frames(Game, 0, DaemonWire.Frame(1, 9_000_000_000));

        await Frames(1, "the frame of the new process");

        Assert.Null(_listener.Frames[0].PresentMode);
        Assert.Equal(0, link.MissedFrames);
    }

    [Fact]
    public async Task Display_changes_are_counted_per_swap_chain_between_the_frames_that_reached_the_display()
    {
        const ulong second = 1_000_000_000;
        const ulong refresh = 16_666_667;

        await Requested(Game);

        // Swap chain 3 shows its first and its third frame, the second was replaced before a
        // refresh; swap chain 4 has a display of its own.
        _daemon.Frames(
            Game,
            0,
            DaemonWire.Frame(1, second, swapchain: 3, displayedNs: second + (2 * refresh)),
            DaemonWire.Frame(2, second + 5_000_000, frameNs: 5_000_000, swapchain: 3),
            DaemonWire.Frame(1, second + 6_000_000, swapchain: 4, displayedNs: second + refresh),
            DaemonWire.Frame(3, second + 10_000_000, frameNs: 5_000_000, swapchain: 3, displayedNs: second + (3 * refresh)),
            DaemonWire.Frame(2, second + 16_000_000, swapchain: 4, displayedNs: second + (3 * refresh)));

        await Frames(5, "the frames of both swap chains");

        Assert.Equal(
            new double?[] { null, null, null, 16.666667, 33.333334 },
            _listener.Frames.Select(frame => frame.MsBetweenDisplayChange is { } interval ? Math.Round(interval, 6) : (double?)null));
        Assert.Equal(33.333334, _listener.Frames[0].MsUntilDisplayed!.Value, 6);
        Assert.Null(_listener.Frames[1].MsUntilDisplayed);
    }

    [Fact]
    public async Task Frames_of_a_requested_process_are_passed_on_with_every_value_the_layer_measured()
    {
        await Requested(Game);

        _daemon.Announce(DaemonWire.ProcessInfo(Game, "vkcube", swapchainCount: 1, presentMode: DaemonWire.Fifo));
        _daemon.Frames(
            Game,
            0,
            DaemonWire.Frame(7, 5_020_000_000, frameNs: 20_000_000, presentNs: 2_000_000, swapchain: 3),
            DaemonWire.Frame(8, 5_028_333_333, frameNs: 8_333_333, presentNs: 250_000, swapchain: 3));

        await Frames(2, "both frames");

        Assert.Equal(
            new FrameSample
            {
                ProcessId = Game,
                TimeInSeconds = 5.002,
                MsBetweenPresents = 20,
                MsInPresentApi = 2,
                MsCpuBusy = 18,
                SwapChainId = 3,
                Runtime = "Vulkan",
                PresentMode = "FIFO",
                SyncInterval = 1,
                AllowsTearing = false,
            },
            _listener.Frames[0]);

        // Seconds on the layer's monotonic clock, not relative to the first frame - and the time
        // the CPU began the frame: when the present before it returned.
        Assert.Equal(5.02025, _listener.Frames[1].TimeInSeconds, 9);
        Assert.Equal(8.333333, _listener.Frames[1].MsBetweenPresents, 9);
        Assert.Equal(0.25, _listener.Frames[1].MsInPresentApi);
        Assert.Equal(8.083333, _listener.Frames[1].MsCpuBusy!.Value, 9);

        // One message, one call.
        Assert.Equal([2], _listener.Batches);
    }

    [Fact]
    public async Task Frames_name_the_present_mode_the_process_announced_last()
    {
        await Requested(Game);

        // Asked for before anything was announced: frames, but no swap chain to describe.
        _daemon.Frames(Game, 0, DaemonWire.Frame(1, 1_000_000_000));

        uint[] modes = [DaemonWire.Immediate, DaemonWire.Mailbox, DaemonWire.Fifo, DaemonWire.FifoRelaxed, 1000111000];

        for (var index = 0; index < modes.Length; index++)
        {
            _daemon.Announce(DaemonWire.ProcessInfo(Game, "vkcube", swapchainCount: 1, presentMode: modes[index]));
            _daemon.Frames(Game, 0, DaemonWire.Frame((ulong)index + 2, 1_000_000_000 + (((ulong)index + 1) * 10_000_000)));
        }

        // The swap chain is destroyed and the next one not created yet.
        _daemon.Announce(DaemonWire.ProcessInfo(Game, "vkcube"));
        _daemon.Frames(Game, 0, DaemonWire.Frame(7, 1_060_000_000));

        await Frames(7, "a frame per announcement");

        (string? PresentMode, int? SyncInterval, bool? AllowsTearing)[] expected =
        [
            (null, null, null),
            ("IMMEDIATE", 0, true),
            ("MAILBOX", 0, false),
            ("FIFO", 1, false),
            ("FIFO_RELAXED", 1, true),
            ("VkPresentModeKHR(1000111000)", null, null),
            (null, null, null),
        ];

        Assert.Equal(expected, _listener.Frames.Select(frame => (frame.PresentMode, frame.SyncInterval, frame.AllowsTearing)));
    }

    [Fact]
    public async Task Frames_are_decoded_in_order_whatever_the_stream_makes_of_the_messages()
    {
        var (link, connection) = await Requested(Game, Other);

        // Several messages in one read, as at a high frame rate: a process and frames of two.
        connection.Send(
            DaemonWire.ProcessMessage(DaemonWire.ProcessInfo(Game, "vkcube", swapchainCount: 1, presentMode: DaemonWire.Fifo)),
            DaemonWire.FramesMessage(Game, 0, DaemonWire.Frame(1, 1_010_000_000), DaemonWire.Frame(2, 1_020_000_000)),
            DaemonWire.FramesMessage(Other, 0, DaemonWire.Frame(1, 1_025_000_000)),
            DaemonWire.FramesMessage(Game, 0, DaemonWire.Frame(3, 1_030_000_000)));

        await Frames(4, "the frames of the first read");

        // One message in three reads, cut inside its header and inside a frame, and the next
        // message in the same read as its end.
        var split = DaemonWire.FramesMessage(Game, 0, DaemonWire.Frame(4, 1_040_000_000), DaemonWire.Frame(5, 1_050_000_000));

        connection.Send(split[..7]);
        connection.Send(split[7..70]);
        await Eventually.Settle();
        Assert.Equal(4, _listener.Frames.Count);

        connection.Send(split[70..], DaemonWire.FramesMessage(Other, 0, DaemonWire.Frame(2, 1_055_000_000)));

        await Frames(7, "the split message and the one behind it");

        Assert.Equal(
            [(Game, 1.001), (Game, 1.011), (Other, 1.016), (Game, 1.021), (Game, 1.031), (Game, 1.041), (Other, 1.046)],
            _listener.Frames.Select(frame => (frame.ProcessId, Math.Round(frame.TimeInSeconds, 6))));
        Assert.Equal([2, 1, 1, 2, 1], _listener.Batches);
        Assert.Single(_listener.Appeared);
        Assert.Equal(0, link.MissedFrames);
    }

    [Fact]
    public async Task Frames_of_a_process_nobody_asked_for_are_dropped_and_reported_once()
    {
        var (link, connection) = await Requested(Game);

        // The real daemon sends none; this one does, twice, and says its layer dropped some.
        connection.Send(
            DaemonWire.FramesMessage(Other, 9, DaemonWire.Frame(1, 1_000_000_000), DaemonWire.Frame(5, 1_040_000_000)),
            DaemonWire.FramesMessage(Other, 0, DaemonWire.Frame(6, 1_050_000_000)),
            DaemonWire.FramesMessage(Game, 0, DaemonWire.Frame(1, 2_000_000_000)));

        await Frames(1, "the frame that was asked for");

        Assert.Equal(Game, _listener.Frames[0].ProcessId);
        Assert.Contains($"PID {Other}", Assert.Single(_logger.Warnings));

        // What was not asked for counts for nothing.
        Assert.Equal(0, link.DroppedFrames);
        Assert.Equal(0, link.MissedFrames);
    }

    [Fact]
    public async Task Frames_of_a_released_process_are_no_longer_passed_on_and_what_was_known_of_it_is_forgotten()
    {
        var (link, connection) = await Requested(Game);

        _daemon.Announce(DaemonWire.ProcessInfo(Game, "vkcube", swapchainCount: 1, presentMode: DaemonWire.Fifo));
        _daemon.Frames(Game, 0, DaemonWire.Frame(10, 1_000_000_000));
        await Frames(1, "the frame");

        link.ReleaseFrames(Game);
        await Eventually.Until(() => connection.Subscriptions.Count == 0, "the unsubscription");

        // A daemon that still sends: nobody wants these any more. The process behind them shows
        // when the link has read them.
        connection.Send(
            DaemonWire.FramesMessage(Game, 0, DaemonWire.Frame(11, 1_010_000_000)),
            DaemonWire.ProcessMessage(DaemonWire.ProcessInfo(Other, "gamescope")));
        await Eventually.Until(() => _listener.Appeared.Count == 2, "the process behind the unwanted frames");

        Assert.Single(_listener.Frames);

        // Asked for again, the process starts over: no present mode until the daemon says one, and
        // the frames that passed meanwhile were not asked for, so they are not missing.
        link.RequestFrames(Game);
        await Eventually.Until(() => connection.Requests().Count == 3, "the new subscription");
        connection.Send(DaemonWire.FramesMessage(Game, 0, DaemonWire.Frame(500, 9_000_000_000)));

        await Frames(2, "the frame after the new request");

        Assert.Equal(8.991, _listener.Frames[1].TimeInSeconds, 9);
        Assert.Null(_listener.Frames[1].PresentMode);
        Assert.Equal(0, link.MissedFrames);
    }

    [Fact]
    public async Task What_a_layer_threw_away_is_counted_and_reported_once_per_process()
    {
        var (link, _) = await Requested(Game, Other);

        _daemon.Frames(Game, 0, DaemonWire.Frame(1, 1_000_000_000));
        await Frames(1, "the first frame");

        Assert.Equal(0, link.DroppedFrames);
        Assert.Empty(_logger.Warnings);

        // The daemon did not read for a while: the layer says how many frames that cost.
        _daemon.Frames(Game, 5, DaemonWire.Frame(7, 1_060_000_000));
        _daemon.Frames(Game, 3, DaemonWire.Frame(11, 1_100_000_000));
        _daemon.Frames(Other, 2, DaemonWire.Frame(1, 1_000_000_000));
        _daemon.Frames(Other, 0, DaemonWire.Frame(2, 1_010_000_000));

        await Frames(5, "every frame that was sent");

        Assert.Equal(10, link.DroppedFrames);

        // The same frames are missing from the numbers: 2 to 6, and 8 to 10.
        Assert.Equal(8, link.MissedFrames);

        // Once per process, with the numbers of its first loss; the rest is only counted.
        Assert.Equal(2, _logger.Warnings.Count);
        Assert.Contains($"PID {Game}", _logger.Warnings[0]);
        Assert.Contains("threw 5 away", _logger.Warnings[0]);
        Assert.Contains("show 5 missing", _logger.Warnings[0]);
        Assert.Contains($"PID {Other}", _logger.Warnings[1]);
        Assert.Contains("threw 2 away", _logger.Warnings[1]);
        Assert.Contains("show 0 missing", _logger.Warnings[1]);
    }

    [Fact]
    public async Task Gaps_in_the_frame_numbers_are_counted_per_process_and_swap_chain()
    {
        var (link, _) = await Requested(Game, Other);

        // (process, swap chain, frame number), in the order the frames arrive.
        (int Process, uint SwapChain, ulong Number)[] frames =
        [
            (Game, 1, 10),   // the first frame of a swap chain this link sees: nothing before it to miss
            (Game, 1, 11),
            (Game, 2, 100),  // another swap chain counts for itself
            (Game, 1, 14),   // 12 and 13 are missing
            (Game, 2, 101),
            (Other, 1, 13),  // and another process, whose swap chain 1 is not this one
            (Game, 1, 15),
            (Other, 1, 15),  // 14 is missing
            (Game, 1, 3),    // backwards: it counts anew, nothing is missing
            (Game, 1, 3),    // not even the same number twice
            (Game, 1, 4),
            (Game, 1, 7),    // 5 and 6 are missing
        ];

        for (var index = 0; index < frames.Length; index++)
        {
            var (process, swapChain, number) = frames[index];

            _daemon.Frames(process, 0, DaemonWire.Frame(number, 1_000_000_000 + ((ulong)index * 10_000_000), swapchain: swapChain));
        }

        await Frames(frames.Length, "every frame that was sent");

        Assert.Equal(5, link.MissedFrames);
        Assert.Equal(0, link.DroppedFrames);

        // Reported with the first gap of each process, and then no more.
        Assert.Equal(2, _logger.Warnings.Count);
        Assert.Contains($"PID {Game}", _logger.Warnings[0]);
        Assert.Contains("show 2 missing", _logger.Warnings[0]);
        Assert.Contains($"PID {Other}", _logger.Warnings[1]);
        Assert.Contains("show 1 missing", _logger.Warnings[1]);
    }

    [Fact]
    public async Task A_frame_whose_times_cannot_be_right_is_counted_and_not_passed_on()
    {
        var (link, _) = await Requested(Game, Other);

        const ulong second = 1_000_000_000;

        _daemon.Frames(
            Game,
            0,
            // No previous present: the layer never sends its first one.
            DaemonWire.RawFrame(1, presentStartNs: 2 * second, presentEndNs: (2 * second) + 5, previousStartNs: 0, previousEndNs: 0),
            // This present before the previous one.
            DaemonWire.RawFrame(2, presentStartNs: 2 * second, presentEndNs: (2 * second) + 5, previousStartNs: 3 * second, previousEndNs: 3 * second),
            // Left before it was entered.
            DaemonWire.RawFrame(3, presentStartNs: 2 * second, presentEndNs: (2 * second) - 5, previousStartNs: second, previousEndNs: second + 5),
            // The previous present left before it was entered.
            DaemonWire.RawFrame(4, presentStartNs: 2 * second, presentEndNs: (2 * second) + 5, previousStartNs: second, previousEndNs: second - 5),
            // The previous present still ran when this one was entered.
            DaemonWire.RawFrame(5, presentStartNs: 2 * second, presentEndNs: (2 * second) + 5, previousStartNs: second, previousEndNs: (2 * second) + 1),
            // Nothing wrong with this one, short as it is: a present that takes no time at all.
            DaemonWire.RawFrame(6, presentStartNs: 2 * second, presentEndNs: 2 * second, previousStartNs: second, previousEndNs: second));
        _daemon.Frames(Other, 0, DaemonWire.RawFrame(1, presentStartNs: 5, presentEndNs: 4, previousStartNs: 3, previousEndNs: 2));
        _daemon.Frames(Other, 0, DaemonWire.Frame(2, 3 * second));

        await Frames(2, "the two frames that can be right");

        Assert.Equal([(Game, 1.0, 1000.0), (Other, 2.991, 10.0)], _listener.Frames.Select(frame => (frame.ProcessId, frame.TimeInSeconds, frame.MsBetweenPresents)));
        Assert.Equal(0, _listener.Frames[0].MsInPresentApi);
        Assert.Equal(6, link.ImplausibleFrames);

        // They did arrive: nothing is missing, and the link is not lost over them.
        Assert.Equal(0, link.MissedFrames);
        Assert.Empty(_listener.Lost);

        // Once per process.
        Assert.Equal(2, _logger.Warnings.Count);
        Assert.All(_logger.Warnings, warning => Assert.Contains("cannot be right", warning));
        Assert.Contains($"PID {Game}", _logger.Warnings[0]);
        Assert.Contains($"PID {Other}", _logger.Warnings[1]);
    }

    [Fact]
    public async Task A_message_whose_size_does_not_fit_its_type_is_ignored_and_reported_once()
    {
        var (_, connection) = await Requested(Game);
        var frame = DaemonWire.Frame(1, 1_000_000_000);
        var process = DaemonWire.ProcessInfo(Other, "truncated");

        connection.Send(
            DaemonWire.Message(DaemonWire.ProcessType, process.AsSpan(0, 100)),
            DaemonWire.Message(DaemonWire.ProcessType, [.. process, 0, 0, 0, 0, 0, 0, 0, 0]),
            DaemonWire.Message(DaemonWire.ProcessType, []),
            DaemonWire.Message(DaemonWire.GoneType, [1, 2, 3, 4]),
            DaemonWire.Message(DaemonWire.GoneType, new byte[16]),
            DaemonWire.Message(DaemonWire.WelcomeType, new byte[8]),
            // Fewer bytes than the frame header, no frame, more frames than a message holds, and
            // a count that does not match what follows.
            DaemonWire.Message(DaemonWire.FramesType, new byte[10]),
            DaemonWire.FramesMessage(Game, count: 0, dropped: 4, []),
            DaemonWire.FramesMessage(Game, count: 64, dropped: 4, [.. Enumerable.Repeat(frame, 64)]),
            DaemonWire.FramesMessage(Game, count: 3, dropped: 4, [frame, frame]),
            DaemonWire.FramesMessage(Game, count: 1, dropped: 4, [frame, frame]),
            DaemonWire.FramesMessage(Game, count: 1, dropped: 4, [frame[..40]]),
            // The right size, and no process: an id the kernel never gives.
            DaemonWire.ProcessMessage(DaemonWire.ProcessInfo(0, "nobody")),
            DaemonWire.ProcessMessage(DaemonWire.ProcessInfo(-4, "nobody")),
            DaemonWire.Gone(0),
            DaemonWire.ProcessMessage(DaemonWire.ProcessInfo(Game, "vkcube")));

        await Eventually.Until(() => _listener.Appeared.Count == 1, "the message that is in order");

        Assert.Equal(Game, _listener.Appeared[0].ProcessId);
        Assert.Empty(_listener.Exited);
        Assert.Empty(_listener.Frames);
        Assert.Empty(_listener.Lost);
        Assert.Equal(0, _links[0].DroppedFrames);
        Assert.False(connection.ClosedByPeer);
        Assert.Contains("not what protocol 2 defines", Assert.Single(_logger.Warnings));
    }

    private static readonly LayerHotkey F11 = new(1, 0, 0xffc8, 87);
    private static readonly LayerHotkey AltR = new(2, LayerProtocol.ModifierAlt, 'r', 19);

    private static Task Told(FakeDaemonClient connection, int messages, string what) => Eventually.Until(
        () => connection.Received.Count(message => message.Type == DaemonWire.HotkeysType) == messages,
        what);

    private static IReadOnlyList<(uint Id, uint Modifiers, uint Keysym, uint KeyCode)> LastHotkeys(FakeDaemonClient connection) =>
        DaemonWire.Hotkeys(connection.Received.Last(message => message.Type == DaemonWire.HotkeysType).Payload);

    [Fact]
    public async Task Hotkeys_named_before_the_link_runs_are_sent_with_the_welcome_and_again_after_a_restart()
    {
        var link = Link();

        link.SetHotkeys([F11, AltR]);
        Assert.Empty(_daemon.Clients);
        Assert.Null(link.DaemonKnowsHotkeys);

        link.Start(_listener);

        var connection = await _daemon.ClientAsync();

        await Told(connection, 1, "the hotkeys");
        Assert.Equal([(1u, 0u, 0xffc8u, 87u), (2u, 2u, 0x72u, 19u)], LastHotkeys(connection));
        Assert.True(link.DaemonKnowsHotkeys);

        _daemon.Stop();
        await Eventually.Until(() => _listener.Lost.Count == 1, "the loss");
        Assert.Null(link.DaemonKnowsHotkeys);
        _daemon.Restart();
        link.Start(_listener);
        await Told(await _daemon.ClientAsync(1), 1, "the hotkeys on the new connection");
    }

    [Fact]
    public async Task Changed_hotkeys_replace_the_ones_before_and_none_are_sent_too()
    {
        var (link, connection) = await Started();

        Assert.DoesNotContain(connection.Received, message => message.Type == DaemonWire.HotkeysType);

        link.SetHotkeys([F11]);
        await Told(connection, 1, "the first hotkey");
        link.SetHotkeys([]);
        await Told(connection, 2, "that there is none any more");
        Assert.Empty(LastHotkeys(connection));
        Assert.Throws<ArgumentOutOfRangeException>(() => link.SetHotkeys([.. Enumerable.Repeat(F11, 9)]));
    }

    /// <summary>An older daemon beside a newer service: captures go on, and nothing it does not know is sent.</summary>
    [Fact]
    public async Task A_daemon_from_before_the_hotkeys_is_told_none_and_works_as_before()
    {
        _daemon.Features = 0;

        var link = Link();

        link.SetHotkeys([F11]);
        link.Start(_listener);

        var connection = await _daemon.ClientAsync();

        await Eventually.Until(() => link.Version.Length > 0, "the welcome");
        Assert.False(link.DaemonKnowsHotkeys);
        link.SetHotkeys([AltR]);
        link.RequestFrames(Game);
        await connection.Subscribed(Game);
        Assert.DoesNotContain(connection.Received, message => message.Type == DaemonWire.HotkeysType);

        _daemon.Frames(Game, 0, DaemonWire.Frame(1, 1_000_000_000));
        await Frames(1, "a frame");
    }

    [Fact]
    public async Task A_press_is_passed_on_with_its_process_and_its_number()
    {
        var (link, connection) = await Started();
        var presses = new List<LayerHotkeyPress>();

        link.HotkeyPressed += press =>
        {
            lock (presses)
            {
                presses.Add(press);
            }
        };

        connection.Send(DaemonWire.Message(DaemonWire.HotkeyPressedType, new byte[8])); // not what the protocol says
        connection.Send(DaemonWire.HotkeyPressed(Game, 2, 123_456_789_012));

        await Eventually.Until(
            () =>
            {
                lock (presses)
                {
                    return presses.Count == 1;
                }
            },
            "the press");
        Assert.Equal(new LayerHotkeyPress(Game, 2, 123_456_789_012), presses[0]);
    }

    [Theory]
    [InlineData(2u, 0u, LayerHotkeyState.Outdated, false)]
    [InlineData(3u, 0u, LayerHotkeyState.Unknown, false)]
    [InlineData(3u, 2u | 8u, LayerHotkeyState.Read, true)]
    [InlineData(3u, 1u | 2u | 16u, LayerHotkeyState.Read, true)]
    [InlineData(4u, 4u | 8u, LayerHotkeyState.Failed, true)]
    [InlineData(3u, 4u, LayerHotkeyState.Failed, false)]
    public async Task A_process_says_whether_its_keys_are_read(uint layerVersion, uint flags, LayerHotkeyState state, bool knownWindow)
    {
        var (link, _) = await Started();

        // Without a swap chain there is no window anybody could press a key in.
        _daemon.Announce(DaemonWire.ProcessInfo(Other, "helper", flags: flags, layerVersion: layerVersion));
        _daemon.Announce(DaemonWire.ProcessInfo(Game, "Game.exe", flags: flags, layerVersion: layerVersion, swapchainCount: 1));
        await Eventually.Until(() => link.HotkeyProcesses.Count == 1, "the process with a window");
        Assert.Equal(new LayerHotkeyProcess("Game.exe", state, knownWindow), link.HotkeyProcesses[0]);

        _daemon.Gone(Game);
        await Eventually.Until(() => link.HotkeyProcesses.Count == 0, "the exit");
    }

    [Fact]
    public async Task Messages_of_a_later_protocol_are_skipped_without_a_word()
    {
        var (_, connection) = await Started();

        connection.Send(
            DaemonWire.Message(0x2ff, new byte[100]),
            DaemonWire.Message(0x286, []),
            DaemonWire.Message(0x101, new byte[224]),
            DaemonWire.Message(0, [1]),
            // As long as the protocol lets a payload be.
            DaemonWire.Message(0x2fe, new byte[65536]),
            DaemonWire.ProcessMessage(DaemonWire.ProcessInfo(Game, "vkcube")));

        await Eventually.Until(() => _listener.Appeared.Count == 1, "the process behind the other messages");

        Assert.Empty(_listener.Lost);
        Assert.Empty(_logger.Warnings);
    }

    [Fact]
    public async Task A_payload_beyond_the_protocols_limit_ends_the_link()
    {
        var (link, connection) = await Requested(Game);

        // Nothing can be read behind a length that is not believed, so the connection is given up.
        connection.Send(
            DaemonWire.Header(DaemonWire.ProcessType, 65537),
            DaemonWire.ProcessMessage(DaemonWire.ProcessInfo(Game, "vkcube")));

        await Eventually.Until(() => _listener.Lost.Count == 1, "the lost link");

        Assert.Contains("cannot read", _listener.Lost[0]);
        Assert.Contains("65537", _listener.Lost[0]);
        Assert.Empty(_listener.Appeared);
        Assert.Equal(string.Empty, link.Version);

        // The daemon had taken this client: the next attempt may go better.
        Assert.True(link.Availability.IsAvailable);
        await Eventually.Until(() => connection.ClosedByPeer, "the connection to close");
    }

    [Fact]
    public async Task A_daemon_of_another_protocol_version_ends_the_link_and_the_reason_names_both_versions()
    {
        var time = new FakeTimeProvider();
        var link = Link(time);
        _daemon.ProtocolVersion = 3;

        link.Start(_listener);
        link.RequestFrames(Game);

        await Eventually.Until(() => _listener.Lost.Count == 1, "the refusal");

        var reason = _listener.Lost[0];
        Assert.Contains("protocol version 3", reason);
        Assert.Contains("service version 2", reason);
        Assert.Contains("same CapFrameX package", reason);
        Assert.Contains("older", reason);
        Assert.Contains("systemctl --user restart capframex-daemon", reason);

        // Remembered like a connect that failed: the socket is there, and it is of no use.
        Assert.False(link.Availability.IsAvailable);
        Assert.Equal(reason, link.Availability.Reason);
        Assert.Equal(string.Empty, link.Version);

        // Nothing was asked of a daemon that does not understand it.
        Assert.Equal(DaemonWire.HelloType, Assert.Single(_daemon.Clients[0].Received).Type);

        time.Advance(DaemonLayerLink.FailureMemory);

        Assert.True(link.Availability.IsAvailable);
    }

    [Fact]
    public async Task A_daemon_that_does_not_answer_the_hello_is_given_up_on_with_a_reason()
    {
        var time = new FakeTimeProvider();
        var link = Link(time);
        _daemon.AnswersHello = false;

        link.Start(_listener);
        await _daemon.ClientAsync();
        await Eventually.Settle();

        Assert.Empty(_listener.Lost);
        Assert.True(link.Availability.IsAvailable);

        await Eventually.Until(
            () =>
            {
                time.Advance(TimeSpan.FromSeconds(1));

                return _listener.Lost.Count == 1;
            },
            "the link to give up");

        Assert.Contains("did not answer", _listener.Lost[0]);
        Assert.Contains("systemctl --user restart capframex-daemon", _listener.Lost[0]);
        Assert.False(link.Availability.IsAvailable);
        Assert.Equal(_listener.Lost[0], link.Availability.Reason);
        await Eventually.Until(() => _daemon.Clients[0].ClosedByPeer, "the connection to close");
    }

    [Fact]
    public async Task The_time_for_the_welcome_does_not_end_a_link_that_was_welcomed()
    {
        var time = new FakeTimeProvider();
        var (link, connection) = await Started(time);

        time.Advance(DaemonLayerLink.WelcomeTimeout + DaemonLayerLink.WelcomeTimeout);
        await Eventually.Settle();

        link.RequestFrames(Game);
        await connection.Subscribed(Game);
        _daemon.Frames(Game, 0, DaemonWire.Frame(1, 1_000_000_000));

        await Frames(1, "a frame long after the welcome");

        Assert.Empty(_listener.Lost);
    }

    [Fact]
    public async Task A_daemon_that_closes_without_an_answer_is_a_reason_that_is_remembered()
    {
        _daemon.AnswersHello = false;
        var link = Link();

        link.Start(_listener);
        (await _daemon.ClientAsync()).Close();

        await Eventually.Until(() => _listener.Lost.Count == 1, "the lost link");

        Assert.Contains("without an answer", _listener.Lost[0]);
        Assert.False(link.Availability.IsAvailable);
        Assert.Equal(_listener.Lost[0], link.Availability.Reason);
    }

    [Fact]
    public async Task A_daemon_that_goes_away_is_reported_once_and_the_link_can_be_started_again()
    {
        var (link, connection) = await Requested(Game);

        _daemon.Announce(DaemonWire.ProcessInfo(Game, "vkcube"));
        await Eventually.Until(() => _listener.Appeared.Count == 1, "the process");

        connection.Close();

        await Eventually.Until(() => _listener.Lost.Count == 1, "the lost link");

        Assert.Contains("closed the connection", _listener.Lost[0]);
        Assert.Contains("systemctl --user start capframex-daemon", _listener.Lost[0]);
        Assert.Equal(string.Empty, link.Version);

        // The socket is still there, and the daemon had answered: it can be tried again.
        Assert.True(link.Availability.IsAvailable);

        // Stopped by itself: a request finds no link, and stopping again reports nothing.
        link.RequestFrames(Other);
        link.Stop();
        await Eventually.Settle();
        Assert.Single(_listener.Lost);
        Assert.Single(_daemon.Clients);

        // Started again it says hello again, reports to the new listener, and asks for nothing it
        // was asked for before the loss.
        var second = new RecordingListener();
        link.Start(second);

        var again = await _daemon.ClientAsync(1);
        await Eventually.Until(() => second.Appeared.Count == 1, "the process on the new connection");
        await Eventually.Settle();

        Assert.Equal(DaemonWire.HelloType, Assert.Single(again.Received).Type);
        Assert.Equal("daemon 7, protocol 2", link.Version);
        Assert.Single(_listener.Appeared);
        Assert.Empty(second.Lost);
    }

    [Fact]
    public async Task A_message_cut_off_by_the_end_of_the_connection_is_a_lost_link_not_a_crash()
    {
        var (_, connection) = await Started();

        connection.Send(
            DaemonWire.ProcessMessage(DaemonWire.ProcessInfo(Game, "vkcube")),
            DaemonWire.ProcessMessage(DaemonWire.ProcessInfo(Other, "half"))[..2000]);
        await Eventually.Until(() => _listener.Appeared.Count == 1, "the complete message");

        connection.Close();

        await Eventually.Until(() => _listener.Lost.Count == 1, "the lost link");

        Assert.Contains("closed the connection", _listener.Lost[0]);
        Assert.Single(_listener.Appeared);
    }

    [Fact]
    public async Task A_connection_that_is_dropped_without_an_orderly_end_is_a_lost_link_too()
    {
        var (_, connection) = await Requested(Game);

        connection.Abort();

        await Eventually.Until(() => _listener.Lost.Count == 1, "the lost link");
        await Eventually.Settle();

        Assert.Contains("CapFrameX capture daemon", Assert.Single(_listener.Lost));
        Assert.Contains("Connection reset by peer", _listener.Lost[0]);
    }

    [Fact]
    public async Task A_write_the_connection_does_not_take_ends_the_link_although_nothing_is_read()
    {
        _daemon.ConnectionFactory = (incoming, outgoing) => new BrokenConnection(incoming, outgoing);
        var link = Link();

        // Not even the hello gets out, and the daemon stays silent: only the writer knows.
        link.Start(_listener);

        await Eventually.Until(() => _listener.Lost.Count == 1, "the lost link");

        Assert.Contains("broke", _listener.Lost[0]);
        Assert.Contains("Broken pipe", _listener.Lost[0]);
        Assert.Equal(string.Empty, link.Version);

        // It ended before the daemon took this client: an attempt that failed, whatever ended it.
        Assert.False(link.Availability.IsAvailable);
        Assert.Equal(_listener.Lost[0], link.Availability.Reason);

        // And the link is its old self: it can be started again.
        _daemon.ConnectionFactory = null;
        link.Start(_listener);

        await Eventually.Until(() => link.Version.Length > 0, "the welcome of the second start");

        Assert.True(link.Availability.IsAvailable);
    }

    [Fact]
    public async Task Stopping_closes_the_connection_forgets_every_request_and_reports_no_loss()
    {
        var (link, connection) = await Requested(Game);

        link.Stop();

        await Eventually.Until(() => connection.ClosedByPeer, "the connection to close");
        await Eventually.Settle();

        Assert.Empty(_listener.Lost);
        Assert.Equal(string.Empty, link.Version);

        // The daemon drops a client's subscriptions with its connection; nothing is taken back first.
        Assert.Equal([(DaemonWire.SubscribeType, Game)], connection.Requests());

        link.Start(_listener);

        var again = await _daemon.ClientAsync(1);
        await Eventually.Until(() => link.Version.Length > 0, "the welcome of the second start");
        await Eventually.Settle();

        Assert.Single(again.Received);
    }

    [Fact]
    public async Task A_socket_nobody_listens_on_is_a_reason_until_a_later_attempt()
    {
        // What a daemon that was killed leaves behind: the file, and nobody behind it.
        var time = new FakeTimeProvider();
        var folder = Directory.CreateTempSubdirectory("cfx-");

        try
        {
            var path = Path.Combine(folder.FullName, "capframex-client.sock");
            await File.WriteAllBytesAsync(path, []);
            var link = new DaemonLayerLink(path, time);

            // Until someone tries, the file is all there is to see.
            Assert.True(link.Availability.IsAvailable);

            link.Start(_listener);

            await Eventually.Until(() => _listener.Lost.Count == 1, "the refused connect");

            Assert.Contains("does not answer", _listener.Lost[0]);
            Assert.Contains(path, _listener.Lost[0]);
            Assert.Contains("systemctl --user start capframex-daemon", _listener.Lost[0]);
            Assert.False(link.Availability.IsAvailable);
            Assert.Equal(_listener.Lost[0], link.Availability.Reason);

            // A frame source that is watched tries again every second and keeps the reason alive;
            // without anyone trying, the answer falls back to what can be seen.
            time.Advance(DaemonLayerLink.FailureMemory);

            Assert.True(link.Availability.IsAvailable);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Started_without_the_socket_the_link_gives_up_with_the_reason_and_connects_nothing()
    {
        _daemon.Stop();
        var link = Link();

        link.Start(_listener);
        link.RequestFrames(Game);

        await Eventually.Until(() => _listener.Lost.Count == 1, "the link to give up");

        Assert.Equal(link.Availability.Reason, _listener.Lost[0]);
        Assert.Contains("is not running", _listener.Lost[0]);
        Assert.Empty(_daemon.Clients);
    }

    [Fact]
    public async Task A_connect_that_hangs_blocks_nobody_and_ends_as_a_reason()
    {
        var time = new FakeTimeProvider();
        var endpoint = new HangingEndpoint();
        var link = new DaemonLayerLink(endpoint, time);

        // Returns at once, although nothing ever answers.
        link.Start(_listener);
        link.RequestFrames(Game);

        await Eventually.Until(() => endpoint.Connects == 1, "the connect to begin");
        await Eventually.Settle();
        Assert.Empty(_listener.Lost);
        Assert.True(link.Availability.IsAvailable);

        // The one connection is all there is: a request opens no other.
        Assert.Equal(1, endpoint.Connects);

        await Eventually.Until(
            () =>
            {
                time.Advance(TimeSpan.FromSeconds(1));

                return _listener.Lost.Count == 1;
            },
            "the connect to be given up");

        Assert.Contains("did not accept a connection", _listener.Lost[0]);
        Assert.Contains("the daemon's socket", _listener.Lost[0]);
        Assert.Contains("systemctl --user restart capframex-daemon", _listener.Lost[0]);
        Assert.False(link.Availability.IsAvailable);
        Assert.Equal(_listener.Lost[0], link.Availability.Reason);
    }

    [Fact]
    public async Task The_frame_source_on_the_daemon_client_lists_captures_and_survives_a_restart_of_the_daemon()
    {
        var time = new FakeTimeProvider();
        var source = new LayerFrameSource(Link(time), new DeadInspector(), time);

        Assert.Empty(_daemon.Clients);

        // A game under Proton that was running before anybody looked.
        _daemon.Announce(DaemonWire.ProcessInfo(
            Game, "Game.exe", executablePath: "/opt/proton/files/bin/wine64-preloader", programPath: "/games/Game/Game.exe",
            flags: DaemonWire.Wine, applicationName: "Game.exe", engineName: "DXVK", gpuName: "NVIDIA RTX A2000",
            launcher: "Steam > Proton", swapchainCount: 1, width: 2560, height: 1440, presentMode: DaemonWire.Immediate));

        await using var watch = await source.WatchAsync();

        // The daemon tells the late client of the game; the source asks for its frames.
        var connection = await _daemon.ClientAsync();
        await connection.Subscribed(Game);
        Assert.Equal("daemon 7, protocol 2", source.Info.Version);
        Assert.Equal(FrameMetrics.CpuBusy | FrameMetrics.SwapChain, source.Info.AvailableMetrics);

        var subscription = await source.SubscribeAsync(Game);
        _daemon.Frames(Game, 0, DaemonWire.Frame(2, 9_010_000_000), DaemonWire.Frame(3, 9_020_000_000));

        IReadOnlyList<PresentingProcess> listed = [];
        await Eventually.Until(
            () => (listed = source.GetPresentingProcessesAsync().AsTask().Result).Count == 1,
            "the process to be listed");

        Assert.Equal("Game.exe", listed[0].ProcessName);
        Assert.Equal("DXVK", listed[0].GraphicsApi);
        Assert.Equal("/games/Game/Game.exe", listed[0].ExecutablePath);
        Assert.Equal("IMMEDIATE", listed[0].Activity!.PresentMode);
        Assert.Equal(FrameMetrics.CpuBusy | FrameMetrics.SwapChain | FrameMetrics.PresentMode, source.Info.AvailableMetrics);

        // One subscription on the one connection, whoever wants the frames.
        Assert.Equal([(DaemonWire.SubscribeType, Game)], connection.Requests());

        // A pass: the game presented, so nobody is asked whether it runs - and the inspector here
        // would say no.
        source.CompletePass();
        Assert.Single(await source.GetPresentingProcessesAsync());

        // The daemon is stopped in the middle of it.
        _daemon.Stop();

        var captured = new List<FrameSample>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await foreach (var frame in subscription.Frames.WithCancellation(timeout.Token))
        {
            captured.Add(frame);
        }

        Assert.Equal([9.001, 9.011], captured.Select(frame => frame.TimeInSeconds));
        Assert.All(captured, frame => Assert.Equal(10, frame.MsBetweenPresents));
        Assert.Empty(await source.GetPresentingProcessesAsync());
        Assert.False(source.Availability.IsAvailable);
        Assert.Equal(string.Empty, source.Info.Version);
        await subscription.DisposeAsync();

        // Passes while it is gone find nothing and throw nothing.
        source.CompletePass();
        source.CompletePass();
        Assert.Empty(await source.GetPresentingProcessesAsync());

        // It is started again; the next passes find it, and the game's layer finds it too.
        _daemon.Restart();

        FakeDaemonClient? again = null;
        await Eventually.Until(
            () =>
            {
                source.CompletePass();
                again = _daemon.Clients.Skip(1).FirstOrDefault(client => client.Greeted);

                return again is not null;
            },
            "the source to find the daemon again");

        _daemon.Announce(DaemonWire.ProcessInfo(Game, "Game.exe", flags: DaemonWire.Wine, engineName: "vkd3d"));
        await again!.Subscribed(Game);
        _daemon.Frames(Game, 0, DaemonWire.Frame(900, 60_000_000_000));

        await Eventually.Until(
            () => (listed = source.GetPresentingProcessesAsync().AsTask().Result).Count == 1,
            "the process to be listed again");

        Assert.Equal("D3D12 (vkd3d)", listed[0].GraphicsApi);

        // A Windows program whose path the daemon could not find has none: not Wine's either.
        Assert.Null(listed[0].ExecutablePath);
        Assert.True(source.Availability.IsAvailable);

        // Its layer disconnects: the daemon says so, and the source lets go of it.
        _daemon.Gone(Game);

        await Eventually.Until(
            () => source.GetPresentingProcessesAsync().AsTask().Result.Count == 0,
            "the process to leave the list");
        await Eventually.Until(() => again.Subscriptions.Count == 0, "the unsubscription");
    }

    /// <summary>An endpoint whose socket seems to be there and never accepts.</summary>
    private sealed class HangingEndpoint : IDaemonEndpoint
    {
        private int _connects;

        public int Connects => Volatile.Read(ref _connects);

        public string Name => "the daemon's socket";

        public PlatformAvailability Probe() => PlatformAvailability.Available;

        public ValueTask<Stream> ConnectAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _connects);

            // Not even the cancellation is honoured: the link has to give up on its own.
            return new ValueTask<Stream>(new TaskCompletionSource<Stream>().Task);
        }
    }

    /// <summary>A connection whose writes can be made to wait, as a socket's do while its buffer is full.</summary>
    private sealed class StallingConnection(MemoryPipe incoming, MemoryPipe outgoing) : MemoryConnection(incoming, outgoing)
    {
        private volatile TaskCompletionSource? _stalled;

        public void Stall() => _stalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Resume() => Interlocked.Exchange(ref _stalled, null)?.TrySetResult();

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_stalled is { } stalled)
            {
                await stalled.Task.WaitAsync(cancellationToken);
            }

            await base.WriteAsync(buffer, cancellationToken);
        }
    }

    /// <summary>A connection that takes no write and delivers nothing.</summary>
    private sealed class BrokenConnection(MemoryPipe incoming, MemoryPipe outgoing) : MemoryConnection(incoming, outgoing)
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException(new IOException("Broken pipe"));
    }

    /// <summary>An inspector that calls every process gone, and knows the path of none.</summary>
    private sealed class DeadInspector : IProcessInspector
    {
        public bool IsAlive(int processId) => false;

        public string? ExecutablePath(int processId) => "/opt/proton/files/bin/wine64-preloader";
    }
}
