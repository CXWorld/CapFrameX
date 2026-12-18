using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Rendering;

namespace CapFrameX.Service.Shared.Tests.Rendering;

/// <summary>
/// The preview with the overlay's renderer itself. Its library is built in another repository
/// (CapFrameX.OSD): the tests that need it take the file <c>CFX_OSD_PREVIEW_LIBRARY</c> names and are
/// skipped without it.
/// </summary>
public sealed class OverlayPreviewRendererTests
{
    private const string Variable = "CFX_OSD_PREVIEW_LIBRARY";

    private static string? Library => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } path ? path : null;

    /// <summary>A test that needs the library.</summary>
    private sealed class WithRendererFactAttribute : FactAttribute
    {
        public WithRendererFactAttribute()
        {
            if (Library is null)
            {
                Skip = $"The overlay's renderer is built in CapFrameX.OSD; {Variable} names its file.";
            }
        }
    }

    private static string Design(string children = """{"type":"text","text":"Preview","size":16},{"type":"bar","label":"CPU","key":"cpuLoad","unit":"%","min":0,"max":100,"width":200}""") =>
        """{"version":1,"theme":{"panel":"#101418E0"},"root":{"type":"panel","background":true,"padding":12,"gap":6,"children":[""" + children + "]}}";

    private static OverlayPreviewScene Scene(string? design = null, string values = """{"cpuLoad":40}""") => new(design ?? Design(), values, []);

    private static OverlayPicture Read(OverlayPreviewPicture picture) => PngDecoder.Decode(picture.Png);

    private static string Templates
    {
        get
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);

            while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "CapFrameX.sln")))
            {
                folder = folder.Parent;
            }

            return Path.Combine(folder!.FullName, "overlay-templates");
        }
    }

    [Fact]
    public async Task Without_the_library_the_renderer_says_so()
    {
        using var renderer = new OverlayPreviewRenderer(Path.Combine(AppContext.BaseDirectory, "no-such-renderer.so"));

        Assert.False(renderer.Availability.IsAvailable);
        Assert.Contains("no-such-renderer.so", renderer.Availability.Reason, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => renderer.RenderAsync(Scene()));
        Assert.False(renderer.IsRunning);
    }

    [Fact]
    public void A_file_that_is_no_library_is_a_reason_not_an_exception()
    {
        var file = Path.Combine(Path.GetTempPath(), $"cfx-no-library-{Guid.NewGuid():N}.dll");
        File.WriteAllText(file, "no library");

        try
        {
            using var renderer = new OverlayPreviewRenderer(file);

            Assert.False(renderer.Availability.IsAvailable);
            Assert.Contains("cannot be loaded", renderer.Availability.Reason, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [WithRendererFact]
    public async Task A_picture_has_the_size_of_the_design_and_shows_its_values()
    {
        using var renderer = new OverlayPreviewRenderer(Library!);
        Assert.True(renderer.Availability.IsAvailable, renderer.Availability.Reason);

        var drawn = await renderer.RenderAsync(Scene());
        var picture = Read(drawn);

        Assert.Equal((picture.Width, picture.Height), (drawn.Layout.Width, drawn.Layout.Height));
        Assert.InRange(picture.Width, 200 + 24, 260);
        Assert.Equal(1, drawn.Layout.Scale);
        Assert.Equal(2, drawn.Layout.Tiles.Count);
        Assert.Null(drawn.Layout.Problem);

        // The corner is round, so nothing of the overlay is there; its middle is the panel.
        Assert.Equal(0, picture.Pixels[3]);
        Assert.InRange(picture.Pixels[((picture.Height / 2 * picture.Width) + 3) * 4 + 3], 200, 240);

        // Another value is another picture, the same one is the same.
        Assert.NotEqual(drawn.Png, (await renderer.RenderAsync(Scene(values: """{"cpuLoad":90}"""))).Png);
        Assert.Equal(drawn.Png, (await renderer.RenderAsync(Scene())).Png);
    }

    [WithRendererFact]
    public async Task Size_zoom_and_margin_are_what_was_asked_for()
    {
        using var renderer = new OverlayPreviewRenderer(Library!);

        var own = await renderer.MeasureAsync(Scene());
        var twice = await renderer.MeasureAsync(Scene() with { Zoom = 2 });
        Assert.InRange(twice.Width, (own.Width * 2) - 2, (own.Width * 2) + 2);

        var framed = await renderer.MeasureAsync(Scene() with { Margin = 10 });
        Assert.Equal((own.Width + 20, own.Height + 20, 10d, 10d), (framed.Width, framed.Height, framed.Panel.X, framed.Panel.Y));

        // A width alone is a thumbnail: the height follows, and the design is whole.
        var thumbnail = await renderer.RenderAsync(Scene() with { Width = 100 });
        Assert.Equal(100, Read(thumbnail).Width);
        Assert.InRange(thumbnail.Layout.Height, own.Height * 100 / own.Width, (own.Height * 100 / own.Width) + 2);
        Assert.InRange(thumbnail.Layout.Scale, 0.01, 0.99);

        // Never larger than it is.
        var wide = await renderer.MeasureAsync(Scene() with { Width = 1000, Height = 500 });
        Assert.Equal((1d, own.Panel.Width), (wide.Scale, wide.Panel.Width));

        // A full-width design at three times its size is wider than a picture may be.
        var strip = await File.ReadAllTextAsync(Path.Combine(Templates, "Performance-Strip.json"));
        var huge = await renderer.MeasureAsync(Scene(strip) with { Zoom = 3 });
        Assert.Equal(OverlayPreviewScene.MaximumSide, huge.Width);
        Assert.InRange(huge.Width * huge.Height, 1, OverlayPreviewScene.MaximumPixels);
        Assert.InRange(huge.Scale, 0.5, 0.99);
    }

    [WithRendererFact]
    public async Task What_the_renderer_does_not_take_is_refused_and_the_next_design_is_drawn()
    {
        using var renderer = new OverlayPreviewRenderer(Library!);
        var before = (await renderer.RenderAsync(Scene())).Png;

        await Assert.ThrowsAsync<OverlaySceneException>(() => renderer.RenderAsync(Scene("no design")));
        await Assert.ThrowsAsync<OverlaySceneException>(() => renderer.RenderAsync(Scene(Design("""{"type":"surprise"}"""))));
        await Assert.ThrowsAsync<OverlaySceneException>(() => renderer.RenderAsync(Scene(values: "[]")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => renderer.RenderAsync(Scene() with { Zoom = double.NaN }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => renderer.RenderAsync(Scene() with { Width = 4096, Height = 4096 }));

        // A picture nobody can decode is left out, with a word about it.
        var broken = await renderer.RenderAsync(Scene(Design("""{"type":"image","dataUri":"data:image/jpeg;base64,AAAA","width":32,"height":32}""")));
        Assert.Contains("picture", broken.Layout.Problem, StringComparison.Ordinal);

        var after = await renderer.RenderAsync(Scene());
        Assert.Null(after.Layout.Problem);
        Assert.Equal(before, after.Png);
    }

    [WithRendererFact]
    public async Task A_question_that_was_cancelled_is_not_answered_and_the_thread_ends_when_nobody_asks()
    {
        using var renderer = new OverlayPreviewRenderer(Library!, TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => renderer.RenderAsync(Scene(), new CancellationToken(canceled: true)));

        var first = (await renderer.RenderAsync(Scene())).Png;
        Assert.True(renderer.IsRunning);

        for (var wait = 0; renderer.IsRunning && wait < 200; wait++)
        {
            await Task.Delay(25);
        }

        Assert.False(renderer.IsRunning);
        Assert.Equal(first, (await renderer.RenderAsync(Scene())).Png);

        // Many at once wait for each other.
        var pictures = await Task.WhenAll(Enumerable.Range(0, 20).Select(value => renderer.RenderAsync(Scene(values: $$"""{"cpuLoad":{{value * 5}}}"""))));
        Assert.Equal(20, pictures.Select(picture => Convert.ToBase64String(picture.Png)).Distinct().Count());
    }

    [WithRendererFact]
    public async Task Every_shipped_design_has_a_preview_with_and_without_stress()
    {
        using var renderer = new OverlayPreviewRenderer(Library!);
        var presets = new OverlayPresets(Templates);

        foreach (var preset in presets.All)
        {
            var design = presets.Find(preset.Id)!;
            var pictures = new List<byte[]>();

            foreach (var stress in new[] { false, true })
            {
                var sample = OverlaySampleData.Create(design.Keys, stress, 0, new AnalysisSettings());
                var picture = await renderer.RenderAsync(new OverlayPreviewScene(
                    design.TemplateJson,
                    System.Text.Json.JsonSerializer.Serialize(sample.Values),
                    sample.Frames));

                Assert.Null(picture.Layout.Problem);
                Assert.Equal(1, picture.Layout.Scale);
                Assert.NotEmpty(picture.Layout.Tiles);
                pictures.Add(picture.Png);
            }

            Assert.NotEqual(pictures[0], pictures[1]);
        }
    }
}
