using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>
/// The window above a program of our own, as the screen shows both. Only on request, like <see cref="HookHostTests"/>, whose
/// programs it uses. Nothing is injected, and no administrator rights are needed: the way through Direct3D 9 is the one of the
/// service, except that the test makes up PresentMon's frames.
/// </summary>
/// <remarks><c>CAPFRAMEX_HOOK_PICTURES</c> names a folder for the pictures and the log.</remarks>
[Collection(NativeTestNames.Collection)]
public sealed class HookFreeWindowTests
{
    /// <summary>The display the program is on, which the window finds by itself.</summary>
    [HookHostTheory]
    [InlineData("build", "d3d9", "D3D9")]
    [InlineData("build-x86", "d3d9", "D3D9")]
    [InlineData("build", "d3d11", "DXGI")]
    public async Task It_stands_above_a_program_hides_and_goes(string build, string api, string runtime)
    {
        using var log = new Log();
        using var game = new Host(build, api, runtime: runtime);
        await using var backend = Backend(log);

        game.Tell(backend.OnFrame);

        // For a game with Direct3D 9 it stands in by itself. For any other it has to be chosen.
        var way = runtime == "D3D9" ? OverlayWay.InGame : OverlayWay.HookFree;
        var (x, y) = WindowPicture.Corner(game.Window);
        await backend.SetOptionsAsync(new OverlayOptions(100, OverlayAnchor.TopLeft, x + 40, y + 40, Way: way));
        await backend.ApplyAsync(DisplayTimeDesign.Json);
        await backend.PublishValuesAsync("{}");
        await backend.SetTargetAsync(game.Id);
        await backend.SetVisibleAsync(true);
        await Refresh(backend, 7);

        Assert.True(backend.State is { Delivery: OverlayDelivery.Drawing, Path: "hookFree" }, backend.State.ToString());

        // 900 x 300 pixels of a design at 100 %, whatever the scaling of the display is.
        var shown = Picture(game, "11 above");
        Assert.InRange(Width(shown), 860, 905);
        Assert.InRange(shown.Across(255, 0, 255) * shown.Width, 300, 905);

        await backend.SetVisibleAsync(false);
        await Task.Delay(2500);
        Assert.Equal(0, Width(Picture(game, "12 above hidden")));

        await backend.PublishValuesAsync("{}");
        await backend.SetVisibleAsync(true);
        await Task.Delay(700);

        // It is there at once, and its chart is where the game is.
        var again = Picture(game, "13 above again");
        Assert.InRange(Width(again), 860, 905);
        Assert.InRange(again.Across(255, 0, 255) * again.Width, 700, 905);

        await backend.ApplyAsync(null);
        await Task.Delay(400);
        Assert.Equal(0, Width(Picture(game, "14 above ended")));
        await game.Ends();
        log.Save(game.Name);
    }

