using System.Diagnostics;
using System.Text.Json;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>
/// The overlay in a real Vulkan program: vkcube with the layer that ships with the service. Only on request
/// (<c>CAPFRAMEX_VKCUBE=1</c>), because it opens a window and needs a GPU. It needs no administrator rights: layer and backend
/// meet under the native side's test names. Of the PC nothing is changed; the Vulkan loader is told of the layer by the
/// environment of the one process, and takes it before one that is registered.
/// </summary>
/// <remarks>
/// <c>CAPFRAMEX_VKCUBE_SCREENSHOTS</c> names a folder for pictures of the frames 300, 600, 900 and so on, which the Vulkan SDK's
/// screenshot layer takes below ours; they show what the game shows.
/// </remarks>
[Collection(NativeTestNames.Collection)]
public sealed class VkcubeTests
{
    private const string Program = @"source\CapFrameX.Overlay\3d-test-app\vkcube.exe";

    [VkcubeFact]
    public async Task A_shipped_design_is_drawn_hidden_and_shown_again()
    {
        var repository = Repository();
        using var game = Start(repository);

        try
        {
            await using var backend = new WindowsOverlayBackend(
                OverlayChannelNames.NativeTest,
                () => new InGameRenderer(
                    OverlayChannelNames.NativeTest.Visibility, null, new LateEntry(DateTime.UtcNow, DateTime.UtcNow),
                    VulkanLayerSighting.Of, LayerRegistration.FindProblem, TimeProvider.System),
                (_, _) => throw new InvalidOperationException("no window was to stand in"),
                new OverlayTargetPolicy(),
                legacyRuns: () => false);

            // "Other" is what PresentMon calls a Vulkan game whose driver does without DXGI.
            await using var presents = new PresentedFrames(() => game.Id, "Other", "Composed: Flip", backend.OnFrame);

            var aqualine = Read(repository, "AQUALINE-GeForce-RTX");
            var strip = Read(repository, "Performance-Strip");

            await backend.SetOptionsAsync(new OverlayOptions(100, OverlayAnchor.TopRight, 20, 20));
            await backend.ApplyAsync(aqualine.TemplateJson);
            await backend.PublishValuesAsync(Values(aqualine, 0));
            await backend.SetTargetAsync(game.Id);
            await backend.SetVisibleAsync(true);

            var drawing = await Reaches(backend, aqualine, OverlayDelivery.Drawing);

            Assert.Equal("vulkanLayer", drawing.Path);
            Assert.True(drawing.Width > 0 && drawing.Height > 0);

            // Long enough for the layer to take the overlay away if the refreshes did not keep it alive.
            await RefreshFor(backend, aqualine, TimeSpan.FromSeconds(6));
            Assert.Equal(OverlayDelivery.Drawing, backend.State.Delivery);

            await backend.SetVisibleAsync(false);
            Assert.Equal(OverlayDelivery.Hidden, backend.State.Delivery);
            await Task.Delay(TimeSpan.FromSeconds(3));

            await backend.PublishValuesAsync(Values(aqualine, 7));
            await backend.SetVisibleAsync(true);
            await Reaches(backend, aqualine, OverlayDelivery.Drawing);
            await RefreshFor(backend, aqualine, TimeSpan.FromSeconds(3));

            // Another design, across the whole width, at another edge.
            await backend.ApplyAsync(strip.TemplateJson);
            await RefreshFor(backend, strip, TimeSpan.FromSeconds(6));
            Assert.Equal(OverlayDelivery.Drawing, backend.State.Delivery);

            await backend.ApplyAsync(null);
            Assert.Equal(OverlayBackendState.Off, backend.State);
            Assert.False(game.HasExited);
            await Task.Delay(TimeSpan.FromSeconds(3));
            Assert.False(game.HasExited);
        }
        finally
        {
            game.Kill();
            await game.WaitForExitAsync();
        }
    }

