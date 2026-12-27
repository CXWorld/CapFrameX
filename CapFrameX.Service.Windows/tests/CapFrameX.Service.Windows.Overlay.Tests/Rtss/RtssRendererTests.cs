using System.ComponentModel;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Overlay.Rtss;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Windows.Overlay.Tests.Rtss;

/// <summary>When RTSS is started and when not, and what the user hears.</summary>
public sealed class RtssRendererTests : IDisposable
{
    private const int Game = 4711;
    private const string Scene = """{"root":{"type":"panel","children":[{"type":"metric","key":"fps","label":"FPS"},{"type":"chart","series":"displaytimes"}]}}""";

    private readonly FakeRtss _rtss = new();
    private readonly FakeRtssServer _server = new() { Runs = false };
    private readonly FakeTimeProvider _time = new();
    private readonly SemaphoreSlim _changed = new(0);
    private readonly RtssRenderer _renderer;
    private ulong _scene = 1;

    public RtssRendererTests()
    {
        _rtss.Sign(0);
        _renderer = new RtssRenderer(_rtss.Open(), _server.Server, () => _changed.Release(), _time, NullLogger.Instance);
    }

    public void Dispose()
    {
        _renderer.Dispose();
        _rtss.Dispose();
        _changed.Dispose();
    }

    private RtssState Show(int target = Game, string scene = Scene, OverlayOptions? options = null)
    {
        _renderer.Follow(target);
        _renderer.Show(new OverlayPicture(scene, _scene, default, """{"fps":60}""", 1, options ?? new OverlayOptions()));

        return _renderer.State;
    }

    private async Task<RtssState> ShowAfterStartAsync(int target = Game)
    {
        Show(target);
        Assert.True(await _changed.WaitAsync(TimeSpan.FromSeconds(10)), "Nobody said that something changed.");

        return Show(target);
    }

    private void ItRuns()
    {
        _server.Runs = true;
        _rtss.Sign();
    }

    [Fact]
    public void What_the_user_has_behind_the_texts_lies_behind_the_rows_from_the_next_values_on()
    {
        ItRuns();
        Show();
        Assert.DoesNotContain("<B=", _rtss.TextOf(1));

        _server.Display = new RtssDisplay(Background: "80000000");
        Show();
        Assert.Contains("<C=80000000><B=0,0>\b<C>", _rtss.TextOf(1));
    }

    [Theory]
    [InlineData(true, "switched off for this game.")]
    [InlineData(false, "switched off.")]
    public void A_display_that_is_switched_off_in_rtss_is_said_and_the_text_is_there_for_when_it_is_on_again(bool here, string said)
    {
        ItRuns();
        _rtss.AddGame(0, Game, 1920, 1080);
        Assert.Equal(OverlayDelivery.Drawing, Show().Delivery);

        _server.Display = new RtssDisplay(here ? RtssSwitch.OffForTheGame : RtssSwitch.Off);
        _renderer.Refresh();
        Assert.Equal(OverlayDelivery.Unreachable, _renderer.State.Delivery);
        Assert.Contains(said, _renderer.State.Detail);
        Assert.Equal(OverlayDelivery.Unreachable, Show().Delivery);
        Assert.Contains("<L0>", _rtss.TextOf(1));

        _server.Display = default;
        _renderer.Refresh();
        Assert.Equal(OverlayDelivery.Drawing, _renderer.State.Delivery);
    }

