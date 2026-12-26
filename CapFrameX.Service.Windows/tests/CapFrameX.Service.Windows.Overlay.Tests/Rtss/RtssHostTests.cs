using System.Runtime.CompilerServices;
using System.Text.Json;
using CapFrameX.OSD.Integration;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Overlay.Rtss;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Windows.Overlay.Tests.Rtss;

/// <summary>
/// The real RTSS, which shows our rows in a Direct3D program of our own. Only on request (<c>CAPFRAMEX_RTSS_HOSTS</c>, the folder <c>hook_poc</c> of a
/// CapFrameX.OSD checkout as for <see cref="HookHostTests"/>), since it opens windows, and only while RTSS runs: it is the user's, and no test starts,
/// ends or sets up anything of it. Our own place in its memory is all that is written, and it is empty afterwards.
/// </summary>
/// <remarks>
/// It answers what no stand-in can: whether RTSS takes the rows for what they are meant to be. <c>CAPFRAMEX_HOOK_PICTURES</c> names a folder for the pictures.
/// Looked for is what is white, which every one of these designs has and RTSS' own display has not, unless the user gave it that colour.
/// </remarks>
[Collection(NativeTestNames.Collection)]
public sealed class RtssHostTests
{
    private const int Margin = 40;

    // Fewer white pixels than that are no rows.
    private const int Some = 200;

    private readonly RtssMemory _memory = new(RtssMemory.LiveName, Environment.ProcessId);

    [RtssHostTheory]
    [InlineData("d3d11")]
    [InlineData("d3d12")]
    public async Task The_rows_are_in_the_corner_the_user_chose(string api)
    {
        using var game = new Host("build", api, hosts: RtssHostTheoryAttribute.Hosts);
        await using var backend = Backend();
        var design = Read("RTX-50-Ryzen-3D-APEX");

        Assert.Equal(0, (await game.Picture("rtss 0 before")).White.Count);

        // The way first, as the service has it: without one, a design goes into the game.
        await backend.SetOptionsAsync(new OverlayOptions(Way: OverlayWay.Rtss));
        await backend.ApplyAsync(design.TemplateJson);
        await backend.SetTargetAsync(game.Id);
        await backend.SetVisibleAsync(true);

        var places = new Dictionary<OverlayAnchor, (int Count, int Left, int Top, int Right, int Bottom)>();

        foreach (var anchor in Enum.GetValues<OverlayAnchor>())
        {
            await backend.SetOptionsAsync(new OverlayOptions(100, anchor, Margin, Margin, Way: OverlayWay.Rtss));
            await Drawing(backend, design);

            places[anchor] = (await game.Picture($"rtss 1 {anchor}")).White;
            Assert.True(places[anchor].Count > Some, $"Nothing is to be seen in {anchor}. Is 'Show On-Screen Display' on in RTSS?");
        }

        Assert.Equal(new OverlayBackendState(OverlayDelivery.Drawing, OverlayDeliveryPaths.Rtss, null, 1280, 720), backend.State);

        // Whole in every corner: nothing of them is beyond an edge.
        var said = string.Join(", ", places.Select(place => $"{place.Key} {place.Value}"));
        var whole = places[OverlayAnchor.TopLeft];

        Assert.All(places.Values, place => Assert.True(
            Math.Abs(place.Right - place.Left - (whole.Right - whole.Left)) <= 2 && Math.Abs(place.Bottom - place.Top - (whole.Bottom - whole.Top)) <= 2, said));

        // Whatever RTSS' own zoom makes of a margin, it is about the same on every side. A unit that is not white and a line of RTSS' own may come after the
        // last white, and the upper left corner begins where the user has RTSS' display.
        var (left, bottom) = (places[OverlayAnchor.BottomLeft].Left, 720 - places[OverlayAnchor.BottomLeft].Bottom);
        var (right, top) = (1280 - places[OverlayAnchor.TopRight].Right, places[OverlayAnchor.TopRight].Top);

        Assert.True(left >= Margin / 2 && top >= Margin / 2 && right >= Margin / 2 && bottom >= Margin / 2, said);
        Assert.True(Math.Abs(left - right) <= 0.5 * left && Math.Abs(top - bottom) <= 0.5 * top, said);
        Assert.Equal((places[OverlayAnchor.TopRight].Right, places[OverlayAnchor.BottomLeft].Bottom), (places[OverlayAnchor.BottomRight].Right, places[OverlayAnchor.BottomRight].Bottom));
        Assert.True(Math.Abs(places[OverlayAnchor.TopCenter].Left - (1280 - places[OverlayAnchor.TopCenter].Right)) < 80, said);

        await backend.SetVisibleAsync(false);
        await Task.Delay(700);
        Assert.Equal(0, (await game.Picture("rtss 2 hidden")).White.Count);
        await game.Ends();
    }

