using System.Buffers.Text;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Overlay.Protocol;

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
    private const string ResourcePrefix = "resource:";
    private const string PngPrefix = "data:image/png;base64,";
    private const int MaximumEncodedPicture = 512 * 1024;
    private const long MaximumPixelBytes = 64L * 1024 * 1024;

    private static readonly OverlayPicture Nothing = new(1, 1, new byte[4]);

    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Builds the scene of a template: decodes the pictures it embeds and names them by number.</summary>
    /// <param name="templateJson">The renderer's template, with its pictures as data URIs.</param>
    /// <param name="revision">The scene's number.</param>
    /// <exception cref="OverlaySceneException">It is not a template, or it is larger than the layer accepts.</exception>
    public static OverlayScene Build(string templateJson, ulong revision)
    {
        JsonNode document;

        try
        {
            document = JsonNode.Parse(templateJson, documentOptions: new JsonDocumentOptions { MaxDepth = 96, AllowDuplicateProperties = false })
                ?? throw new OverlaySceneException("The overlay design is empty.");
        }
        catch (JsonException exception)
        {
            throw new OverlaySceneException($"The overlay design is damaged: {exception.Message}", exception);
        }

        var pictures = new List<OverlayPicture>();
        var known = new Dictionary<string, int>(StringComparer.Ordinal);
        string? problem = null;

        Extract(document);

        var template = Encoding.UTF8.GetBytes(document.ToJsonString(Compact));

        if (template.Length > OverlayProtocol.MaxTemplate)
        {
            throw new OverlaySceneException(
                $"The overlay design has {template.Length / 1024} KB without its pictures; the overlay takes {OverlayProtocol.MaxTemplate / 1024} KB.");
        }

        return new OverlayScene(revision, Write(template, pictures, revision), pictures.Count, problem);

        void Extract(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject widget:
                    if (widget["type"] is JsonValue type && type.TryGetValue<string>(out var name) && name == "image"
                        && widget["dataUri"] is JsonValue value && value.TryGetValue<string>(out var uri))
                    {
                        widget["dataUri"] = ResourcePrefix + Number(uri);
                    }

                    foreach (var (_, child) in widget)
                    {
                        Extract(child);
                    }

                    break;

                case JsonArray items:
                    foreach (var item in items)
                    {
                        Extract(item);
                    }

                    break;
            }
        }

        int Number(string uri)
        {
            if (known.TryGetValue(uri, out var number))
            {
                return number;
            }

            if (pictures.Count == OverlayProtocol.MaxImages)
            {
                throw new OverlaySceneException($"The overlay design has more than {OverlayProtocol.MaxImages} different pictures.");
            }

            OverlayPicture picture;

            try
            {
                picture = Decode(uri);
            }
            catch (InvalidDataException exception)
            {
                // The rest of the design is still worth showing.
                problem ??= $"A picture of the design cannot be shown: {exception.Message}";
                picture = Nothing;
            }

            pictures.Add(picture);

            if (pictures.Sum(entry => (long)entry.Pixels.Length) > MaximumPixelBytes)
            {
                throw new OverlaySceneException("The pictures of the overlay design are too large together.");
            }

            return known[uri] = pictures.Count - 1;
        }
    }

    private static OverlayPicture Decode(string uri)
    {
        if (!uri.StartsWith(PngPrefix, StringComparison.Ordinal))
        {
            throw new InvalidDataException("It is not an embedded PNG.");
        }

        var encoded = uri.AsSpan(PngPrefix.Length);

        if (encoded.Length / 4 * 3 > MaximumEncodedPicture + 3)
        {
            throw new InvalidDataException($"It is larger than {MaximumEncodedPicture / 1024} KB.");
        }

        var data = new byte[Base64.GetMaxDecodedFromUtf8Length(encoded.Length)];

        return Convert.TryFromBase64Chars(encoded, data, out var length)
            ? PngDecoder.Decode(data.AsSpan(0, length))
            : throw new InvalidDataException("Its data is damaged.");
    }

    private static byte[] Write(byte[] template, List<OverlayPicture> pictures, ulong revision)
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
