using System.Text.Json.Nodes;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Shared.Tests.Capture;

namespace CapFrameX.Service.Shared.Tests.Overlay;

/// <summary>What the service makes of a design file: the renderer's template, and what it asks for.</summary>
public sealed class OverlayDesignTests
{
    private static string Design(string widgets, string members = "") =>
        "{\"version\":1,\"name\":\"Test\"," + members
        + "\"root\":{\"type\":\"canvas\",\"editor\":{\"tiles\":[1]},\"children\":[" + widgets + "]}}";

    [Fact]
    public void A_design_names_every_reading_it_shows_once()
    {
        var design = OverlayDesign.Parse("test", Design("""
            {"type":"metric","key":"gpuLoad","secondaryKey":"vramTotal"},
            {"type":"panel","children":[{"type":"bar","key":"gpuLoad"},{"type":"heatmap","keys":["avg:10:role:cpu-loads/1","avg:10:role:cpu-loads/2"]}]},
            {"type":"text","text":"gpuTemp"}
            """));

        Assert.Equal(["avg:10:role:cpu-loads/1", "avg:10:role:cpu-loads/2", "gpuLoad", "vramTotal"], design.Keys);
        Assert.Equal(("test", "Test"), (design.Id, design.Name));
    }

    [Fact]
    public void The_template_is_the_design_without_what_only_the_designer_and_the_host_read()
    {
        var design = OverlayDesign.Parse("test", Design(
            """{"type":"text","text":"Über °C","editor":{"key":"x"}}""",
            "\"editor\":{\"grid\":8},\"pixelShift\":{\"radius\":4},\"fullWidth\":true,"));

        var template = JsonNode.Parse(design.TemplateJson)!.AsObject();

        Assert.DoesNotContain("editor", design.TemplateJson);
        Assert.False(template.ContainsKey("pixelShift"));
        Assert.Equal(new OverlayPixelShift(180, 4), design.PixelShift);
        Assert.True((bool)template["fullWidth"]!);
        Assert.Contains("Über °C", design.TemplateJson);
        Assert.Equal("canvas", (string)template["root"]!["type"]!);
    }

    [Theory]
    [InlineData("", false, null)]
    [InlineData("\"fullWidth\":true,", true, null)]
    [InlineData("\"fullWidth\":true,\"edge\":\"bottom\",", true, "bottom")]
    [InlineData("\"fullWidth\":true,\"edge\":\"top\",", true, "top")]
    [InlineData("\"fullWidth\":true,\"edge\":\"left\",", true, null)]
    [InlineData("\"fullWidth\":false,\"edge\":\"bottom\",", false, null)]
    [InlineData("\"edge\":\"bottom\",", false, null)]
    public void Only_a_full_width_design_has_an_edge_of_its_own(string members, bool fullWidth, string? edge)
    {
        var design = OverlayDesign.Parse("test", Design("", members));

        Assert.Equal((fullWidth, edge), (design.FullWidth, design.Edge));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("""{"version":2,"root":{}}""")]
    [InlineData("""{"version":1}""")]
    [InlineData("""{"version":1,"root":{"children":["text"]}}""")]
    [InlineData("""{"version":1,"root":{"key":"a\u0000b"}}""")]
    [InlineData("""{"version":1,"version":1,"root":{}}""")]
    public void What_is_no_design_is_refused(string json) =>
        Assert.Throws<OverlaySceneException>(() => OverlayDesign.Parse("test", json));

    [Fact]
    public void A_design_of_too_many_or_too_deeply_nested_widgets_is_refused()
    {
        var many = string.Join(',', Enumerable.Repeat("""{"type":"text"}""", OverlayDesign.MaximumWidgets));
        var deep = string.Concat(Enumerable.Repeat("{\"children\":[", 28)) + "{}" + string.Concat(Enumerable.Repeat("]}", 28));
        var deeper = string.Concat(Enumerable.Repeat("{\"children\":[", 34)) + "{}" + string.Concat(Enumerable.Repeat("]}", 34));

        Assert.Throws<OverlaySceneException>(() => OverlayDesign.Parse("test", Design(many)));
        Assert.Empty(OverlayDesign.Parse("test", "{\"version\":1,\"root\":" + deep + "}").Keys);
        Assert.Throws<OverlaySceneException>(() => OverlayDesign.Parse("test", "{\"version\":1,\"root\":" + deeper + "}"));
    }
}

