using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>
/// The hook in a Direct3D program of our own, brought there by the backend as into a game. Only on request, because it opens
/// windows and needs a GPU: <c>CAPFRAMEX_HOOK_HOSTS</c> names the folder <c>hook_poc</c> of a CapFrameX.OSD checkout, whose
/// <c>build</c> and <c>build-x86</c> have <c>cfx_present_host.exe</c>. It needs no administrator rights, since hook and
/// backend meet under the native side's test names. Nothing is injected into any other program.
/// </summary>
/// <remarks>
/// The hook is the one that ships with the service. <c>CFX_HOOK_DLL</c> and <c>CFX_HOOK_DLL_X86</c> name another build of it, and
/// <c>CAPFRAMEX_HOOK_PICTURES</c> a folder for pictures of the windows.
/// </remarks>
[Collection(NativeTestNames.Collection)]
public sealed class HookHostTests : IClassFixture<HookHostTests.HookCopies>
{
    private const string Aqualine = "AQUALINE-GeForce-RTX";
    private const string Strip = "Performance-Strip";

    private static readonly OverlayOptions Place = new(100, OverlayAnchor.TopRight, 20, 20);

    [HookHostTheory]
    [InlineData("build", "d3d11")]
    [InlineData("build", "d3d12")]
    [InlineData("build-x86", "d3d11")]
    [InlineData("build-x86", "d3d12")]
    public async Task A_design_is_drawn_and_goes_from_hand_to_hand(string build, string api)
    {
        using var game = new Host(build, api);
        var legacy = false;
        await using var backend = Backend(game, () => legacy);

        await Show(backend, Aqualine, game);
        Assert.Equal((OverlayDeliveryPathsHook, 1280, 720), (backend.State.Path, backend.State.Width, backend.State.Height));
        Assert.True((await game.Picture("1 shown")).Drawn(0.70, 0.05, 0.98, 0.6) > 0.8);

        // Longer than an overlay lives without fresh values.
        await Refresh(backend, Aqualine, seconds: 4);
        Assert.Equal(OverlayDelivery.Drawing, backend.State.Delivery);

        await backend.SetVisibleAsync(false);
        Assert.Equal(OverlayDelivery.Hidden, backend.State.Delivery);
        Assert.Equal(0, (await game.Picture("2 hidden")).Drawn(0, 0, 1, 1), 3);

        await Show(backend, Strip, game);
        ShowsTheStrip(await game.Picture("3 another design"));

        // The design ends, and with it everything 1.9's manager set up. The next one makes it anew, beside the hook in the game.
        await backend.ApplyAsync(null);
        Assert.Equal(0, (await game.Picture("4 ended")).Drawn(0, 0, 1, 1), 3);
        await Show(backend, Aqualine, game);

        // CapFrameX 1.x starts: the same manager in another program, by the same names. It draws with the hook that is there.
        legacy = true;
        await Eventually.True(() => backend.State.Delivery == OverlayDelivery.Waiting, "the overlay was not left to 1.x");

        await using (var other = Backend(game, () => false))
        {
            await Show(other, Strip, game);
            ShowsTheStrip(await game.Picture("5 left to 1.x"));
            Assert.Equal(OverlayDelivery.Waiting, backend.State.Delivery);
        }

        // And ends.
        legacy = false;
        await Reaches(backend, Aqualine, OverlayDelivery.Drawing, game);
        Assert.True((await game.Picture("6 back")).Drawn(0.70, 0.05, 0.98, 0.6) > 0.8);

        await game.Ends();
    }

