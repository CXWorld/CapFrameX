using System.Buffers.Binary;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Capture.Daemon;
using CapFrameX.Service.Linux.Capture.FrameSource;
using CapFrameX.Service.Linux.Capture.Protocol;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Linux.Tests.Daemon;

/// <summary>
/// The daemon client against a fake daemon on a real Unix domain socket: what it sends, what it
/// makes of the daemon's messages, and how it takes a daemon that misbehaves or goes away.
/// </summary>
/// <remarks>
/// The messages are the ones <c>common.h</c>, <c>ipc.c</c> and <c>main.c</c> define, played by hand.
/// That the real daemon and the real layer send exactly these, and when, is read from their sources
/// and not observed: neither was ever run against this client.
/// </remarks>
public sealed class DaemonLayerLinkTests : IAsyncLifetime
{
    private const int Game = 31337;
    private const int Other = 4711;

    private static readonly FrameMetrics DisplayTiming =
        FrameMetrics.DisplayChange | FrameMetrics.RenderComplete | FrameMetrics.UntilDisplayed;

    private readonly FakeDaemon _daemon = new();
    private readonly RecordingListener _listener = new();
    private readonly List<DaemonLayerLink> _links = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var link in _links)
        {
            link.Stop();
        }

        await _daemon.DisposeAsync();
    }

    private DaemonLayerLink Link(TimeProvider? time = null)
    {
        var link = new DaemonLayerLink(_daemon.SocketPath, time);

        _links.Add(link);

        return link;
    }

    /// <summary>A started link and its control connection, after the status request arrived.</summary>
    /// <summary>
    /// The frames' start times in seconds. To the microsecond: a start is the stamp of the present
    /// less a frame time the layer sends as a float.
    /// </summary>
    private static void AssertStarts(double[] expected, IReadOnlyList<FrameSample> frames)
    {
        Assert.Equal(expected.Length, frames.Count);

        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], frames[i].TimeInSeconds, 6);
        }
    }

    private async Task<(DaemonLayerLink Link, FakeDaemonClient Control)> Started(TimeProvider? time = null)
    {
        var link = Link(time);

        link.Start(_listener);

        return (link, await _daemon.ClientAsync(LayerMessageType.StatusRequest));
    }

    [Fact]
    public void Without_the_socket_the_link_says_where_it_looked_and_what_to_start()
    {
        var path = Path.Combine(Path.GetDirectoryName(_daemon.SocketPath)!, "capframex.sock");
        var link = new DaemonLayerLink(path);

        var availability = link.Availability;

        Assert.False(availability.IsAvailable);
        Assert.Contains(path, availability.Reason);
        Assert.Contains("capframex-daemon", availability.Reason);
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
        var link = new DaemonLayerLink(Path.Combine(Path.GetTempPath(), new string('x', 300), "capframex.sock"));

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
    public async Task Starting_connects_once_and_asks_for_the_status()
    {
        var (link, control) = await Started();

        link.Start(_listener);
        await Eventually.Settle();

        var request = Assert.Single(control.Received);
        Assert.Equal(LayerMessageType.StatusRequest, request.Header.Type);
        Assert.Equal(0u, request.Header.PayloadSize);
        Assert.Single(_daemon.Clients);
        Assert.Equal(PlatformAvailability.Available, link.Availability);
    }

    [Fact]
    public async Task A_process_is_announced_once_a_layer_reported_it()
    {
        var (_, control) = await Started();

        // The daemon's process monitor found a game: it has a path, but no layer said it presents.
        await control.SendAsync(DaemonWire.MonitorGame(LayerMessageType.GameStarted, Other, "glxgears", "/usr/bin/glxgears"));

        // A layer said hello: the kernel's comm name, no path, no present timing known yet.
        await control.SendAsync(DaemonWire.LayerGame(LayerMessageType.GameStarted, Game, "Cyberpunk2077.e"));
        await Eventually.Until(() => _listener.Appeared.Count == 1, "the layer's process");

        var announced = _listener.Appeared[0];
        Assert.Equal(new LayerProcess(Game, "Cyberpunk2077.e"), announced);
        Assert.Null(announced.ExecutablePath);
        Assert.Equal(FrameMetrics.None, announced.Metrics);

        // The device was created: the layer's second hello carries the GPU and the timing flag.
        await control.SendAsync(DaemonWire.LayerGame(
            LayerMessageType.GameUpdated, Game, "Cyberpunk2077.e", gpu: "AMD Radeon RX 9070 XT", width: 3840, height: 2160, presentTiming: true));
        await Eventually.Until(() => _listener.Appeared.Count == 2, "the update");

        Assert.Equal(Game, _listener.Appeared[1].ProcessId);
        Assert.Equal(DisplayTiming, _listener.Appeared[1].Metrics);
    }

    [Fact]
    public async Task What_the_process_monitor_knows_is_added_to_the_layers_process()
    {
        var (_, control) = await Started();

        // Monitor first, as for a game that was started after the daemon.
        await control.SendAsync(
            DaemonWire.MonitorGame(LayerMessageType.GameStarted, Game, "supertuxkart-1.4-linux", "/opt/stk/bin/supertuxkart-1.4-linux"),
            DaemonWire.LayerGame(LayerMessageType.GameStarted, Game, "supertuxkart-1."));
        await Eventually.Until(() => _listener.Appeared.Count == 1, "the process");

        // The monitor's name is the whole file name; the layer's is cut at 15 characters.
        Assert.Equal("supertuxkart-1.4-linux", _listener.Appeared[0].Name);
        Assert.Equal("/opt/stk/bin/supertuxkart-1.4-linux", _listener.Appeared[0].ExecutablePath);

        // Layer first, as the status request answers it for a game that already ran.
        await control.SendAsync(DaemonWire.LayerGame(LayerMessageType.GameStarted, Other, "vkcube", presentTiming: true));
        await control.SendAsync(DaemonWire.MonitorGame(LayerMessageType.GameStarted, Other, "vkcube", "/usr/bin/vkcube"));
        await Eventually.Until(() => _listener.Appeared.Count == 3, "both reports of the second process");

        Assert.Null(_listener.Appeared[1].ExecutablePath);
        Assert.Equal("/usr/bin/vkcube", _listener.Appeared[2].ExecutablePath);

        // What the monitor sent says nothing about the layer: the timing flag stays the layer's.
        Assert.Equal(DisplayTiming, _listener.Appeared[2].Metrics);
    }

    [Fact]
    public async Task An_exit_the_daemon_reports_is_passed_on()
    {
        var (_, control) = await Started();

        await control.SendAsync(
            DaemonWire.LayerGame(LayerMessageType.GameStarted, Game, "vkcube"),
            DaemonWire.Message(LayerMessageType.GameStopped, DaemonWire.Game(Game, "vkcube")));

        await Eventually.Until(() => _listener.Exited.Count == 1, "the exit");

        Assert.Equal([Game], _listener.Exited);
        Assert.Single(_listener.Appeared);
    }

    [Fact]
    public async Task Messages_the_client_has_no_use_for_are_skipped()
    {
        var (_, control) = await Started();

        await control.SendAsync(
            DaemonWire.Message(LayerMessageType.Pong, []),
            DaemonWire.Message(LayerMessageType.IgnoreListUpdated, []),
            DaemonWire.Message(LayerMessageType.IgnoreListResponse, [2, 0, 0, 0, (byte)'a', 0, (byte)'b', 0]),
            DaemonWire.Message((LayerMessageType)250, new byte[33]),
            DaemonWire.FrameMessage(Game, 1, 1_000_000_000, 8.3f),
            DaemonWire.LayerGame(LayerMessageType.GameStarted, Game, "vkcube"));

        await Eventually.Until(() => _listener.Appeared.Count == 1, "the process behind the other messages");

        // Frames only count on the connection that asked for them.
        Assert.Empty(_listener.Frames);
        Assert.Empty(_listener.Lost);
    }

    [Fact]
    public async Task Each_requested_process_gets_a_connection_that_subscribes_to_it()
    {
        var (link, control) = await Started();

        link.RequestFrames(Game);
        link.RequestFrames(Game);
        link.RequestFrames(Other);

        var gameFrames = await _daemon.ClientAsync(LayerMessageType.StartCapture, Game);
        var otherFrames = await _daemon.ClientAsync(LayerMessageType.StartCapture, Other);
        await Eventually.Settle();

        // The daemon keeps one subscription per connection, and reads one message per connection.
        Assert.Equal(3, _daemon.Clients.Count);
        Assert.NotSame(gameFrames, otherFrames);
        Assert.Equal(4u, Assert.Single(gameFrames.Received).Header.PayloadSize);
        Assert.Single(otherFrames.Received);
        Assert.Single(control.Received);
    }

    [Fact]
    public async Task Frames_are_decoded_in_order_whatever_the_socket_makes_of_the_messages()
    {
        var (link, _) = await Started();
        link.RequestFrames(Game);
        var frames = await _daemon.ClientAsync(LayerMessageType.StartCapture, Game);

        // Three frames in one read, as at a high frame rate.
        await frames.SendAsync(
            DaemonWire.FrameMessage(Game, 1, 5_000_000_000, 0f),
            DaemonWire.FrameMessage(Game, 2, 5_008_333_333, 8.333333f),
            DaemonWire.FrameMessage(Game, 3, 5_016_666_666, 8.333333f));

        // One frame in two reads.
        var split = DaemonWire.FrameMessage(
            Game, 4, 5_025_000_000, 8.333334f, actualPresentTimeNs: 5_030_000_000, msUntilRenderComplete: 3.5f, msUntilDisplayed: 5f, actualFrametimeMs: 8.25f);
        await frames.SendAsync(split[..40]);
        await Eventually.Until(() => _listener.Frames.Count == 3, "the first three frames");
        await frames.SendAsync(split[40..]);

        await Eventually.Until(() => _listener.Frames.Count == 4, "the split frame");

        var received = _listener.Frames;
        Assert.All(received, frame => Assert.Equal(Game, frame.ProcessId));

        // Seconds on the layer's monotonic clock, not relative to the first frame - and the time
        // the CPU started on each frame: the stamp of its present less its frame time.
        AssertStarts([5.0, 5.0, 5.008333333, 5.016666666], received);
        Assert.Equal(0, received[0].MsBetweenPresents);
        Assert.Equal(8.333333, received[1].MsBetweenPresents, 5);

        // Zero is "not measured": without present timing there is no display side.
        Assert.Null(received[1].MsBetweenDisplayChange);
        Assert.Null(received[1].MsUntilRenderComplete);
        Assert.Null(received[1].MsUntilDisplayed);
        Assert.Equal(8.25, received[3].MsBetweenDisplayChange);
        Assert.Equal(3.5, received[3].MsUntilRenderComplete);
        Assert.Equal(5.0, received[3].MsUntilDisplayed);
    }

    [Fact]
    public async Task Frame_data_that_is_not_what_the_protocol_defines_is_dropped_frame_by_frame()
    {
        var (link, _) = await Started();
        link.RequestFrames(Game);
        var frames = await _daemon.ClientAsync(LayerMessageType.StartCapture, Game);

        byte[] batchWithTail = [.. DaemonWire.Frame(Game, 5, 5_000_000_000, 8f), .. new byte[20]];

        await frames.SendAsync(
            DaemonWire.FrameMessage(Other, 1, 1_000_000_000, 8f),
            DaemonWire.FrameMessage(Game, 2, 2_000_000_000, float.NaN),
            DaemonWire.FrameMessage(Game, 3, 3_000_000_000, -4f),
            DaemonWire.Message(LayerMessageType.FrametimeData, new byte[10]),
            DaemonWire.Message(LayerMessageType.FrametimeData, []),
            DaemonWire.LayerGame(LayerMessageType.GameStarted, Other, "vkcube"),
            DaemonWire.Message(LayerMessageType.FrametimeData, batchWithTail),
            DaemonWire.FrameMessage(Game, 6, 6_000_000_000, 8f));

        await Eventually.Until(() => _listener.Frames.Count == 2, "the two frames that are in order");

        AssertStarts([4.992, 5.992], _listener.Frames);

        // A broadcast that reaches a frame connection is the control connection's to handle.
        Assert.Empty(_listener.Appeared);
        Assert.Empty(_listener.Lost);
        Assert.False(frames.ClosedByPeer);
    }

    [Fact]
    public async Task Gaps_in_the_frame_numbers_are_counted_as_frames_that_did_not_arrive()
    {
        var (link, _) = await Started();
        link.RequestFrames(Game);
        var frames = await _daemon.ClientAsync(LayerMessageType.StartCapture, Game);

        // The daemon handles the first message of each of its reads and drops the rest: 3 and 4
        // are gone. 300 is another swap chain, and 1 a new one; neither is a loss.
        ulong[] numbers = [1, 2, 5, 6, 300, 301, 1, 2];

        await frames.SendAsync([.. numbers.Select((number, index) =>
            DaemonWire.FrameMessage(Game, number, 1_000_000_000 + (ulong)index * 10_000_000, 10f))]);

        await Eventually.Until(() => _listener.Frames.Count == numbers.Length, "every frame that was sent");

        Assert.Equal(2, link.MissedFrames);
    }

    [Fact]
    public async Task Releasing_a_process_closes_its_connection_and_no_other()
    {
        var (link, control) = await Started();
        link.RequestFrames(Game);
        link.RequestFrames(Other);
        var gameFrames = await _daemon.ClientAsync(LayerMessageType.StartCapture, Game);
        var otherFrames = await _daemon.ClientAsync(LayerMessageType.StartCapture, Other);

        link.ReleaseFrames(Game);

        await Eventually.Until(() => gameFrames.ClosedByPeer, "the released connection to close");
        Assert.False(otherFrames.ClosedByPeer);
        Assert.False(control.ClosedByPeer);

        // Asked again, it gets a new connection.
        link.RequestFrames(Game);
        await _daemon.ClientAsync(LayerMessageType.StartCapture, Game, skip: 1);
    }

    [Fact]
    public async Task A_process_message_that_is_too_short_is_ignored_and_the_next_one_is_read()
    {
        var (_, control) = await Started();

        await control.SendAsync(
            DaemonWire.Message(LayerMessageType.GameStarted, DaemonWire.Game(Other, "truncated")[..100]),
            DaemonWire.Message(LayerMessageType.GameUpdated, []),
            DaemonWire.Message(LayerMessageType.GameStopped, [1, 2]),
            DaemonWire.LayerGame(LayerMessageType.GameStarted, 0, "no process id"),
            DaemonWire.LayerGame(LayerMessageType.GameStarted, Game, "vkcube"));

        await Eventually.Until(() => _listener.Appeared.Count == 1, "the complete message");

        Assert.Equal(Game, _listener.Appeared[0].ProcessId);
        Assert.Empty(_listener.Exited);
        Assert.Empty(_listener.Lost);
    }

    [Fact]
    public async Task A_message_cut_off_by_the_end_of_the_connection_is_a_lost_link_not_a_crash()
    {
        var (link, control) = await Started();

        await control.SendAsync(
            DaemonWire.LayerGame(LayerMessageType.GameStarted, Game, "vkcube"),
            DaemonWire.LayerGame(LayerMessageType.GameStarted, Other, "half")[..2000]);
        await Eventually.Until(() => _listener.Appeared.Count == 1, "the complete message");

        control.Close();

        await Eventually.Until(() => _listener.Lost.Count == 1, "the lost link");

        Assert.Contains("closed the connection", _listener.Lost[0]);
        Assert.Single(_listener.Appeared);

        // The socket is still there, and nothing failed at connecting: the daemon can be tried again.
        Assert.True(link.Availability.IsAvailable);
    }

    [Fact]
    public async Task A_connection_that_is_dropped_without_an_orderly_end_is_a_lost_link_too()
    {
        var (link, control) = await Started();
        link.RequestFrames(Game);
        var frames = await _daemon.ClientAsync(LayerMessageType.StartCapture, Game);

        frames.Abort();
        control.Abort();

        await Eventually.Until(() => _listener.Lost.Count == 1, "the lost link");
        await Eventually.Settle();

        // Whichever way the system reported it, it is one loss with a reason.
        Assert.Single(_listener.Lost);
        Assert.Contains("CapFrameX capture daemon", _listener.Lost[0]);
    }

    [Fact]
    public async Task An_oversized_message_on_the_control_connection_ends_the_link()
    {
        var (link, control) = await Started();
        link.RequestFrames(Game);
        var frames = await _daemon.ClientAsync(LayerMessageType.StartCapture, Game);

        // Nothing can be read behind a length that is not believed, so the connection is given up.
        await control.SendAsync(
            DaemonWire.Header(LayerMessageType.GameStarted, LayerProtocolReader.MaxPayloadSize + 1),
            DaemonWire.LayerGame(LayerMessageType.GameStarted, Game, "vkcube"));

        await Eventually.Until(() => _listener.Lost.Count == 1, "the lost link");

        Assert.Contains("cannot read", _listener.Lost[0]);
        Assert.Empty(_listener.Appeared);
        await Eventually.Until(() => control.ClosedByPeer && frames.ClosedByPeer, "every connection to close");
    }

    [Fact]
    public async Task An_oversized_message_on_a_frame_connection_costs_only_that_connection()
    {
        var time = new FakeTimeProvider();
        var (link, control) = await Started(time);
        link.RequestFrames(Game);
        var frames = await _daemon.ClientAsync(LayerMessageType.StartCapture, Game);

        await frames.SendAsync(
            DaemonWire.FrameMessage(Game, 1, 1_000_000_000, 8f),
            DaemonWire.Header(LayerMessageType.FrametimeData, uint.MaxValue));

        await Eventually.Until(() => frames.ClosedByPeer, "the frame connection to close");
        Assert.False(control.ClosedByPeer);

        // It is opened again after the retry delay, and frames flow again.
        FakeDaemonClient? again = null;

        await Eventually.Until(
            () =>
            {
                time.Advance(TimeSpan.FromMilliseconds(250));
                again = _daemon.Clients.LastOrDefault(client =>
                    !ReferenceEquals(client, frames) && client.Received is [{ Header.Type: LayerMessageType.StartCapture }, ..]);

                return again is not null;
            },
            "the frame connection to be opened again");

        await again!.SendAsync(DaemonWire.FrameMessage(Game, 2, 2_000_000_000, 8f));
        await Eventually.Until(() => _listener.Frames.Count == 2, "a frame on the new connection");

        AssertStarts([0.992, 1.992], _listener.Frames);
        Assert.Empty(_listener.Lost);
    }

    [Fact]
    public async Task A_daemon_that_goes_away_is_reported_once_and_the_link_can_be_started_again()
    {
        var (link, control) = await Started();
        link.RequestFrames(Game);
        var frames = await _daemon.ClientAsync(LayerMessageType.StartCapture, Game);
        await control.SendAsync(DaemonWire.LayerGame(LayerMessageType.GameStarted, Game, "vkcube"));
        await Eventually.Until(() => _listener.Appeared.Count == 1, "the process");

        control.Close();

        await Eventually.Until(() => _listener.Lost.Count == 1, "the lost link");
        await Eventually.Until(() => frames.ClosedByPeer, "the frame connection to close with the link");

        // Stopped by itself: a request finds no link, and stopping again reports nothing.
        link.RequestFrames(Other);
        link.Stop();
        await Eventually.Settle();
        Assert.Single(_listener.Lost);
        Assert.Equal(2, _daemon.Clients.Count);

        // Started again it asks for the status again and reports to the new listener.
        var second = new RecordingListener();
        link.Start(second);
        var control2 = await _daemon.ClientAsync(LayerMessageType.StatusRequest, skip: 1);
        await control2.SendAsync(DaemonWire.LayerGame(LayerMessageType.GameStarted, Game, "vkcube"));

        await Eventually.Until(() => second.Appeared.Count == 1, "the process on the new connection");
        Assert.Single(_listener.Appeared);
    }

    [Fact]
    public async Task Stopping_closes_every_connection_and_reports_no_loss()
    {
        var (link, control) = await Started();
        link.RequestFrames(Game);
        var frames = await _daemon.ClientAsync(LayerMessageType.StartCapture, Game);

        link.Stop();

        await Eventually.Until(() => control.ClosedByPeer && frames.ClosedByPeer, "both connections to close");
        await Eventually.Settle();

        Assert.Empty(_listener.Lost);
    }

    [Fact]
    public async Task A_socket_nobody_listens_on_is_a_reason_until_a_later_attempt()
    {
        // What a daemon that was killed leaves behind: the file, and nobody behind it.
        var time = new FakeTimeProvider();
        var path = Path.Combine(Path.GetDirectoryName(_daemon.SocketPath)!, "stale.sock");
        await File.WriteAllBytesAsync(path, []);
        var link = new DaemonLayerLink(path, time);

        // Until someone tries, the file is all there is to see.
        Assert.True(link.Availability.IsAvailable);

        link.Start(_listener);

        await Eventually.Until(() => _listener.Lost.Count == 1, "the refused connect");

        Assert.Contains("does not answer", _listener.Lost[0]);
        Assert.Contains(path, _listener.Lost[0]);
        Assert.False(link.Availability.IsAvailable);
        Assert.Equal(_listener.Lost[0], link.Availability.Reason);

        // A frame source that is watched tries again every second and keeps the reason alive;
        // without anyone trying, the answer falls back to what can be seen.
        time.Advance(DaemonLayerLink.FailureMemory);

        Assert.True(link.Availability.IsAvailable);
    }

    [Fact]
    public async Task Started_without_the_socket_the_link_gives_up_with_the_reason_and_connects_nothing()
    {
        var path = Path.Combine(Path.GetDirectoryName(_daemon.SocketPath)!, "capframex.sock");
        var link = new DaemonLayerLink(path);

        link.Start(_listener);
        link.RequestFrames(Game);

        await Eventually.Until(() => _listener.Lost.Count == 1, "the link to give up");

        Assert.Equal(link.Availability.Reason, _listener.Lost[0]);
        Assert.Contains("is not running", _listener.Lost[0]);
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

        // The control connection and the frame connection, each with its timeout running.
        await Eventually.Until(() => endpoint.Connects == 2, "both connects to begin");
        await Eventually.Settle();
        Assert.Empty(_listener.Lost);
        Assert.True(link.Availability.IsAvailable);

        time.Advance(DaemonLayerLink.ConnectTimeout);

        await Eventually.Until(() => _listener.Lost.Count == 1, "the connect to be given up");

        Assert.Contains("did not accept a connection", _listener.Lost[0]);
        Assert.Contains("the daemon's socket", _listener.Lost[0]);
        Assert.False(link.Availability.IsAvailable);
        Assert.Equal(_listener.Lost[0], link.Availability.Reason);
    }

    [Fact]
    public async Task The_frame_source_on_the_daemon_client_lists_captures_and_survives_a_restart_of_the_daemon()
    {
        var time = new FakeTimeProvider();
        var inspector = new AliveInspector();
        var source = new LayerFrameSource(Link(time), inspector, time);

        Assert.Empty(_daemon.Clients);

        await using var watch = await source.WatchAsync();
        var control = await _daemon.ClientAsync(LayerMessageType.StatusRequest);

        // The daemon answers the status request with the layer it knows; the source asks for its frames.
        await control.SendAsync(DaemonWire.LayerGame(LayerMessageType.GameStarted, Game, "vkcube", presentTiming: true));
        var frames = await _daemon.ClientAsync(LayerMessageType.StartCapture, Game);

        var subscription = await source.SubscribeAsync(Game);
        await frames.SendAsync(
            DaemonWire.FrameMessage(Game, 1, 9_000_000_000, 0f),
            DaemonWire.FrameMessage(Game, 2, 9_010_000_000, 10f, actualPresentTimeNs: 9_020_000_000, msUntilDisplayed: 10f, actualFrametimeMs: 10f));

        IReadOnlyList<PresentingProcess> listed = [];
        await Eventually.Until(
            () => (listed = source.GetPresentingProcessesAsync().AsTask().Result).Count == 1
                && source.Info.AvailableMetrics != FrameMetrics.None,
            "the process to be listed");

        Assert.Equal("vkcube", listed[0].ProcessName);
        Assert.Equal("Vulkan", listed[0].GraphicsApi);
        Assert.Equal("/usr/bin/vkcube", listed[0].ExecutablePath);
        Assert.Equal(FrameMetrics.DisplayChange | FrameMetrics.UntilDisplayed, source.Info.AvailableMetrics);
        Assert.Single(Assert.Single(_daemon.Clients, client => client.Received is [{ Header.Type: LayerMessageType.StartCapture }, ..]).Received);

        // The daemon is stopped in the middle of it.
        _daemon.Stop();

        var captured = new List<FrameSample>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await foreach (var frame in subscription.Frames.WithCancellation(timeout.Token))
        {
            captured.Add(frame);
        }

        AssertStarts([9.0, 9.0], captured);
        Assert.Empty(await source.GetPresentingProcessesAsync());
        Assert.False(source.Availability.IsAvailable);
        await subscription.DisposeAsync();

        // Passes while it is gone find nothing and throw nothing.
        source.CompletePass();
        source.CompletePass();
        Assert.Empty(await source.GetPresentingProcessesAsync());

        // It is started again on the same socket; the next passes find it.
        await using var restarted = new FakeDaemon(_daemon.SocketPath);

        FakeDaemonClient? control2 = null;
        await Eventually.Until(
            () =>
            {
                source.CompletePass();
                control2 = restarted.Clients.FirstOrDefault(client => client.Received is [{ Header.Type: LayerMessageType.StatusRequest }, ..]);

                return control2 is not null;
            },
            "the source to find the daemon again");

        await control2!.SendAsync(DaemonWire.LayerGame(LayerMessageType.GameStarted, Game, "vkcube"));
        var frames2 = await restarted.ClientAsync(LayerMessageType.StartCapture, Game);
        await frames2.SendAsync(DaemonWire.FrameMessage(Game, 900, 60_000_000_000, 10f));

        await Eventually.Until(
            () => source.GetPresentingProcessesAsync().AsTask().Result.Count == 1,
            "the process to be listed again");
        Assert.True(source.Availability.IsAvailable);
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

    private sealed class AliveInspector : IProcessInspector
    {
        public bool IsAlive(int processId) => true;

        public string? ExecutablePath(int processId) => "/usr/bin/vkcube";
    }
}
