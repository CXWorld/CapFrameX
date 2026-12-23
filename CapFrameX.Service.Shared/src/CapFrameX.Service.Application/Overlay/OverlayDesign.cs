using System.Text.Json;
using System.Text.Json.Nodes;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>
/// An overlay design as the service runs it: the template for the renderer, and what it asks for.
/// </summary>
/// <remarks>
/// The file is what CapFrameX's designer saves: the renderer's template with the designer's own data
/// beside it. The renderer gets the template alone. What CapFrameX 1.x reads in
/// <c>OverlayRuntimeDesign</c> is read here from the same members. Its corner and margins are not read, as
/// in 1.x: size and place are settings of the user's (<see cref="IOverlaySettings"/>).
/// </remarks>
public sealed class OverlayDesign
{
    /// <summary>The most widgets a design may have, as in CapFrameX 1.x.</summary>
    public const int MaximumWidgets = 512;

    private const int MaximumDepth = 32;
    private const int MaximumKeyBytes = 2048;

    private OverlayDesign(
        string id, string name, string templateJson, IReadOnlyList<string> keys, bool fullWidth, string? edge, OverlayPixelShift? pixelShift, string? sourceJson)
    {
        Id = id;
        Name = name;
        TemplateJson = templateJson;
        Keys = keys;
        FullWidth = fullWidth;
        Edge = edge;
        PixelShift = pixelShift;
        SourceJson = sourceJson;
    }

    /// <summary>The design's identity.</summary>
    public string Id { get; }

    /// <summary>Its name.</summary>
    public string Name { get; }

    /// <summary>The renderer's template.</summary>
    public string TemplateJson { get; }

    /// <summary>The keys its widgets read, each once, sorted.</summary>
    public IReadOnlyList<string> Keys { get; }

    /// <summary>Whether it spans the picture between the left and the right margin.</summary>
    public bool FullWidth { get; }

    /// <summary>
    /// The edge a full-width design sits at whatever the user's corner, <c>top</c> or <c>bottom</c>;
    /// <c>null</c> where it follows the corner.
    /// </summary>
    public string? Edge { get; }

    /// <summary>How it wants to be moved to spare an OLED screen; <c>null</c> where it does not.</summary>
    public OverlayPixelShift? PixelShift { get; }

    /// <summary>
    /// The file, where the design has groups of CPU cores: how many there are is up to the processor it is shown for
    /// (<see cref="OverlayShownDesigns"/>). <c>null</c> for any other design, which is the same everywhere.
    /// </summary>
    internal string? SourceJson { get; }

    /// <summary>Reads a design.</summary>
    /// <param name="id">Its identity.</param>
    /// <param name="json">The saved file.</param>
    /// <exception cref="OverlaySceneException">It is not a design.</exception>
    public static OverlayDesign Parse(string id, string json)
    {
        JsonObject document;

        try
        {
            document = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 96, AllowDuplicateProperties = false }) as JsonObject
                ?? throw new OverlaySceneException("The file is not an overlay design.");
        }
        catch (JsonException exception)
        {
            throw new OverlaySceneException($"The file is not an overlay design: {exception.Message}", exception);
        }

        if (Number(document["version"]) != 1 || document["root"] is not JsonObject root)
        {
            throw new OverlaySceneException("The file is not an overlay design of a version this service knows.");
        }

        var keys = new SortedSet<string>(StringComparer.Ordinal);
        var widgets = 0;
        var hasCores = false;

        Inspect(root, 0, ref widgets, ref hasCores, keys);

        var name = Text(document["name"]) is { Length: > 0 } named ? named : id;

        // The designer's data, and the pixel orbit, which is the host's to apply.
        var pixelShift = OverlayPixelShift.Read(document["pixelShift"]);

        RemoveDesignerData(document);
        document.Remove("pixelShift");

        var fullWidth = document["fullWidth"] is JsonValue spans && spans.TryGetValue<bool>(out var full) && full;
        var edge = fullWidth && Text(document["edge"]) is "top" or "bottom" ? Text(document["edge"]) : null;

        return new OverlayDesign(id, name, document.ToJsonString(Compact), [.. keys], fullWidth, edge, pixelShift, hasCores ? json : null);
    }

    private static void Inspect(JsonObject widget, int depth, ref int widgets, ref bool hasCores, SortedSet<string> keys)
    {
        if (depth > MaximumDepth || ++widgets > MaximumWidgets)
        {
            throw new OverlaySceneException($"The design has more than {MaximumWidgets} widgets, or they are nested too deep.");
        }

        AddKey(widget["key"], keys);
        AddKey(widget["secondaryKey"], keys);

        hasCores |= widget["editor"] is JsonObject tile && Text(tile["groupKey"])?.StartsWith("role:", StringComparison.Ordinal) == true;

        // A heatmap reads one key per cell.
        if (widget["keys"] is JsonArray cells)
        {
            foreach (var cell in cells)
            {
                AddKey(cell, keys);
            }
        }

        if (widget["children"] is JsonArray children)
        {
            foreach (var child in children)
            {
                Inspect(
                    child as JsonObject ?? throw new OverlaySceneException("A widget of the design is not one."),
                    depth + 1,
                    ref widgets,
                    ref hasCores,
                    keys);
            }
        }
    }

    private static void AddKey(JsonNode? node, SortedSet<string> keys)
    {
        if (Text(node) is not { Length: > 0 } key)
        {
            return;
        }

        if (key.Contains('\0') || System.Text.Encoding.UTF8.GetByteCount(key) > MaximumKeyBytes)
        {
            throw new OverlaySceneException("The design names a reading the renderer cannot take.");
        }

        keys.Add(key);
    }

    private static void RemoveDesignerData(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject item:
                item.Remove("editor");

                foreach (var (_, value) in item)
                {
                    RemoveDesignerData(value);
                }

                break;

            case JsonArray items:
                foreach (var value in items)
                {
                    RemoveDesignerData(value);
                }

                break;
        }
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static double? Number(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<double>(out var number) ? number : null;

    private static readonly JsonSerializerOptions Compact = new()
    {
        // The renderer reads UTF-8; escaping what is not ASCII only makes the text longer.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
