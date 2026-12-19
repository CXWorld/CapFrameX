using System.Text.Json.Nodes;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;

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

    /// <summary>
    /// Keys of shipped designs no CapFrameX service reads yet: both need the renderer in the game to watch
    /// its upscaling and frame generation libraries.
    /// </summary>
    private static readonly string[] NotYet = ["frameGenerationFactor", "upscalerVersion"];

    [Fact]
    public void Every_design_file_of_the_folder_is_offered_and_the_row_list_of_1x_is_not()
    {
        var files = Directory.GetFiles(Folder, "*.json")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => name != "OverlayEntryConfiguration_0")
            .Order(StringComparer.Ordinal);

        Assert.Equal(files, Presets.All.Select(preset => preset.Id).Order(StringComparer.Ordinal));
        Assert.Contains(Presets.All, preset => preset is { Id: "AQUALINE-GeForce-RTX", Name: "AQUALINE - GeForce RTX" });
        Assert.All(Presets.All, preset => Assert.NotNull(Presets.Find(preset.Id)));
    }

    [Fact]
    public void A_design_with_a_licence_has_it_beside_it() =>
        Assert.True(File.Exists(Path.Combine(Folder, "Slick-Overlay-LICENSE.txt")));

    [Theory]
    [InlineData("")]
    [InlineData("aqualine")]
    [InlineData("OverlayEntryConfiguration_0")]
    [InlineData("../overlay-templates/AQUALINE-GeForce-RTX")]
    public void Only_a_listed_id_names_a_design(string id) => Assert.Null(Presets.Find(id));

    [Fact]
    public void A_folder_that_is_not_there_holds_no_designs() =>
        Assert.Empty(new OverlayPresets(Path.Combine(AppContext.BaseDirectory, "nowhere")).All);

    /// <summary>
    /// The service and the designs share one vocabulary: on a machine with every reading, a shipped
    /// design finds all of its keys but the ones named above. The keys that name a sensor of one
    /// model (<c>sensor:</c>, the Panther Lake design) are not of that vocabulary.
    /// </summary>
    [Fact]
    public void Every_key_of_a_shipped_design_means_something_to_the_service()
    {
        var machine = OverlayBindingTests.FullMachine();

        var unbound = Presets.All
            .Select(preset => Presets.Find(preset.Id)!)
            .SelectMany(design => OverlayBinding
                .Create(design.Keys, machine, (FrameMetrics)~0, null)
                .UnboundKeys.Select(key => $"{design.Id}: {key}"))
            .Where(entry => !entry.Contains(": sensor:", StringComparison.Ordinal) && !NotYet.Any(key => entry.EndsWith(": " + key, StringComparison.Ordinal)))
            .ToList();

        Assert.Equal([], unbound);
    }
}
