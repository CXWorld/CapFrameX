using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>The window above the game, on one that only notes what it is told. The real one is for <see cref="HookFreeWindowTests"/>.</summary>
public sealed class HookFreeRendererTests : IDisposable
{
    private const int Game = 4711;
    private const string Mpo = "Hardware: Independent Flip";
    private const string Composed = "Composed: Flip";

    private readonly FakeTimeProvider _time = new();
    private readonly FakeWindow _window = new() { IsRunning = true };
    private readonly FakeDisplays _displays = new();
    private readonly HookFreeRenderer _renderer;
    private int _ready;

    public HookFreeRendererTests()
    {
        _renderer = new HookFreeRenderer(Game, _ => _window, _displays.Displays, () => _ready++, _time, NullLogger.Instance);
        _window.News();
    }

    public void Dispose() => _renderer.Dispose();

    private static OverlayPicture Picture(
        ulong scene = 1, ulong values = 1, OverlayOptions? options = null, bool frameTimes = true, bool displayTimes = false) =>
        new("{}", scene, new SceneSeries(frameTimes, displayTimes), $"v{values}", values, options ?? new OverlayOptions());

    private double Now => _time.GetTimestamp() / (double)_time.TimestampFrequency;

    private void Present(string? mode = null, double? at = null, double length = 16, double? displayed = 17, int process = Game) => _renderer.OnFrame(new FrameSample
    {
        ProcessId = process, TimeInSeconds = at ?? Now, MsBetweenPresents = length, MsBetweenDisplayChange = displayed, PresentMode = mode, Runtime = "D3D9",
    });

    [Fact]
    public void It_is_told_only_what_changed()
    {
        _renderer.Show(Picture());
        Assert.Equal(["scene 2 v1", "place 1 0 30 30", "size 1 False", "show"], _window.News());

        // A refresh with the same values, as many as there are, costs the game nothing.
        for (var i = 0; i < 10; i++)
        {
            _renderer.Show(Picture());
            _renderer.Refresh(new OverlayOptions());
        }

        Assert.Empty(_window.News());

        _renderer.Show(Picture(values: 2));
        Assert.Equal(["values v2"], _window.News());

        _renderer.Show(Picture(values: 2, options: new OverlayOptions(150, OverlayAnchor.BottomRight, 5, 6)));
        Assert.Equal(["place 1 3 5 6", "size 1.5 False"], _window.News());

        // A scene brings a place and a size of its own, so the wanted ones are set again.
        _renderer.Show(Picture(scene: 2, values: 3, options: new OverlayOptions(150, OverlayAnchor.BottomRight, 5, 6)));
        Assert.Equal(["scene 2 v3", "place 1 3 5 6", "size 1.5 False"], _window.News());
    }

    [Fact]
    public void How_it_hides_follows_the_way_of_most_pictures()
    {
        string Hides()
        {
            _renderer.Show(Picture());
            _window.News();
            _renderer.Hide();
            _renderer.Hide(); // once is enough

            return Assert.Single(_window.News());
        }

        // Nothing is known: a window that stayed could keep the game composed.
        Assert.Equal("hide Cloak", Hides());

        for (var i = 0; i < 60; i++)
        {
            Present(new string(Mpo.AsSpan()));
        }

        // One composed picture among them, the latest of all, does not decide.
        Present(Composed);
        Assert.Equal("hide Transparent", Hides());

        // The second before counts as well: they come in waves.
        _time.Advance(TimeSpan.FromSeconds(1));
        Present(Composed);
        Assert.Equal("hide Transparent", Hides());

        for (var second = 0; second < 2; second++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));

