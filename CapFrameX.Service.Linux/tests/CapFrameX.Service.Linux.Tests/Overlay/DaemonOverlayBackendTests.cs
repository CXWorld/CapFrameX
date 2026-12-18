using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Overlay;
using CapFrameX.Service.Linux.Tests.Daemon;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Linux.Tests.Overlay;

/// <summary>
/// The overlay's connection to the daemon, against one in memory: what it sends and when, what it
/// makes of the layers' reports, and how it takes a daemon that is old, silent or restarted.
/// </summary>
public sealed class DaemonOverlayBackendTests : IAsyncLifetime
{
    private const int Game = 31337;
    private const string Template = """{"version":1,"root":{"type":"text","text":"Über"}}""";

    private const uint Drawing = 1;
    private const uint Hidden = 2;
    private const uint Rejected = 3;
    private const uint Failed = 4;

    private readonly FakeOverlayDaemon _daemon = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
    private readonly DaemonOverlayBackend _overlay;

    public DaemonOverlayBackendTests() => _overlay = new DaemonOverlayBackend(_daemon, _time);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _overlay.DisposeAsync();

    /// <summary>An overlay shown in the game, and its connection as the daemon has it.</summary>
    private async Task<FakeOverlayDaemon.Publisher> ShowAsync()
    {
        await _overlay.SetOptionsAsync(new OverlayOptions(150, OverlayAnchor.TopRight, 10, 20, true));
        await _overlay.ApplyAsync(Template);
        await _overlay.PublishValuesAsync("""{"fps":60}""");
        await _overlay.SetTargetAsync(Game);
        await _overlay.SetVisibleAsync(true);

        var publisher = await _daemon.PublisherAsync();
        await Eventually.Until(() => publisher.Target == (Game, true), "the target");

        return publisher;
    }

    /// <summary>Lets the backend's pauses pass until something is there.</summary>
    private Task Passing(Func<bool> condition, string what) => Eventually.Until(
        () =>
        {
            _time.Advance(TimeSpan.FromMilliseconds(250));

            return condition();
        },
        what);

    [Fact]
    public async Task Without_a_scene_nothing_connects_whatever_else_is_wanted()
    {
        await _overlay.SetTargetAsync(Game);
        await _overlay.SetVisibleAsync(true);
        await _overlay.PublishValuesAsync("{}");
        _time.Advance(TimeSpan.FromMinutes(1));
        await Eventually.Settle();

        Assert.True(_overlay.Availability.IsAvailable);
        Assert.Equal(OverlayBackendState.Off, _overlay.State);
        Assert.Empty(_daemon.Publishers);
    }