    /// <summary>
    /// A chart of display times, in the game from PresentMon's frames. Needs a layer from OSD 43e20bb on, whose ring has a test
    /// name: <c>CAPFRAMEX_VKCUBE_LAYER</c> names its folder where the one of the service is older.
    /// </summary>
    [VkcubeFact]
    public async Task A_chart_shows_when_pictures_reached_the_display()
    {
        using var game = Start(Repository());

        try
        {
            await using var backend = new WindowsOverlayBackend(
                OverlayChannelNames.NativeTest,
                () => new InGameRenderer(
                    OverlayChannelNames.NativeTest.Visibility, null, new LateEntry(DateTime.UtcNow, DateTime.UtcNow),
                    VulkanLayerSighting.Of, LayerRegistration.FindProblem, TimeProvider.System),
                (_, _) => throw new InvalidOperationException("no window was to stand in"),
                new OverlayTargetPolicy(),
                legacyRuns: () => false);
            await using var presents = new PresentedFrames(() => game.Id, "Other", "Composed: Flip", backend.OnFrame);

            async Task Refresh(int seconds)
            {
                for (var i = 0; i < seconds; i++)
                {
                    await backend.PublishValuesAsync($$"""{"refresh":{{i}}}""");
                    await Task.Delay(TimeSpan.FromSeconds(1));
                }

                await backend.PublishValuesAsync("{}");
            }

            async Task<double> Drawn()
            {
                await Task.Delay(400);
                game.Refresh();

                return DisplayTimeDesign.Drawn(WindowPicture.Of(game.MainWindowHandle));
            }

            // vkcube's window is 500 pixels wide.
            await backend.SetOptionsAsync(new OverlayOptions(50, OverlayAnchor.TopLeft, 10, 10));
            await backend.ApplyAsync(DisplayTimeDesign.Json);
            await backend.PublishValuesAsync("{}");
            await backend.SetTargetAsync(game.Id);
            await backend.SetVisibleAsync(true);
            await Refresh(8);
            Assert.Equal(OverlayDelivery.Drawing, backend.State.Delivery);
            var shown = await Drawn();

            await backend.SetVisibleAsync(false);
            await Task.Delay(TimeSpan.FromSeconds(3));
            Assert.Equal(0, await Drawn());

            await backend.PublishValuesAsync("{}");
            await backend.SetVisibleAsync(true);
            await Refresh(1);
            var again = await Drawn();

            Assert.True(shown > 0.2 && again > 0.6, $"the display times take {shown:0.00} of the width, and {again:0.00} after they were hidden");
        }
        finally
        {
            game.Kill();
            await game.WaitForExitAsync();
        }
    }

    /// <summary>The window that was chosen, above a program that has the layer: the screen shows the overlay once, and not in the game.</summary>
    [VkcubeFact]
    public async Task A_window_that_was_chosen_stands_above_it_and_the_layer_keeps_still()
    {
        using var game = Start(Repository());

        try
        {
            await using var backend = new WindowsOverlayBackend(
                OverlayChannelNames.NativeTest,
                () => throw new InvalidOperationException("nothing is to be in the game"),
                (processId, ready) => new HookFreeRenderer(
                    processId, said => new OsdWindow(said), HookFreeRenderer.Displays.OfThisPc(), ready, TimeProvider.System, NullLogger.Instance),
                new OverlayTargetPolicy(),
                legacyRuns: () => false);
            await using var presents = new PresentedFrames(() => game.Id, "Other", "Composed: Flip", backend.OnFrame);
            await Task.Delay(1500);
            game.Refresh();

            var (x, y) = WindowPicture.Corner(game.MainWindowHandle);
            await backend.SetOptionsAsync(new OverlayOptions(50, OverlayAnchor.TopLeft, x + 10, y + 10, Way: OverlayWay.HookFree));
            await backend.ApplyAsync(DisplayTimeDesign.Json);
            await backend.PublishValuesAsync("{}");
            await backend.SetTargetAsync(game.Id);
            await backend.SetVisibleAsync(true);

            for (var i = 0; i < 6; i++)
            {
                await backend.PublishValuesAsync($$"""{"refresh":{{i}}}""");
                await Task.Delay(1000);
            }

            Assert.True(backend.State is { Delivery: OverlayDelivery.Drawing, Path: "hookFree" }, backend.State.ToString());
            Assert.InRange(DisplayTimeDesign.Drawn(WindowPicture.OnScreen(game.MainWindowHandle, 460, 300)), 0.2, 1);
            Assert.Equal(0, DisplayTimeDesign.Drawn(WindowPicture.Of(game.MainWindowHandle)));
        }
        finally
        {
            game.Kill();
            await game.WaitForExitAsync();
        }
    }