/// <summary>The designs CapFrameX ships, from the folder that lies beside the service.</summary>
public sealed class OverlayPresetsTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, OverlayPresets.FolderName);

    private static readonly OverlayPresets Presets = new(Folder);

    /// <summary>Those only the Linux service ships; its host puts them into the same folder.</summary>
    private static readonly OverlayPresets LinuxPresets = new(Folder + "-linux");

    private static IEnumerable<OverlayDesign> Designs =>
        new[] { Presets, LinuxPresets }.SelectMany(presets => presets.All.Select(preset => presets.Find(preset.Id)!));

    [Fact]
    public void Every_design_file_of_the_folder_is_offered()
    {
        var files = Directory.GetFiles(Folder, "*.json").Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal);

        Assert.Equal(files, Presets.All.Select(preset => preset.Id).Order(StringComparer.Ordinal));
        Assert.Contains(Presets.All, preset => preset is { Id: "AQUALINE-GeForce-RTX", Name: "AQUALINE - GeForce RTX" });
        Assert.All(Presets.All, preset => Assert.NotNull(Presets.Find(preset.Id)));
    }

    /// <summary>
    /// 2.0 has designs of its own in a folder of its own; the files of 1.x stay as they are. Whoever had one
    /// active finds its successor under the same id and the same name.
    /// </summary>
    [Fact]
    public void Every_design_of_1x_has_a_successor_of_the_same_name()
    {
        var old = new OverlayPresets(RepositoryFolder("overlay-templates"));

        Assert.Equal(34, old.All.Count);
        Assert.All(old.All, design => Assert.Contains(design, Presets.All));
        Assert.Equal(
            ["Daylight", "Scoreboard", "Shorts", "Spectrum"],
            Presets.All.Except(old.All).Select(design => design.Id).Order(StringComparer.Ordinal));

        // What follows the work of others, and the dim one for OLED screens, is the file of 1.x.
        var kept = old.All
            .Where(design => File.ReadAllBytes(Path.Combine(Folder, design.Id + ".json")).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(RepositoryFolder("overlay-templates"), design.Id + ".json"))))
            .Select(design => design.Id)
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            ["NVIDIA-GeForce-RTX-GREENLINE", "OLED-Minimal", "Slick-Overlay-Compact-2x2", "Slick-Overlay-Single-Line", "Slick-Overlay-Vertical-Panel", "Slick-Overlay-Wide-3-Rows"],
            kept);
    }

    /// <summary>A copy is written again with every change of its name, in a longer form than the shipped file's.</summary>
    [Fact]
    public void Every_shipped_design_can_be_copied_and_renamed_twice()
    {
        using var folder = new TemporaryFolder();

        foreach (var presets in new[] { Presets, LinuxPresets })
        {
            var profiles = new OverlayProfiles(folder, presets, new RecordingEvents());

            foreach (var preset in presets.All)
            {
                var copy = profiles.Create(new CreateOverlayProfileRequest("Mine", CopyOf: preset.Id));
                Assert.True(copy.IsSuccess, $"{preset.Id}: {copy.Error}");

                foreach (var name in new[] { "Once", "Twice" })
                {
                    var renamed = profiles.Update(copy.Profile!.Id, new UpdateOverlayProfileRequest(name));
                    Assert.True(renamed.IsSuccess, $"{preset.Id}: {renamed.Error}");
                }

                Assert.True(profiles.Delete(copy.Profile!.Id).IsSuccess);
            }
        }
    }

    [Fact]
    public void Linux_has_three_designs_of_its_own() =>
        Assert.Equal(["Linux-Adwaita", "Linux-Fetch", "Linux-Tiling"], LinuxPresets.All.Select(design => design.Id).Order(StringComparer.Ordinal));

    /// <summary>
    /// The strip has no plates behind its values, so what keeps them apart from the line of the chart below is
    /// room alone. Its first form left them 7 pixels above that line, with frames that reached into the chart, and
    /// showed no unit.
    /// </summary>
    [Fact]
    public void The_values_of_the_performance_strip_have_a_unit_and_room_below_them()
    {
        var tiles = JsonNode.Parse(Presets.Find("Performance-Strip")!.TemplateJson)!["root"]!["children"]!.AsArray()
            .Select(tile => (Frame: tile!, Widget: tile!["children"]!.AsArray().Single()!))
            .ToList();

        var charts = tiles.Where(tile => (string?)tile.Widget["type"] == "chart").Select(tile => tile.Frame).ToList();
        var texts = tiles.Where(tile => (string?)tile.Widget["type"] is "metric" or "text").ToList();
        Assert.Equal((2, tiles.Count), (charts.Count, charts.Count + texts.Count));

        var values = texts.Where(tile => (string?)tile.Widget["type"] == "metric").Select(tile => tile.Widget).ToList();
        Assert.Equal(["fps", "fps1pctLow", "fpsCurrent"], values.Select(value => (string)value["key"]!).Distinct());
        Assert.All(values, value => Assert.Equal("FPS", (string?)value["unit"]));

        // No frame touches a chart, those of the outline included.
        Assert.DoesNotContain(texts, text => charts.Any(chart =>
            Of(text.Frame, "x") < Of(chart, "x") + Of(chart, "frameWidth") && Of(chart, "x") < Of(text.Frame, "x") + Of(text.Frame, "frameWidth")
            && Of(text.Frame, "y") < Of(chart, "y") + Of(chart, "frameHeight") && Of(chart, "y") < Of(text.Frame, "y") + Of(text.Frame, "frameHeight")));

        // A line of text is 1.3 times as high as its letters are large; from there to the chart, in pixels at 1080p.
        var below = charts.Max(chart => Of(chart, "y"));
        var lowest = texts.Max(text => Of(text.Frame, "y") + Of(text.Frame, "padding") + (1.3 * (text.Widget["valueSize"] ?? text.Widget["size"])!.GetValue<double>()));
        Assert.InRange(below - lowest, 18, 40);

        static double Of(JsonNode node, string name) => node[name]!.GetValue<double>();
    }

    internal static string RepositoryFolder(string name)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);

        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "CapFrameX.sln")))
        {
            folder = folder.Parent;
        }

        return Path.Combine(folder!.FullName, name);
    }

    [Fact]
    public void A_design_with_a_licence_has_it_beside_it() =>
        Assert.True(File.Exists(Path.Combine(Folder, "Slick-Overlay-LICENSE.txt")));

    [Theory]
    [InlineData("")]
    [InlineData("aqualine")]
    [InlineData("../overlay-templates/AQUALINE-GeForce-RTX")]
    public void Only_a_listed_id_names_a_design(string id) => Assert.Null(Presets.Find(id));

    [Fact]
    public void A_folder_that_is_not_there_holds_no_designs() =>
        Assert.Empty(new OverlayPresets(Path.Combine(AppContext.BaseDirectory, "nowhere")).All);

    /// <summary>
    /// The service and the designs share one vocabulary: on a machine with every reading, a shipped
    /// design finds all of its keys. Those only something in the game can read need a backend that does. The keys that name a sensor of one
    /// model (<c>sensor:</c>, the Panther Lake design) are not of that vocabulary.
    /// </summary>
    [Fact]
    public void Every_key_of_a_shipped_design_means_something_to_the_service()
    {
        var machine = OverlayBindingTests.FullMachine();

        var unbound = Designs
            .SelectMany(design => OverlayBinding
                .Create(design.Keys, machine, (FrameMetrics)~0, null, OverlayGameKeys.All)
                .UnboundKeys.Select(key => $"{design.Id}: {key}"))
            .Where(entry => !entry.Contains(": sensor:", StringComparison.Ordinal))
            .ToList();

        Assert.Equal([], unbound);

        // Without one, as on Linux, they are the only ones that stay empty.
        Assert.Equal(
            [OverlayGameKeys.FrameGenerationFactor, OverlayGameKeys.UpscalerVersion],
            Designs
                .SelectMany(design => OverlayBinding.Create(design.Keys, machine, (FrameMetrics)~0, null).UnboundKeys)
                .Where(key => !key.StartsWith("sensor:", StringComparison.Ordinal))
                .Distinct()
                .Order(StringComparer.Ordinal));
    }
}
