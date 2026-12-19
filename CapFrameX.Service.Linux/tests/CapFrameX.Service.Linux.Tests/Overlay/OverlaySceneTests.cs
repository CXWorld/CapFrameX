using System.Text;
using System.Text.Json.Nodes;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Overlay.Protocol;
using CapFrameX.Service.Linux.Overlay.Scenes;
using CapFrameX.Service.Shared.Tests.Rendering;

namespace CapFrameX.Service.Linux.Tests.Overlay;

/// <summary>The scene file: a template with its pictures as pixels, read back by the test as the layer reads it.</summary>
public sealed class OverlaySceneTests
{
    private static string Png(int width, int height, int seed = 0) =>
        "data:image/png;base64," + Convert.ToBase64String(
            new TestPng(width, height, 6, 8, false, [.. Enumerable.Range(seed, width * height * 4).Select(value => value % 256)]).Encode());

    private static string Template(params string[] uris) =>
        "{\"version\":1,\"root\":{\"type\":\"canvas\",\"children\":["
        + string.Join(',', uris.Select(uri => $"{{\"type\":\"image\",\"dataUri\":\"{uri}\"}}"))
        + "]}}";

    /// <summary>The template and the pictures of a scene file, with every offset checked against the file.</summary>
    internal static (ulong Revision, JsonNode Template, List<(int Width, int Height, byte[] Pixels)> Pictures) Read(byte[] file)
    {
        // cfx_overlay_scene: magic, version, revision, template offset and size, image count.
        Assert.Equal(0x31535843u, BitConverter.ToUInt32(file, 0));
        Assert.Equal(1u, BitConverter.ToUInt32(file, 4));

        var templateOffset = (int)OverlayProtocol.Scene.TemplateOffset.ReadUInt32(file);
        var templateSize = (int)OverlayProtocol.Scene.TemplateSize.ReadUInt32(file);
        var count = (int)OverlayProtocol.Scene.ImageCount.ReadUInt32(file);
        var pictures = new List<(int, int, byte[])>();
        var end = templateOffset + templateSize;

        Assert.Equal(OverlayProtocol.Scene.Size + (count * OverlayProtocol.Image.Size), templateOffset);

        for (var index = 0; index < count; index++)
        {
            var entry = file.AsSpan(OverlayProtocol.Scene.Size + (index * OverlayProtocol.Image.Size), OverlayProtocol.Image.Size);
            var width = (int)OverlayProtocol.Image.Width.ReadUInt32(entry);
            var height = (int)OverlayProtocol.Image.Height.ReadUInt32(entry);
            var offset = (int)OverlayProtocol.Image.Offset.ReadUInt32(entry);

            Assert.True(offset >= end, "a picture lies inside what comes before it");
            end = offset + (width * height * 4);
            pictures.Add((width, height, file[offset..end]));
        }

        Assert.Equal(file.Length, end);

        return (
            OverlayProtocol.Scene.Revision.ReadUInt64(file),
            JsonNode.Parse(Encoding.UTF8.GetString(file, templateOffset, templateSize))!,
            pictures);
    }

    [Fact]
    public void A_picture_leaves_the_template_as_pixels_and_is_there_once()
    {
        var scene = OverlayScene.Build(Template(Png(3, 2), Png(5, 1, seed: 9), Png(3, 2)), 77);
        var (revision, template, pictures) = Read(scene.File);

        Assert.Equal((77ul, 2, (string?)null), (revision, scene.Pictures, scene.Problem));
        Assert.Equal(
            ["resource:0", "resource:1", "resource:0"],
            template["root"]!["children"]!.AsArray().Select(image => (string)image!["dataUri"]!));
        Assert.Equal([(3, 2), (5, 1)], pictures.Select(picture => (picture.Width, picture.Height)));
        Assert.Equal(
            new TestPng(5, 1, 6, 8, false, [.. Enumerable.Range(9, 20)]).Expected(),
            pictures[1].Pixels);
    }

    [Fact]
    public void A_picture_that_cannot_be_read_is_missing_and_the_rest_is_shown()
    {
        string[] broken =
        [
            "data:image/jpeg;base64,/9j/4AAQ",
            "data:image/png;base64,###",
            "data:image/png;base64,AAAA",
            "file:///etc/passwd",
            "",
        ];

        foreach (var uri in broken)
        {
            var scene = OverlayScene.Build(Template(uri, Png(3, 2)), 1);
            var (_, _, pictures) = Read(scene.File);

            Assert.NotNull(scene.Problem);
            Assert.Equal((1, 1), (pictures[0].Width, pictures[0].Height));
            Assert.Equal([0, 0, 0, 0], pictures[0].Pixels);
            Assert.Equal((3, 2), (pictures[1].Width, pictures[1].Height));
        }
    }

    [Fact]
    public void A_template_the_layer_would_refuse_is_refused_here()
    {
        Assert.Throws<OverlaySceneException>(() => OverlayScene.Build("", 1));
        Assert.Throws<OverlaySceneException>(() => OverlayScene.Build("null", 1));
        Assert.Throws<OverlaySceneException>(() => OverlayScene.Build("{\"a\":1,\"a\":2}", 1));
        Assert.Throws<OverlaySceneException>(() => OverlayScene.Build("{\"text\":\"" + new string('x', OverlayProtocol.MaxTemplate) + "\"}", 1));
        Assert.Throws<OverlaySceneException>(
            () => OverlayScene.Build(Template([.. Enumerable.Range(0, OverlayProtocol.MaxImages + 1).Select(seed => Png(1, 1, seed))]), 1));
    }

    [Fact]
    public void Only_an_image_widget_has_a_picture()
    {
        var scene = OverlayScene.Build("""{"root":{"type":"text","dataUri":"x","children":[{"type":"image"},{"type":"image","dataUri":5}]}}""", 1);

        Assert.Equal(0, scene.Pictures);
        Assert.Equal("x", (string)Read(scene.File).Template["root"]!["dataUri"]!);
    }

    [Fact]
    public void Every_shipped_design_is_a_scene_with_all_of_its_pictures()
    {
        var presets = new OverlayPresets(Path.Combine(AppContext.BaseDirectory, OverlayPresets.FolderName));

        Assert.Equal(41, presets.All.Count);
        Assert.All(presets.All, preset =>
        {
            var scene = OverlayScene.Build(presets.Find(preset.Id)!.TemplateJson, 1);
            var (_, template, pictures) = Read(scene.File);

            Assert.Null(scene.Problem);
            Assert.Equal(scene.Pictures, pictures.Count);
            Assert.DoesNotContain("data:image", template.ToJsonString());
            Assert.True(scene.File.Length <= OverlayProtocol.MaxScene);
        });
    }
}
