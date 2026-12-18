using System.Buffers.Text;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Rendering;

/// <summary>
/// A template as the renderer takes it: its pictures as pixels beside it, named by number where they
/// were embedded.
/// </summary>
/// <param name="Json">The template, UTF-8.</param>
/// <param name="Pictures">The pictures, by the number the template names them with.</param>
/// <param name="Problem">A picture that could not be decoded, in words; nothing is shown in its place.</param>
public sealed record OverlayTemplate(byte[] Json, IReadOnlyList<OverlayPicture> Pictures, string? Problem)
{
    /// <summary>The most different pictures a template may have.</summary>
    public const int MaximumPictures = 64;

    /// <summary>The most bytes the renderer reads, the pictures apart.</summary>
    public const int MaximumSize = 1024 * 1024;

    private const string ResourcePrefix = "resource:";
    private const string PngPrefix = "data:image/png;base64,";
    private const int MaximumEncodedPicture = 512 * 1024;
    private const long MaximumPixelBytes = 64L * 1024 * 1024;

    private static readonly OverlayPicture Nothing = new(1, 1, new byte[4]);

    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Reads a template.</summary>
    /// <param name="templateJson">The template, with its pictures as data URIs.</param>
    /// <exception cref="OverlaySceneException">It is not a template, or it is larger than the renderer accepts.</exception>
    public static OverlayTemplate Read(string templateJson)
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

        if (template.Length > MaximumSize)
        {
            throw new OverlaySceneException(
                $"The overlay design has {template.Length / 1024} KB without its pictures; the overlay takes {MaximumSize / 1024} KB.");
        }

        return new OverlayTemplate(template, pictures, problem);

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

            if (pictures.Count == MaximumPictures)
            {
                throw new OverlaySceneException($"The overlay design has more than {MaximumPictures} different pictures.");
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
}