    /// <summary>The way is a setting that holds at once: out of the program into a window above it, and back with the hook that is still there.</summary>
    [HookHostTheory]
    [InlineData("build", "d3d11")]
    [InlineData("build-x86", "d3d12")]
    public async Task The_way_is_changed_while_the_program_runs(string build, string api)
    {
        using var game = new Host(build, api);
        await using var backend = Backend(game, () => false, window: (processId, ready) => new HookFreeRenderer(
            processId, said => new OsdWindow(said), HookFreeRenderer.Displays.OfThisPc(), ready, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance));

        await Show(backend, DisplayTimeDesign.Json, game);
        Assert.Equal(OverlayDeliveryPathsHook, backend.State.Path);
        Assert.True(Ground(await game.Picture("15 in the game")) > 0.6);

        var (x, y) = WindowPicture.Corner(game.Window);
        await backend.SetOptionsAsync(new OverlayOptions(100, OverlayAnchor.TopLeft, x + 40, y + 40, Way: OverlayWay.HookFree));
        await Reaches(backend, DisplayTimeDesign.Json, OverlayDelivery.Drawing, game);
        await Refresh(backend, DisplayTimeDesign.Json, seconds: 2);
        Assert.Equal(Contracts.Overlay.OverlayDeliveryPaths.HookFree, backend.State.Path);
        Assert.Equal(0, Ground(await game.Picture("16 no more in the game")));

        var screen = WindowPicture.OnScreen(game.Window, 1100, 440);
        game.Save(screen, "17 above it");
        Assert.InRange(Ground(screen) * screen.Width, 860, 905);

        await backend.SetOptionsAsync(Place);
        await Reaches(backend, DisplayTimeDesign.Json, OverlayDelivery.Drawing, game);
        await Refresh(backend, DisplayTimeDesign.Json, seconds: 2);
        Assert.Equal(OverlayDeliveryPathsHook, backend.State.Path);
        Assert.Equal(1, game.Hooks);
        Assert.True(Ground(await game.Picture("18 in the game again")) > 0.6);
        await game.Ends();
    }

    /// <summary>
    /// The strip with its wide chart, and in it the grid. The grid was missing at times with Direct3D 12, in 3 of 8 pictures, with the
    /// hooks from before OSD b28b50f: the picture had its place and its pixels, and nothing but the edges of the chart in it.
    /// </summary>
    private static void ShowsTheStrip(WindowPicture picture)
    {
        Assert.True(picture.Drawn(0.05, 0.8, 0.95, 0.97) > 0.5);
        Assert.InRange(picture.LinesAcross(), 2 + 3, 20);
    }

    private static double Ground(WindowPicture picture) => picture.Across(0x10, 0x10, 0x10, within: 6);

    /// <summary>
    /// A chart of display times, in the game from PresentMon's frames. Needs hooks from OSD 43e20bb on, whose ring has a test name.
    /// </summary>
    [HookHostTheory]
    [InlineData("build", "d3d11")]
    [InlineData("build", "d3d12")]
    [InlineData("build-x86", "d3d11")]
    [InlineData("build-x86", "d3d12")]
    public async Task A_chart_shows_when_pictures_reached_the_display(string build, string api)
    {
        using var game = new Host(build, api);
        await using var backend = Backend(game, () => false);

        await Show(backend, DisplayTimeDesign.Json, game);

        // The delay the frames are played back with, and then some of them.
        await Refresh(backend, "{}", seconds: 6);
        var shown = DisplayTimeDesign.Drawn(await game.Picture("8 display times"));

        await backend.SetVisibleAsync(false);
        await Task.Delay(3000);
        Assert.Equal(0, DisplayTimeDesign.Drawn(await game.Picture("9 display times hidden")));

        // It goes on where the game is, with what came meanwhile.
        await backend.PublishValuesAsync("{}");
        await backend.SetVisibleAsync(true);
        await Reaches(backend, "{}", OverlayDelivery.Drawing, game);
        var again = DisplayTimeDesign.Drawn(await game.Picture("10 display times again"));

        Assert.True(shown > 0.2 && again > 0.6, $"the display times take {shown:0.00} of the width, and {again:0.00} after they were hidden");
        await game.Ends();
    }

    /// <summary>
    /// The hook of a 1.x with another build of it in the game. A second one must not hook a second time, and the first serves
    /// both, since they speak the same language.
    /// </summary>
    [HookHostFact]
    public async Task The_hook_another_build_left_in_a_game_goes_on()
    {
        using var game = new Host("build", "d3d11");
        var original = Environment.GetEnvironmentVariable("CFX_HOOK_DLL");
        var folder = Directory.CreateTempSubdirectory("CfxOverlayTest_");
        var another = Path.Combine(folder.FullName, "cfx_osd_hook.dll");
        File.Copy(original ?? Path.Combine(AppContext.BaseDirectory, "hook", "cfx_osd_hook.dll"), another);
        await File.AppendAllBytesAsync(another, new byte[16]); // another file, so another copy in the game

        try
        {
            Environment.SetEnvironmentVariable("CFX_HOOK_DLL", another);

            await using (var before = Backend(game, () => false))
            {
                await Show(before, Aqualine, game);
            }

            Environment.SetEnvironmentVariable("CFX_HOOK_DLL", original);

            await using var backend = Backend(game, () => false);
            await Show(backend, Strip, game);
            ShowsTheStrip(await game.Picture("7 two builds"));
            Assert.Equal(2, game.Hooks);
            await game.Ends();
        }
        finally
        {
            Environment.SetEnvironmentVariable("CFX_HOOK_DLL", original);
            game.Dispose();
            folder.Delete(recursive: true);
        }
    }