    [RtssHostTheory]
    [InlineData("BLUELINE-Core-9")]
    [InlineData("Capture-Session")]
    [InlineData("Performance-Strip")]
    [InlineData("Linux-Fetch")]
    public async Task Designs_of_every_kind_are_shown(string name)
    {
        using var game = new Host("build", "d3d11", hosts: RtssHostTheoryAttribute.Hosts);
        await using var backend = Backend();
        var design = Read(name);

        game.Tell(backend.OnFrame);
        Assert.Equal(0, (await game.Picture("rtss 3 before")).White.Count);

        await backend.SetOptionsAsync(new OverlayOptions(Way: OverlayWay.Rtss));
        await backend.ApplyAsync(design.TemplateJson);
        await backend.SetTargetAsync(game.Id);
        await backend.SetVisibleAsync(true);

        foreach (var zoom in new[] { 100, 150 })
        {
            await backend.SetOptionsAsync(new OverlayOptions(zoom, OverlayAnchor.TopLeft, 20, 20, Way: OverlayWay.Rtss));
            await Drawing(backend, design);
            await Drawing(backend, design); // the charts run

            Assert.True((await game.Picture($"rtss 4 {name} {zoom}")).White.Count > Some, $"Nothing is to be seen of {name}.");
        }

        await backend.ApplyAsync(null);
        await Task.Delay(700);
        Assert.Equal(0, (await game.Picture("rtss 5 ended")).White.Count);
        await game.Ends();
    }

    private WindowsOverlayBackend Backend() => new(
        new PublishedOverlay().Names,
        () => throw new InvalidOperationException("Nothing of ours belongs into the game."),
        (_, _) => throw new InvalidOperationException("Nor above it."),
        new OverlayTargetPolicy(),
        () => false,
        createRtss: changed => new RtssRenderer(
            _memory,
            RtssServer.OfThisPc(_ => "a test") with { Start = _ => throw new InvalidOperationException("No test starts RTSS.") },
            changed,
            TimeProvider.System,
            NullLogger.Instance),
        hasRtss: () => true);

    private static async Task Drawing(WindowsOverlayBackend backend, OverlayDesign design)
    {
        for (var refresh = 0; refresh < 20; refresh++)
        {
            await backend.PublishValuesAsync(Values(design, refresh));
            await Task.Delay(refresh < 2 ? 700 : 500);

            if (refresh > 0 && backend.State.Delivery is OverlayDelivery.Drawing)
            {
                return;
            }
        }

        Assert.Fail($"RTSS does not show it: {backend.State}");
    }

    private static string Values(OverlayDesign design, int refresh) => JsonSerializer.Serialize(design.Keys.ToDictionary(
        key => key,
        key => key == "runHistoryTable" ? "RH1\t1\t5\t1\t0\nC\tAvg\tP1\tP0.2\nR\t142.1\t117.3\t98.4\t0.00\t0\nR\t121.0\t90.2\t71.0\t-14.85\t1\nA\t142.1\t117.3\t98.4\nT\tResult\tOff"
            : OverlaySources.IsText(key) ? (object)"Test model" : 40 + (Math.Abs(key.Sum(letter => letter)) % 40) + refresh));

    private static OverlayDesign Read(string name)
    {
        var repository = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "..", ".."));
        var file = new[] { "CapFrameX.Service.Shared", "CapFrameX.Service.Linux" }.Select(part => Path.Combine(repository, part, "overlay-designs", name + ".json")).First(File.Exists);

        return OverlayDesign.Parse(name, File.ReadAllText(file));
    }

    private static string Here([CallerFilePath] string file = "") => file;
}

/// <summary>A test with the real RTSS, left out unless it is asked for and RTSS runs.</summary>
internal sealed class RtssHostTheoryAttribute : TheoryAttribute
{
    internal static string? Hosts => Environment.GetEnvironmentVariable("CAPFRAMEX_RTSS_HOSTS") is { Length: > 0 } folder ? folder : null;

    public RtssHostTheoryAttribute() => Skip =
        Hosts is null ? "Shows rows by the real RTSS in test programs; set CAPFRAMEX_RTSS_HOSTS to the hook_poc folder that has them, and start RTSS."
        : !new RtssMemory(RtssMemory.LiveName, Environment.ProcessId).IsThere() ? "RTSS does not run, and no test starts it."
        : null;
}