    [Fact]
    public async Task It_is_started_where_it_does_not_run_and_shows_the_design_then()
    {
        Assert.Equal((OverlayDelivery.Waiting, "RTSS is starting."), (Show().Delivery, _renderer.State.Detail));
        Assert.True(await _changed.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal([_server.Installed!.Program], _server.Started);

        ItRuns();
        Assert.Equal((OverlayDelivery.Waiting, "RTSS is not in the game yet."), (Show().Delivery, _renderer.State.Detail));
        Assert.Contains("60", _rtss.TextOf(1));

        _rtss.AddGame(0, Game, 1920, 1080);
        Assert.Equal(new RtssState(OverlayDelivery.Drawing, null, new RtssGame(1920, 1080)), Show());
    }

    [Fact]
    public async Task It_is_started_before_there_is_a_game()
    {
        await ShowAfterStartAsync(target: 0);

        Assert.Single(_server.Started);
        ItRuns();
        Assert.Equal(OverlayDelivery.Waiting, Show(target: 0).Delivery);

        // Without a game there is no text: RTSS would show it in every program it is in.
        Assert.Equal(string.Empty, _rtss.Owner(1));
    }

    [Fact]
    public async Task Whoever_closes_it_has_it_closed_until_the_next_game()
    {
        await ShowAfterStartAsync();
        ItRuns();
        Show();
        _server.Runs = false;
        _rtss.Sign(0xDEAD);

        for (var second = 0; second < 30; second++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            Show();
        }

        Assert.Single(_server.Started);
        Assert.Equal(OverlayDelivery.Unreachable, _renderer.State.Delivery);
        Assert.Contains("RTSS is not running. Start it", _renderer.State.Detail);

        await ShowAfterStartAsync(Game + 1);
        Assert.Equal(2, _server.Started.Count);
    }

    [Fact]
    public void One_that_is_not_there_or_too_old_is_said_to_be()
    {
        _server.Installed = null;
        Assert.Equal(OverlayDelivery.Failed, Show().Delivery);
        Assert.Contains("not installed", _renderer.State.Detail);

        _server.Installed = new RtssInstallation(@"C:\RTSS.exe", new Version(7, 3, 3));
        Assert.Equal(OverlayDelivery.Failed, Show().Delivery);
        Assert.Equal("RTSS 7.3.3 is too old for CapFrameX, which needs version 7.3.4 or later.", _renderer.State.Detail);
        Assert.Empty(_server.Started);
    }

    [Fact]
    public async Task One_that_somebody_else_could_have_put_there_is_not_started()
    {
        _server.Other = "somebody can change 'C:\\RTSS'";

        var state = await ShowAfterStartAsync();

        Assert.Empty(_server.Started);
        Assert.Equal(OverlayDelivery.Failed, state.Delivery);
        Assert.Contains("Start it yourself", state.Detail);
        Assert.Contains(_server.Other, state.Detail);

        // The user did.
        ItRuns();
        Assert.Equal(OverlayDelivery.Waiting, Show().Delivery);
    }

    [Fact]
    public async Task One_that_cannot_be_started_says_why()
    {
        _server.Fails = new Win32Exception(740);

        Assert.Contains("could not be started", (await ShowAfterStartAsync()).Detail);
    }

    [Theory]
    [InlineData("Other", true, false)]
    [InlineData("Other", false, true)]
    [InlineData("DXGI", true, true)]
    public async Task A_game_with_vulkan_holds_the_start_back(string runtime, bool hasVulkan, bool starts)
    {
        _server.HasVulkan = hasVulkan;
        _renderer.Follow(Game);
        _renderer.OnFrame(new FrameSample { ProcessId = Game, Runtime = runtime, MsBetweenPresents = 10 });

        Show();

        if (starts)
        {
            Assert.True(await _changed.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Single(_server.Started);
            return;
        }

        Assert.Equal(OverlayDelivery.Unreachable, _renderer.State.Delivery);
        Assert.Contains("Vulkan", _renderer.State.Detail);
        Assert.Empty(_server.Started);

        // It has ended.
        await ShowAfterStartAsync(target: 0);
        Assert.Single(_server.Started);
    }

    [Fact]
    public void What_a_game_draws_with_is_waited_for()
    {
        _server.HasVulkan = true;

        Assert.Equal((OverlayDelivery.Waiting, "RTSS is not running."), (Show().Delivery, _renderer.State.Detail));

        _time.Advance(RtssRenderer.Patience);
        Assert.Equal(OverlayDelivery.Unreachable, Show().Delivery);
        Assert.Empty(_server.Started);
    }

    [Fact]
    public void One_that_is_not_in_the_game_is_said_to_be_after_a_while()
    {
        ItRuns();
        Assert.Equal(OverlayDelivery.Waiting, Show().Delivery);

        _time.Advance(RtssRenderer.Patience);

        Assert.Equal(OverlayDelivery.Unreachable, Show().Delivery);
        Assert.Contains("not in this game", _renderer.State.Detail);
    }

    [Fact]
    public void Where_others_have_every_place_that_is_said()
    {
        ItRuns();
        _rtss.TakeAll();

        Assert.Equal(OverlayDelivery.Failed, Show().Delivery);
        Assert.Contains("no place left", _renderer.State.Detail);
    }

    [Fact]
    public async Task A_memory_that_outlived_rtss_is_found_out()
    {
        ItRuns();
        Show();
        _server.Runs = false;

        Show();
        Assert.Empty(_server.Started);

        _time.Advance(RtssRenderer.Belief);
        Assert.Equal(OverlayDelivery.Unreachable, Show().Delivery);
        await ShowAfterStartAsync(Game + 1);
        Assert.Single(_server.Started);
    }

    [Fact]
    public void Only_the_games_own_frames_are_in_its_chart()
    {
        ItRuns();
        _renderer.Follow(Game);
        _renderer.OnFrame(new FrameSample { ProcessId = Game, MsBetweenDisplayChange = 8 });
        _renderer.OnFrame(new FrameSample { ProcessId = Game + 1, MsBetweenDisplayChange = 99 });
        _renderer.OnFrame(new FrameSample { ProcessId = Game });
        _renderer.OnFrame(new FrameSample { ProcessId = Game, MsBetweenDisplayChange = 9 });

        Show();
        Assert.Equal(2, BitConverter.ToInt32(_rtss.ObjectsOf(1, 36), 32));

        for (var frame = 0; frame < 1000; frame++)
        {
            _renderer.OnFrame(new FrameSample { ProcessId = Game, MsBetweenDisplayChange = 9 });
        }

        Show();
        Assert.Equal(RtssText.ChartSamples, BitConverter.ToInt32(_rtss.ObjectsOf(1, 36), 32));

        // Another game begins with none.
        Show(Game + 1);
        Assert.DoesNotContain("OBJ", _rtss.TextOf(1));
    }

    [Fact]
    public void A_changed_design_is_read_again_and_one_that_is_none_is_refused()
    {
        ItRuns();
        Show();
        _scene++;
        Show(scene: """{"root":{"type":"metric","key":"fps","label":"other"}}""");
        Assert.Contains("other", _rtss.TextOf(1));

        _scene++;
        Assert.Equal(OverlayDelivery.Rejected, Show(scene: "{}").Delivery);
        Assert.Equal(string.Empty, _rtss.Owner(1));
    }

    [Fact]
    public void What_is_installed_on_this_pc_can_be_asked_for()
    {
        // Whatever the answer is; nothing is started.
        var found = RtssInstallation.Find();

        Assert.True(found is null || Path.IsPathFullyQualified(found.Program));
    }
}
