using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Overlay.Protocol;
using CapFrameX.Service.Rendering;

namespace CapFrameX.Service.Linux.Overlay.Scenes;

/// <summary>
/// A scene as it goes to the daemon and, unchanged, into the layer: the template, and its pictures
/// as pixels (<c>cfx_overlay_scene</c>).
/// </summary>
/// <param name="Revision">The scene's number.</param>
/// <param name="File">The scene file.</param>
/// <param name="Pictures">How many pictures it has.</param>
/// <param name="Problem">A picture that could not be decoded, in words; the scene shows nothing in its place.</param>
public sealed record OverlayScene(ulong Revision, byte[] File, int Pictures, string? Problem)
{
    /// <summary>Builds the scene of a template: decodes the pictures it embeds and names them by number.</summary>
    /// <param name="templateJson">The renderer's template, with its pictures as data URIs.</param>
    /// <param name="revision">The scene's number.</param>
    /// <exception cref="OverlaySceneException">It is not a template, or it is larger than the layer accepts.</exception>
    public static OverlayScene Build(string templateJson, ulong revision)
    {
        var template = OverlayTemplate.Read(templateJson);

        return new OverlayScene(revision, Write(template.Json, template.Pictures, revision), template.Pictures.Count, template.Problem);
    }

    private static byte[] Write(byte[] template, IReadOnlyList<OverlayPicture> pictures, ulong revision)
    {
        var templateOffset = OverlayProtocol.Scene.Size + (pictures.Count * OverlayProtocol.Image.Size);

        // The pixels behind the template, aligned for whoever reads them in words.
        var end = templateOffset + template.Length;
        var pixels = pictures.Count > 0 ? (end + 15) / 16 * 16 : end;
        var size = pixels + pictures.Sum(picture => picture.Pixels.Length);

        var file = new byte[size];

        OverlayProtocol.Scene.Magic.Write(file, OverlayProtocol.SceneMagic);
        OverlayProtocol.Scene.OverlayVersion.Write(file, OverlayProtocol.Version);
        OverlayProtocol.Scene.Revision.Write(file, revision);
        OverlayProtocol.Scene.TemplateOffset.Write(file, (uint)templateOffset);
        OverlayProtocol.Scene.TemplateSize.Write(file, (uint)template.Length);
        OverlayProtocol.Scene.ImageCount.Write(file, (uint)pictures.Count);
        template.CopyTo(file, templateOffset);

        var offset = pixels;

        for (var index = 0; index < pictures.Count; index++)
        {
            var entry = file.AsSpan(OverlayProtocol.Scene.Size + (index * OverlayProtocol.Image.Size), OverlayProtocol.Image.Size);
            var picture = pictures[index];

            OverlayProtocol.Image.Width.Write(entry, (uint)picture.Width);
            OverlayProtocol.Image.Height.Write(entry, (uint)picture.Height);
            OverlayProtocol.Image.Offset.Write(entry, (uint)offset);
            picture.Pixels.CopyTo(file, offset);
            offset += picture.Pixels.Length;
        }

        return file;
    }
}