    /// <summary>
    /// A hook draws only while the program it takes for its CapFrameX runs. Without the shortcut of the test names it finds none
    /// here, as one of 1.x finds none in the service, and the user is told what to do.
    /// </summary>
    [HookHostFact]
    public async Task A_hook_that_knows_no_such_capframex_is_named()
    {
        using var game = new Host("build", "d3d11", itsOwnHost: false);
        using var renderer = Renderer(@"Local\CfxOverlayTest_" + Guid.NewGuid().ToString("N"));
        game.Tell(frame => renderer.OnFrame(frame));

        renderer.SetTarget(game.Id);
        renderer.SetVisible(true);

        await Eventually.True(
            () =>
            {
                renderer.Refresh();

                return renderer.Status.State == EHookOverlayStatus.Blocked;
            },
            "the hook is waited for",
            seconds: 25);

        Assert.Contains("older CapFrameX", renderer.Status.Detail);
    }

    /// <summary>
    /// The hook comes into a game that starts while the overlay is switched off, and what worked there is where its next start
    /// begins.
    /// </summary>
    [HookHostFact]
    public async Task A_second_start_begins_with_what_the_first_one_learned()
    {
        var folder = Directory.CreateTempSubdirectory("CfxOverlayTest_");
        var before = Log.Logger;
        var lines = new Lines();
        Log.Logger = new LoggerConfiguration().WriteTo.Sink(lines).CreateLogger();

        try
        {
            foreach (var learns in new[] { true, false })
            {
                using var game = new Host("build", "d3d12");
                await using var backend = Backend(game, () => false, folder.FullName);

                await backend.ApplyAsync(Read(Aqualine).TemplateJson);
                await backend.SetVisibleAsync(false);
                await backend.SetTargetAsync(game.Id);
                await Eventually.True(() => game.Hooks == 1, "the hook waits for the switch");
                Assert.Equal(OverlayDelivery.Hidden, backend.State.Delivery);

                // One way is as good as proven after two seconds of pictures.
                await Show(backend, Aqualine, game);
                await Refresh(backend, Aqualine, seconds: 4);

                var plan = Assert.Single(lines.Of("compatibility plan"), line => line.Contains($"pid {game.Id} "));
                Assert.Equal(learns, !plan.Contains("[learned]", StringComparison.Ordinal));

                using var learned = JsonDocument.Parse(await File.ReadAllTextAsync(
                    Path.Combine(folder.FullName, InGameRenderer.FolderName, HookLearnedProfileStore.FileName)));
                var entry = Assert.Single(learned.RootElement.GetProperty("entries").EnumerateArray());
                Assert.True(entry.GetProperty("verified").GetBoolean());
            }
        }
        finally
        {
            (Log.Logger as IDisposable)?.Dispose();
            Log.Logger = before;
            folder.Delete(recursive: true);
        }
    }

    private sealed class Lines : ILogEventSink
    {
        private readonly List<string> _lines = [];

        public void Emit(LogEvent logEvent)
        {
            lock (_lines)
            {
                _lines.Add(logEvent.RenderMessage());
            }
        }

        public string[] Of(string text)
        {
            lock (_lines)
            {
                return [.. _lines.Where(line => line.Contains(text, StringComparison.Ordinal))];
            }
        }
    }

    private const string OverlayDeliveryPathsHook = Contracts.Overlay.OverlayDeliveryPaths.Hook;

    private static InGameRenderer Renderer(string visibility, string? folder = null) => new(
        visibility, folder, new LateEntry(DateTime.UtcNow, DateTime.UtcNow), VulkanLayerSighting.Of, () => null, TimeProvider.System);

    private static WindowsOverlayBackend Backend(
        Host game, Func<bool> legacy, string? folder = null, Func<int, Action, HookFreeRenderer>? window = null)
    {
        var backend = new WindowsOverlayBackend(
            OverlayChannelNames.NativeTest,
            () => Renderer(OverlayChannelNames.NativeTest.Visibility, folder),
            window ?? ((_, _) => throw new InvalidOperationException("no window was to stand in")),
            new OverlayTargetPolicy(),
            legacy);

        game.Tell(backend.OnFrame);

        return backend;
    }

