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
/// </remarks>
[Collection(NativeTestNames.Collection)]
public sealed class RtssHostTests
{
    private const int Margin = 40;

    private readonly RtssMemory _memory = new(RtssMemory.LiveName, Environment.ProcessId);

    [RtssHostTheory]
    [InlineData("d3d11")]
    [InlineData("d3d12")]
    public async Task The_rows_are_in_the_corner_the_user_chose(string api)
    {
        using var game = new Host("build", api, hosts: RtssHostTheoryAttribute.Hosts);
        await using var backend = Backend();
        var design = Read("RTX-50-Ryzen-3D-APEX");

        await backend.ApplyAsync(design.TemplateJson);
        await backend.SetTargetAsync(game.Id);
        await backend.SetVisibleAsync(true);

        var empty = await game.Picture("rtss 0 before");
        var places = new Dictionary<OverlayAnchor, (int Left, int Top, int Right, int Bottom)>();

        foreach (var anchor in Enum.GetValues<OverlayAnchor>())
        {
            await backend.SetOptionsAsync(new OverlayOptions(100, anchor, Margin, Margin, Way: OverlayWay.Rtss));
            await Drawing(backend, design);

            var picture = await game.Picture($"rtss 1 {anchor}");
            places[anchor] = picture.Differs(empty) ?? throw new Xunit.Sdk.XunitException($"Nothing is to be seen in {anchor}. Is 'Show On-Screen Display' on in RTSS?");
        }

        Assert.Equal(new OverlayBackendState(OverlayDelivery.Drawing, OverlayDeliveryPaths.Rtss, null, 1280, 720), backend.State);

        // Whatever RTSS' own zoom makes of a margin, it is one: the same on both sides, and nothing touches the edge.
        var (left, right) = (places[OverlayAnchor.TopLeft].Left, 1280 - places[OverlayAnchor.TopRight].Right);
        var (top, bottom) = (places[OverlayAnchor.TopLeft].Top, 720 - places[OverlayAnchor.BottomLeft].Bottom);
        var said = string.Join(", ", places.Select(place => $"{place.Key} {place.Value}"));

        Assert.True(left >= Margin / 2 && top >= Margin / 2, said);
        Assert.True(Math.Abs(left - right) <= 0.4 * left && Math.Abs(top - bottom) <= 0.4 * top, said);
        Assert.True(places[OverlayAnchor.BottomRight].Right > 700 && places[OverlayAnchor.BottomRight].Bottom > 600, said);
        Assert.True(Math.Abs(places[OverlayAnchor.TopCenter].Left - (1280 - places[OverlayAnchor.TopCenter].Right)) < 80, said);

        await backend.SetVisibleAsync(false);
        await Task.Delay(700);
        Assert.Null((await game.Picture("rtss 2 hidden")).Differs(empty));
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
        await backend.ApplyAsync(design.TemplateJson);
        await backend.SetTargetAsync(game.Id);
        await backend.SetVisibleAsync(true);
        var empty = await game.Picture("rtss 3 before");

        foreach (var zoom in new[] { 100, 150 })
        {
            await backend.SetOptionsAsync(new OverlayOptions(zoom, OverlayAnchor.TopLeft, 20, 20, Way: OverlayWay.Rtss));
            await Drawing(backend, design);
            await Drawing(backend, design); // the charts run

            Assert.NotNull((await game.Picture($"rtss 4 {name} {zoom}")).Differs(empty));
        }

        await backend.ApplyAsync(null);
        await Task.Delay(700);
        Assert.Null((await game.Picture("rtss 5 ended")).Differs(empty));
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