    [VkcubeFact]
    public async Task A_program_without_the_layer_is_told_apart()
    {
        using var game = Start(Repository(), withLayer: false);

        try
        {
            using var renderer = new InGameRenderer(
                @"Local\CfxOverlayTest_" + Guid.NewGuid().ToString("N"), null, new LateEntry(DateTime.UtcNow, DateTime.UtcNow),
                VulkanLayerSighting.Of, () => null, TimeProvider.System);
            await using var presents = new PresentedFrames(() => game.Id, "Other", "Composed: Flip", frame => renderer.OnFrame(frame));

            renderer.SetTarget(game.Id);
            renderer.SetVisible(true);
            await Task.Delay(InGameRenderer.ArrivalTimeout + TimeSpan.FromSeconds(1));
            renderer.Refresh();

            Assert.Equal(EHookOverlayStatus.Blocked, renderer.Status.State);
        }
        finally
        {
            game.Kill();
            await game.WaitForExitAsync();
        }
    }

    private static Process Start(string repository, bool withLayer = true)
    {
        var start = new ProcessStartInfo(Path.Combine(repository, Program)) { UseShellExecute = false };

        start.Environment["CFX_HOOK_TEST_LOCAL_DESIGN"] = "1";
        start.Environment["CFX_HOOK_TEST_LOCAL_METRICS"] = "1";

        if (withLayer)
        {
            start.Environment["VK_ADD_IMPLICIT_LAYER_PATH"] = 
                Environment.GetEnvironmentVariable("CAPFRAMEX_VKCUBE_LAYER") is { Length: > 0 } layer ? layer : Path.Combine(AppContext.BaseDirectory, "vulkan");
        }
        else
        {
            start.Environment["DISABLE_CAPFRAMEX_VULKAN_LAYER"] = "1";
        }

        if (Environment.GetEnvironmentVariable("CAPFRAMEX_VKCUBE_SCREENSHOTS") is { Length: > 0 } folder && withLayer)
        {
            start.Environment["VK_INSTANCE_LAYERS"] = "VK_LAYER_LUNARG_screenshot";
            start.Environment["VK_SCREENSHOT_FRAMES"] = "300-0-300";
            start.Environment["VK_SCREENSHOT_DIR"] = folder;
        }

        return Process.Start(start)!;
    }

    private static OverlayDesign Read(string repository, string name) =>
        OverlayDesign.Parse(name, File.ReadAllText(Path.Combine(repository, "CapFrameX.Service.Shared", "overlay-designs", name + ".json")));

    /// <summary>A number per key that moves with every refresh, and a text for the names.</summary>
    private static string Values(OverlayDesign design, int refresh) => JsonSerializer.Serialize(design.Keys.ToDictionary(
        key => key,
        key => key.Contains("Name", StringComparison.Ordinal) ? (object)"Test model" : 40 + (Math.Abs(key.Sum(c => c)) % 40) + refresh));

    private static async Task<OverlayBackendState> Reaches(WindowsOverlayBackend backend, OverlayDesign design, OverlayDelivery delivery)
    {
        // Longer than it ever takes, since Windows holds a program up at times (Host.StandsStill).
        for (var i = 0; i < 30 && backend.State.Delivery != delivery; i++)
        {
            await backend.PublishValuesAsync(Values(design, i));
            await Task.Delay(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(delivery, backend.State.Delivery);

        return backend.State;
    }

    private static async Task RefreshFor(WindowsOverlayBackend backend, OverlayDesign design, TimeSpan time)
    {
        for (var i = 0; i < time.TotalSeconds; i++)
        {
            await backend.PublishValuesAsync(Values(design, i));
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
    }

    private static string Repository()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, Program)))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("The tests do not run from the repository.");
    }
}

/// <summary>A test that opens a window of vkcube, left out unless it is asked for.</summary>
internal sealed class VkcubeFactAttribute : FactAttribute
{
    public VkcubeFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("CAPFRAMEX_VKCUBE") != "1")
        {
            Skip = "Opens vkcube; set CAPFRAMEX_VKCUBE=1 to run it.";
        }
    }
}