    private static OverlayDesign Read(string name) =>
        OverlayDesign.Parse(name, File.ReadAllText(Path.Combine(Repository(), "CapFrameX.Service.Shared", "overlay-designs", name + ".json")));

    private static string Values(OverlayDesign design, int refresh) => JsonSerializer.Serialize(design.Keys.ToDictionary(
        key => key,
        key => key.Contains("Name", StringComparison.Ordinal) ? (object)"Test model" : 40 + (Math.Abs(key.Sum(c => c)) % 40) + refresh));

    /// <summary>The values of a shipped design; a scene that is given whole has none.</summary>
    private static string ValuesOf(string name, int refresh) => name.StartsWith('{') ? $$"""{"refresh":{{refresh}}}""" : Values(Read(name), refresh);

    private static async Task Show(WindowsOverlayBackend backend, string name, Host game)
    {
        await backend.SetOptionsAsync(Place);
        await backend.ApplyAsync(name.StartsWith('{') ? name : Read(name).TemplateJson);
        await backend.PublishValuesAsync(ValuesOf(name, 0));
        await backend.SetTargetAsync(game.Id);
        await backend.SetVisibleAsync(true);
        await Reaches(backend, name, OverlayDelivery.Drawing, game);
    }

    private static async Task Reaches(WindowsOverlayBackend backend, string name, OverlayDelivery delivery, Host game)
    {
        var patience = new Patience();

        for (var i = 0; patience.IsLeft && backend.State.Delivery != delivery; i++)
        {
            await backend.PublishValuesAsync(ValuesOf(name, i / 4));
            await Task.Delay(250);
            patience.Pass(0.25, game.StandsStill);
        }

        Assert.True(backend.State.Delivery == delivery, $"{delivery} was expected after {patience}: {backend.State}");
    }

    private static async Task Refresh(WindowsOverlayBackend backend, string name, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            await backend.PublishValuesAsync(ValuesOf(name, i));
            await Task.Delay(1000);
        }
    }

    private static string Repository([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", ".."));

    /// <summary>
    /// The backend injects a copy of the hook out of the user's own folder and removes older ones there, which may be those of an
    /// installed CapFrameX 1.x. It would make them again; the tests leave the folder as it was all the same.
    /// </summary>
    public sealed class HookCopies : IDisposable
    {
        private static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CapFrameX", "hook");

        private readonly Dictionary<string, byte[]> _before = HookHostTheoryAttribute.Hosts is null ? [] : Files().ToDictionary(file => file, File.ReadAllBytes);

        public void Dispose()
        {
            if (HookHostTheoryAttribute.Hosts is null)
            {
                return;
            }

            foreach (var file in Files().Where(file => !_before.ContainsKey(file)))
            {
                File.Delete(file);
            }

            foreach (var (file, bytes) in _before.Where(entry => !File.Exists(entry.Key)))
            {
                File.WriteAllBytes(file, bytes);
            }
        }

        private static string[] Files() => Directory.Exists(Folder) ? Directory.GetFiles(Folder, "cfx_osd_hook_*.dll", SearchOption.AllDirectories) : [];
    }
}

/// <summary>Tests that use the native side's test names, of which there is one set per PC, run one after another.</summary>
[CollectionDefinition(Collection, DisableParallelization = true)]
public sealed class NativeTestNames
{
    public const string Collection = "The native test names";
}

/// <summary>A test that injects the hook into programs of our own, left out unless it is told where they are.</summary>
internal sealed class HookHostTheoryAttribute : TheoryAttribute
{
    internal static string? Hosts => Environment.GetEnvironmentVariable("CAPFRAMEX_HOOK_HOSTS") is { Length: > 0 } folder ? folder : null;

    internal const string Reason = "Injects the hook into test programs; set CAPFRAMEX_HOOK_HOSTS to the hook_poc folder that has them.";

    public HookHostTheoryAttribute() => Skip = Hosts is null ? Reason : null;
}

/// <inheritdoc cref="HookHostTheoryAttribute" />
internal sealed class HookHostFactAttribute : FactAttribute
{
    public HookHostFactAttribute() => Skip = HookHostTheoryAttribute.Hosts is null ? HookHostTheoryAttribute.Reason : null;
}
