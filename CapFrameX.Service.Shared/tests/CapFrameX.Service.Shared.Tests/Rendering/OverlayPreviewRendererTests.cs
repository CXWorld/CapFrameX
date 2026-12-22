using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Rendering;
using CapFrameX.Service.Shared.Tests.Overlay;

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

    /// <summary>A test with several cases that needs the library.</summary>
    private sealed class WithRendererTheoryAttribute : TheoryAttribute
    {
        public WithRendererTheoryAttribute() => Skip = new WithRendererFactAttribute().Skip;
    }

    private static string Design(string children = """{"type":"text","text":"Preview","size":16},{"type":"bar","label":"CPU","key":"cpuLoad","unit":"%","min":0,"max":100,"width":200}""") =>
        """{"version":1,"theme":{"panel":"#101418E0"},"root":{"type":"panel","background":true,"padding":12,"gap":6,"children":[""" + children + "]}}";

    private static OverlayPreviewScene Scene(string? design = null, string values = """{"cpuLoad":40}""") => new(design ?? Design(), values, []);

    private static OverlayPicture Read(OverlayPreviewPicture picture) => PngDecoder.Decode(picture.Png);

    private static string Templates => Path.Combine(AppContext.BaseDirectory, OverlayPresets.FolderName);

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

    /// <summary>
    /// A tile clips what it draws, so a frame a little too low takes the feet off its figures, and a long name
    /// loses its end. Drawn without that clipping, a design is the same picture to the pixel.
    /// </summary>
    [WithRendererFact]
    public async Task No_shipped_design_cuts_off_its_texts()
    {
        // What a PC may have that the sample has not: long names, a menu's frame rate, three digits everywhere.
        var readings = new Dictionary<string, object>
        {
            ["gpuNameShort"] = "Radeon RX 7900 XTX", ["cpuNameShort"] = "Threadripper PRO 9995WX", ["gpuName"] = "NVIDIA GeForce RTX 5070 Ti Laptop GPU",
            ["cpuName"] = "AMD Ryzen Threadripper PRO 9995WX", ["fpsCurrent"] = 2348.6, ["fps"] = 1999.4, ["fps1pctLow"] = 1204.2, ["frametime"] = 112.4,
            ["gpuLoad"] = 100, ["cpuLoad"] = 100, ["gpuTemp"] = 104, ["cpuTemp"] = 103, ["gpuPower"] = 1104, ["cpuPower"] = 1086, ["vramUsed"] = 127.9, ["ramUsed"] = 255.8,
            ["processName"] = "S.T.A.L.K.E.R. 2 Heart of Chornobyl", ["osVersion"] = "openSUSE Tumbleweed 20261219", ["gpuDriver"] = "NVIDIA 595.104.02",
        };

        using var renderer = new OverlayPreviewRenderer(Library!);
        var presets = new OverlayPresets(Templates);
        var linux = new OverlayPresets(Templates + "-linux");
        var cut = new List<string>();

        // 1.x's own files are 1.x's to judge.
        var designs = presets.All.Where(preset => !IsOfVersion1(preset.Id)).Select(preset => presets.Find(preset.Id)!)
            .Concat(linux.All.Select(preset => linux.Find(preset.Id)!))
            .ToList();
        Assert.Equal(35, designs.Count);

        foreach (var design in designs)
        {
            foreach (var (zoom, given) in new[] { (1.0, false), (1.1, true), (1.5, true) })
            {
                var sample = OverlaySampleData.Create(design.Keys, stress: false, 3, new AnalysisSettings());
                var values = new Dictionary<string, object>(sample.Values);

                foreach (var (key, value) in given ? readings : [])
                {
                    values[key] = value;
                }

                var scene = new OverlayPreviewScene(design.TemplateJson, System.Text.Json.JsonSerializer.Serialize(values), sample.Frames) { Zoom = zoom };
                var clipped = await renderer.RenderAsync(scene);
                var whole = await renderer.RenderAsync(scene with { TemplateJson = WithoutClipping(design.TemplateJson) });

                if (!clipped.Png.AsSpan().SequenceEqual(whole.Png))
                {
                    cut.Add($"{design.Id} at {zoom:0.0}");
                }
            }
        }

        Assert.Equal([], cut);
    }

    /// <summary>
    /// The three values of the strip stand on one line and their names on another, with room to the chart below, and a
    /// menu's frame rate is as large as any.
    /// </summary>
    [WithRendererTheory]
    [InlineData(0.5)]
    [InlineData(0.66)]
    [InlineData(1)]
    [InlineData(1.05)]
    public async Task The_values_of_the_performance_strip_stand_on_one_line_and_do_not_shrink(double zoom)
    {
        using var renderer = new OverlayPreviewRenderer(Library!);
        var design = new OverlayPresets(Templates).Find("Performance-Strip")!;
        var tiles = System.Text.Json.Nodes.JsonNode.Parse(design.TemplateJson)!["root"]!["children"]!.AsArray();
        string[] keys = ["fps", "fps1pctLow", "fpsCurrent"];

        var three = await Lines(888.8);
        var four = await Lines(8888.8);

        // Per value: its rows, the rows of its name, and the first row of the chart below.
        foreach (var lines in new[] { three, four })
        {
            Assert.All(lines, line => Assert.InRange(line.Value.Bottom - lines[0].Value.Bottom, -1, 1));
            Assert.All(lines, line => Assert.InRange(line.Name.Bottom - lines[0].Name.Bottom, -1, 1));
            Assert.All(lines, line => Assert.InRange((line.Chart - line.Name.Bottom) / zoom, 24, 40));
            Assert.All(lines, line => Assert.True(line.Name.Top - line.Value.Bottom < line.Chart - line.Name.Bottom, "a name is nearer to the chart than to its value"));
        }

        Assert.Equal(three, four);

        async Task<List<((int Top, int Bottom) Value, (int Top, int Bottom) Name, int Chart)>> Lines(double value)
        {
            var sample = OverlaySampleData.Create(design.Keys, stress: false, 3, new AnalysisSettings());
            var drawn = await renderer.RenderAsync(new OverlayPreviewScene(
                design.TemplateJson,
                System.Text.Json.JsonSerializer.Serialize(keys.ToDictionary(key => key, _ => value)),
                sample.Frames) { Zoom = zoom });
            var picture = Read(drawn);
            var chart = (int)Math.Round(drawn.Layout.Tiles[^1].Y);

            return [.. keys.Select(key =>
            {
                var bounds = drawn.Layout.Tiles[Enumerable.Range(0, tiles.Count).Last(index => (string?)tiles[index]!["children"]![0]!["key"] == key)];

                // The outline is dark, the letters are bright.
                var rows = Enumerable.Range(0, chart)
                    .Where(y => Enumerable.Range((int)bounds.X, (int)bounds.Width).Any(x => picture.Pixels.AsSpan(((y * picture.Width) + x) * 4, 3).ContainsAnyInRange((byte)200, (byte)255)))
                    .ToList();
                var gap = rows.Zip(rows.Skip(1)).Single(pair => pair.Second - pair.First > 1);

                return ((rows[0], gap.First), (gap.Second, rows[^1]), chart);
            })];
        }
    }

    private static bool IsOfVersion1(string id)
    {
        var file = Path.Combine(OverlayPresetsTests.RepositoryFolder("overlay-templates"), id + ".json");

        return File.Exists(file) && File.ReadAllBytes(file).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(Templates, id + ".json")));
    }

    /// <summary>The design with the tiles that hold one text or reading drawing past their frames.</summary>
    private static string WithoutClipping(string template)
    {
        var document = System.Text.Json.Nodes.JsonNode.Parse(template)!;

        Visit(document["root"]!.AsObject());

        return document.ToJsonString();

        static void Visit(System.Text.Json.Nodes.JsonObject widget)
        {
            if (widget["children"] is not System.Text.Json.Nodes.JsonArray children)
            {
                return;
            }

            foreach (var child in children)
            {
                if ((string?)child!["type"] is "text" or "metric")
                {
                    widget["clip"] = false;
                }

                Visit(child.AsObject());
            }
        }
    }
}
