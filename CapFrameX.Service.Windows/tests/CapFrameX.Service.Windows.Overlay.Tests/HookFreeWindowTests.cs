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
        WindowPicture.KnowScaledDisplays();
        using var log = new Log();
        using var game = new Host(build, api, runtime: runtime);
        await using var backend = Backend(log);

        game.Tell(backend.OnFrame);

        // For a game with Direct3D 9 it stands in by itself. For any other it has to be chosen.
        if (runtime != "D3D9")
        {
            backend.Choose(OverlayWay.HookFree);
        }

        var (x, y) = WindowPicture.Corner(game.Window);
        await backend.SetOptionsAsync(new OverlayOptions(100, OverlayAnchor.TopLeft, x + 40, y + 40));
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

    /// <summary>The width of the chart's dark ground, in pixels.</summary>
    private static double Width(WindowPicture picture) => picture.Across(0x10, 0x10, 0x10, within: 6) * picture.Width;

    private static WindowPicture Picture(Host game, string name)
    {
        var picture = WindowPicture.OnScreen(game.Window).Part(1100, 440);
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
        (processId, display, ready) => new HookFreeRenderer(
            processId, display, said => new OsdWindow(said), HookFreeRenderer.Displays.OfThisPc() with { Verbose = () => true }, ready, TimeProvider.System, log),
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