    [Fact]
    public async Task A_shown_overlay_is_told_whole_and_its_target_last()
    {
        var publisher = await ShowAsync();

        Assert.Null(publisher.Offence);
        Assert.Equal(0x402u, publisher.Types[^1]);
        Assert.Equal([150u, 1u, 10u, 20u, 1u], publisher.Options!);
        Assert.Equal("""{"fps":60}""", publisher.Values[^1].Json);

        var (revision, file) = Assert.Single(publisher.Scenes);
        var scene = OverlaySceneTests.Read(file);

        Assert.Equal(revision, scene.Revision);
        Assert.Equal("Über", (string)scene.Template["root"]!["text"]!);

        // Numbers begin with the clock, so a layer never takes a later service's scene for the one it has.
        Assert.True(revision >= (ulong)_time.GetUtcNow().ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task Only_what_changed_is_sent_again()
    {
        var publisher = await ShowAsync();
        var before = publisher.Types.Count;

        await _overlay.SetTargetAsync(Game);
        await _overlay.SetVisibleAsync(true);
        await _overlay.SetOptionsAsync(new OverlayOptions(150, OverlayAnchor.TopRight, 10, 20, true));
        await _overlay.PublishValuesAsync("""{"fps":61}""");
        await Eventually.Until(() => publisher.Values[^1].Json.Contains("61"), "the new values");

        Assert.Equal([0x404u], publisher.Types.Skip(before));
        Assert.True(publisher.Values[^1].Revision > publisher.Values[0].Revision || publisher.Values.Count == 1);

        await _overlay.SetVisibleAsync(false);
        await Eventually.Until(() => publisher.Target == (Game, false), "the hide");
        Assert.Single(publisher.Scenes);
    }

    [Fact]
    public async Task A_large_scene_goes_in_pieces_the_daemon_takes()
    {
        await _overlay.ApplyAsync("{\"version\":1,\"root\":{\"type\":\"text\",\"text\":\"" + new string('x', 400_000) + "\"}}");

        var publisher = await _daemon.PublisherAsync();
        await Eventually.Until(() => publisher.Scenes.Count == 1, "the scene");

        Assert.Null(publisher.Offence);
        Assert.True(publisher.Scenes[0].File.Length > 400_000);
    }

    [Fact]
    public async Task The_state_is_what_the_layer_in_the_target_reports()
    {
        var changes = 0;
        _overlay.StateChanged += () => Interlocked.Increment(ref changes);
        var publisher = await ShowAsync();
        var revision = publisher.Scenes[0].Revision;

        publisher.Process(Game + 1, Drawing, revision, 10, 10); // another game with the layer
        publisher.Process(Game, Drawing, revision, 2560, 1440);
        await State(new OverlayBackendState(OverlayDelivery.Drawing, OverlayDeliveryPaths.VulkanLayer, null, 2560, 1440));

        publisher.Process(Game, Rejected, revision, 2560, 1440, "unknown widget type");
        await State(new OverlayBackendState(OverlayDelivery.Rejected, OverlayDeliveryPaths.VulkanLayer, "unknown widget type", 2560, 1440));

        publisher.Process(Game, Failed, revision, detail: "no graphics queue");
        await State(new OverlayBackendState(OverlayDelivery.Failed, OverlayDeliveryPaths.VulkanLayer, "no graphics queue"));

        // Hidden before the layer says so, and after the next show not hidden any more: the layer's
        // last word is from before it, and its next one comes with its next present.
        publisher.Process(Game, Drawing, revision, 2560, 1440);
        await Eventually.Until(() => _overlay.State.Delivery == OverlayDelivery.Drawing, "the drawing");
        await _overlay.SetVisibleAsync(false);
        Assert.Equal(OverlayDelivery.Hidden, _overlay.State.Delivery);
        publisher.Process(Game, Hidden, revision, 2560, 1440);
        publisher.Process(Game + 1, Failed, revision);
        await State(new OverlayBackendState(OverlayDelivery.Hidden, OverlayDeliveryPaths.VulkanLayer, null, 2560, 1440));
        await _overlay.SetVisibleAsync(true);
        await State(new OverlayBackendState(OverlayDelivery.Waiting, OverlayDeliveryPaths.VulkanLayer, null, 2560, 1440));
        publisher.Process(Game, Drawing, revision, 2560, 1440);
        await State(new OverlayBackendState(OverlayDelivery.Drawing, OverlayDeliveryPaths.VulkanLayer, null, 2560, 1440));
        Assert.True(changes >= 7);

        Task State(OverlayBackendState expected) => Eventually.Until(() => _overlay.State == expected, expected.ToString());
    }

    [Fact]
    public async Task A_game_without_the_layer_is_told_from_one_that_starts_or_ended()
    {
        var publisher = await ShowAsync();

        // Its layer looks for the daemon once per second: no verdict before that.
        Assert.Equal(OverlayDelivery.Waiting, _overlay.State.Delivery);

        _time.Advance(DaemonOverlayBackend.ArrivalTimeout);
        await _overlay.PublishValuesAsync("{}");
        Assert.Equal(OverlayDelivery.Unreachable, _overlay.State.Delivery);
        Assert.Contains("layer", _overlay.State.Detail);

        publisher.Process(Game, Drawing, 1, 800, 600);
        await Eventually.Until(() => _overlay.State.Delivery == OverlayDelivery.Drawing, "the drawing");

        // The daemon hears of a game's end before the process list does.
        publisher.Gone(Game);
        await Eventually.Until(() => _overlay.State.Delivery == OverlayDelivery.Waiting, "the end");
        _time.Advance(TimeSpan.FromSeconds(30));
        await _overlay.PublishValuesAsync("{}");
        Assert.Equal(OverlayDelivery.Waiting, _overlay.State.Delivery);
    }

    [Fact]
    public async Task Taken_back_it_disconnects_and_comes_back_whole()
    {
        var first = await ShowAsync();

        await _overlay.ApplyAsync(null);
        await Eventually.Until(() => first.ClosedByPeer, "the end of the connection");
        Assert.Equal(OverlayBackendState.Off, _overlay.State);

        await _overlay.ApplyAsync(Template);
        var second = await _daemon.PublisherAsync(1);
        await Eventually.Until(() => second.Target == (Game, true) && second.Scenes.Count == 1, "the second scene");

        Assert.True(second.Scenes[0].Revision > first.Scenes[0].Revision);
        Assert.Empty(second.Values); // the old ones belong to the design before
        Assert.Equal([150u, 1u, 10u, 20u, 1u], second.Options!);
    }

    [Fact]
    public async Task A_restarted_daemon_is_told_everything_again()
    {
        var first = await ShowAsync();
        first.Process(Game, Drawing, 1, 800, 600);
        await Eventually.Until(() => _overlay.State.Delivery == OverlayDelivery.Drawing, "the drawing");

        _daemon.Running = false;
        first.Close();
        await Eventually.Until(() => _overlay.State.Delivery == OverlayDelivery.Waiting, "the loss");
        Assert.False(_overlay.Availability.IsAvailable);
        await Passing(() => _overlay.State.Detail?.Contains("not running") == true, "the reason");

        _daemon.Running = true;
        await Passing(() => _daemon.Publishers.Count == 2, "the second connection");
        var second = await _daemon.PublisherAsync(1);
        await Eventually.Until(() => second.Target == (Game, true), "the target");

        Assert.Equal(first.Scenes[0].Revision, Assert.Single(second.Scenes).Revision);
        Assert.Equal("""{"fps":60}""", second.Values[^1].Json);
        Assert.True(_overlay.Availability.IsAvailable);
    }

    [Theory]
    [InlineData(0u, "older than this service")]
    [InlineData(2u, "newer than this service")]
    public async Task A_daemon_of_another_version_is_the_reason_there_is_no_overlay(uint version, string reason)
    {
        _daemon.Version = version;
        await _overlay.ApplyAsync(Template);
        await Eventually.Until(() => _overlay.State.Detail is not null, "the refusal");

        Assert.Equal(OverlayDelivery.Waiting, _overlay.State.Delivery);
        Assert.Contains(reason, _overlay.State.Detail);
        Assert.False(_overlay.Availability.IsAvailable);
        Assert.Contains(reason, _overlay.Availability.Reason);

        // It is asked again, once per second and no faster, and an updated one is found.
        var asked = _daemon.Publishers.Count;
        await Eventually.Settle();
        Assert.Equal(asked, _daemon.Publishers.Count);

        _daemon.Version = 1;
        await Passing(() => _daemon.Publishers[^1].Greeted, "the updated daemon");
    }

    [Fact]
    public async Task A_daemon_that_does_not_answer_is_given_up_after_a_while()
    {
        _daemon.Answers = false;
        await _overlay.ApplyAsync(Template);
        await Eventually.Until(() => _daemon.Publishers.Count == 1, "the connection");
        await Passing(() => _overlay.State.Detail?.Contains("does not answer") == true, "the timeout");
    }

    [Fact]
    public async Task Too_many_values_are_left_out_and_the_connection_stays()
    {
        var publisher = await ShowAsync();

        await _overlay.PublishValuesAsync("{\"key\":\"" + new string('x', 70_000) + "\"}");
        await _overlay.PublishValuesAsync("""{"fps":62}""");
        await Eventually.Until(() => publisher.Values[^1].Json.Contains("62"), "the next values");

        Assert.Null(publisher.Offence);
        Assert.Single(_daemon.Publishers);
    }

    [Fact]
    public async Task A_damaged_design_leaves_the_one_that_is_shown()
    {
        var publisher = await ShowAsync();

        await Assert.ThrowsAsync<OverlaySceneException>(async () => await _overlay.ApplyAsync("{"));
        await _overlay.PublishValuesAsync("""{"fps":63}""");
        await Eventually.Until(() => publisher.Values[^1].Json.Contains("63"), "the next values");

        Assert.Single(publisher.Scenes);
        Assert.False(publisher.ClosedByPeer);
    }

    [Fact]
    public async Task Disposed_it_lets_go_of_the_daemon()
    {
        var publisher = await ShowAsync();

        await _overlay.DisposeAsync();
        await Eventually.Until(() => publisher.ClosedByPeer, "the end of the connection");
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await _overlay.ApplyAsync(Template));
        await _overlay.SetTargetAsync(1);
    }
}