            for (var i = 0; i < 30; i++)
            {
                Present(Composed);
            }
        }

        Assert.Equal("hide Cloak", Hides());

        // Nothing for a while.
        Present(Mpo, Now + 1);
        _time.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal("hide Cloak", Hides());
    }

    [Fact]
    public void The_charts_get_what_they_draw_and_go_on_while_it_is_hidden()
    {
        Present(at: 1);
        _renderer.Show(Picture(frameTimes: false));
        Present(at: 2);
        Assert.Empty(_window.Frames);

        _renderer.Show(Picture(scene: 2));
        Present(at: 3);
        _renderer.Hide();
        Present(at: 4);
        _renderer.Show(Picture(scene: 3, displayTimes: true));
        Present(at: 5);

        // Two of a pair begin together; a picture nobody saw has no time on the display; and what was no frame is none.
        Present(at: 5, length: 0.1, displayed: null);
        Present(at: 6, length: 0, displayed: 0);
        Present(at: 0);
        Present(at: 7, process: Game + 1);

        _renderer.Show(Picture(scene: 4, frameTimes: false, displayTimes: true));
        Present(at: 8);

        Assert.Equal([(3000, 16, 0), (4000, 16, 0), (5000, 16, 17), (5000, 0.1, 0), (8000, 0, 17)], _window.Frames);
    }

    [Fact]
    public void It_goes_with_the_game_to_another_display()
    {
        _renderer.Show(Picture());
        Assert.Null(_renderer.Warning);
        Assert.Equal(1, _displays.PlanesAsked);
        _window.News();

        _renderer.Refresh(new OverlayOptions());
        Assert.Equal(1, _displays.PlanesAsked);

        _displays.OfGame = @"\\.\DISPLAY1";
        _displays.Planes = 1;
        _renderer.Refresh(new OverlayOptions());

        Assert.Equal(["place 0 0 30 30"], _window.News());
        Assert.Contains("no plane of its own", _renderer.Warning);

        _displays.OfGame = @"\\.\DISPLAY2";
        _displays.Planes = 3;
        _displays.OverlayTestMode = 5;
        _renderer.Refresh(new OverlayOptions());
        Assert.Contains("switched off in Windows", _renderer.Warning);

        // A driver that says nothing is no reason to warn.
        _displays.OfGame = @"\\.\DISPLAY3";
        (_displays.Planes, _displays.OverlayTestMode) = (0, null);
        _renderer.Refresh(new OverlayOptions());
        Assert.Null(_renderer.Warning);
    }

    [Fact]
    public void A_display_that_was_chosen_has_it_while_it_is_connected()
    {
        var chosen = new OverlayOptions(Display: @"\\.\DISPLAY1");

        _renderer.Show(Picture());
        _window.News();
        _renderer.Show(Picture(options: chosen));
        Assert.Equal(["place 0 0 30 30"], _window.News());

        // Where the game goes does not matter to it any more.
        _displays.OfGame = @"\\.\DISPLAY3";
        _renderer.Refresh(chosen);
        Assert.Empty(_window.News());

        // Switched off, it leaves the overlay with the game, and gets it back.
        _displays.OfGame = @"\\.\DISPLAY2";
        _displays.Connected.Remove(@"\\.\DISPLAY1");
        _renderer.Refresh(chosen);
        Assert.Equal(["place 1 0 30 30"], _window.News());

        _displays.Connected.Add(@"\\.\DISPLAY1");
        _renderer.Refresh(chosen);
        Assert.Equal(["place 0 0 30 30"], _window.News());
    }

    /// <summary>What spares an OLED screen moves the window, and nothing else.</summary>
    [Fact]
    public void Another_margin_only_moves_it()
    {
        _renderer.Show(Picture());
        _window.News();
        _renderer.Show(Picture(options: new OverlayOptions(MarginX: 31)));

        Assert.Equal(["place 1 0 31 30"], _window.News());
    }

    [Fact]
    public void Until_it_is_there_nothing_is_told_to_it_and_then_it_asks_once()
    {
        _window.IsRunning = false;
        _renderer.Show(Picture());
        _time.Advance(HookFreeRenderer.StartInterval);
        Assert.Equal((0, 0), (_ready, _window.News().Length));

        _window.IsRunning = true;
        _time.Advance(HookFreeRenderer.StartInterval * 10);
        Assert.Equal(1, _ready);

        _renderer.Show(Picture());
        Assert.Contains("show", _window.News());
    }

    [Fact]
    public void The_switch_of_the_extended_log_is_followed_while_it_is_there()
    {
        Assert.False(_window.Verbose);
        _displays.Verbose = true;
        _renderer.Refresh(new OverlayOptions());
        Assert.True(_window.Verbose);
    }

    [Fact]
    public void Nothing_is_allocated_for_a_frame()
    {
        _renderer.Show(Picture(frameTimes: false));
        var frame = new FrameSample { ProcessId = Game, TimeInSeconds = 5, MsBetweenPresents = 16, PresentMode = Mpo };
        _renderer.OnFrame(frame);
        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var i = 0; i < 10_000; i++)
        {
            _renderer.OnFrame(frame with { TimeInSeconds = 5 + (i / 500.0) });
        }

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }
}