    /// <summary>
    /// The window goes to its place on the thread that draws, a moment after the service named it (OSD <c>d921fcd</c>). Whoever
    /// names one meets a window that draws, one that is hidden, and one that is just building a new design.
    /// </summary>
    [HookHostFact]
    public async Task It_goes_where_it_is_put_also_hidden_and_with_every_new_design()
    {
        using var log = new Log();
        using var game = new Host("build", "d3d11", runtime: "DXGI");
        await using var backend = Backend(log);
        game.Tell(backend.OnFrame);
        var (x, y) = WindowPicture.Corner(game.Window);
        ValueTask Put(int left, int top) =>
            backend.SetOptionsAsync(new OverlayOptions(100, OverlayAnchor.TopLeft, x + left, y + top, Way: OverlayWay.HookFree));
        void StandsAt(int left, int top, int width, string name)
        {
            var ground = Picture(game, name).Ground(0x10, 0x10, 0x10);
            Assert.True(ground is not null, $"{name}: there is no overlay");
            Assert.InRange(ground.Value.Left, left - 2, left + 3);
            Assert.InRange(ground.Value.Top, top - 2, top + 3);
            Assert.InRange(ground.Value.Right - ground.Value.Left, width - 6, width + 2);
        }

        await Put(40, 40);
        await backend.ApplyAsync(DisplayTimeDesign.Json);
        await backend.PublishValuesAsync("{}");
        await backend.SetTargetAsync(game.Id);
        await backend.SetVisibleAsync(true);
        await Refresh(backend, 4);
        StandsAt(40, 40, 900, "21 put");

        foreach (var (left, top) in new[] { (41, 40), (150, 40), (150, 110), (60, 90) })
        {
            await Put(left, top);
            await Task.Delay(400);
            StandsAt(left, top, 900, $"22 moved to {left} {top}");
        }

        await backend.SetVisibleAsync(false);
        await Put(100, 60);
        await Task.Delay(2500);
        Assert.Null(Picture(game, "23 hidden").Ground(0x10, 0x10, 0x10));
        await backend.SetVisibleAsync(true);
        await Task.Delay(700);
        StandsAt(100, 60, 900, "24 shown at the new place");

        // A narrower design and the first one in turn, each with a place of its own, faster than the window draws.
        var narrow = DisplayTimeDesign.Json.Replace("\"width\": 900", "\"width\": 600", StringComparison.Ordinal);

        for (var i = 0; i < 60; i++)
        {
            await backend.ApplyAsync(i % 2 == 0 ? narrow : DisplayTimeDesign.Json);
            await backend.PublishValuesAsync("{}");
            await Put(40 + (i % 7), 40 + (i % 5));
            await Task.Delay(i % 3 * 15);
        }

        await backend.ApplyAsync(narrow);
        await backend.PublishValuesAsync("{}");
        await Put(130, 70);
        await Refresh(backend, 2);
        StandsAt(130, 70, 600, "25 after sixty designs");
        Assert.True(backend.State is { Delivery: OverlayDelivery.Drawing, Path: "hookFree" }, backend.State.ToString());

        await backend.ApplyAsync(null);
        await game.Ends();
        log.Save(game.Name + " places");
    }

    /// <summary>The width of the chart's dark ground, in pixels.</summary>
    private static double Width(WindowPicture picture) => picture.Across(0x10, 0x10, 0x10, within: 6) * picture.Width;

    private static WindowPicture Picture(Host game, string name)
    {
        var picture = WindowPicture.OnScreen(game.Window, 1100, 440);
        game.Save(picture, name);

        return picture;
    }

    private static async Task Refresh(WindowsOverlayBackend backend, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            await backend.PublishValuesAsync($$"""{"refresh":{{i}}}""");
            await Task.Delay(1000);
        }
    }

    private static WindowsOverlayBackend Backend(ILogger log) => new(
        OverlayChannelNames.NativeTest,
        () => new InGameRenderer(
            OverlayChannelNames.NativeTest.Visibility, null, new LateEntry(DateTime.UtcNow, DateTime.UtcNow), VulkanLayerSighting.Of, () => null, TimeProvider.System),
        (processId, ready) => new HookFreeRenderer(
            processId, said => new OsdWindow(said), HookFreeRenderer.Displays.OfThisPc() with { Verbose = () => true }, ready, TimeProvider.System, log),
        new OverlayTargetPolicy(),
        legacyRuns: () => false);

    private sealed class Log : ILogger, IDisposable
    {
        private readonly List<string> _lines = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        void ILogger.Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_lines)
            {
                _lines.Add($"{DateTime.Now:HH:mm:ss.fff} {formatter(state, exception)}");
            }
        }

        public void Save(string name)
        {
            if (Environment.GetEnvironmentVariable("CAPFRAMEX_HOOK_PICTURES") is { Length: > 0 } folder)
            {
                lock (_lines)
                {
                    File.WriteAllLines(Path.Combine(folder, name + ".log"), _lines);
                }
            }
        }

        public void Dispose() => _lines.Clear();
    }
}
