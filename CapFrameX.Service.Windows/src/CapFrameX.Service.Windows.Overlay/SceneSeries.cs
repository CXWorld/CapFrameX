#nullable enable

using System;
using System.Text.Json;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>What the charts of a scene draw of the frames; 1.9's reading of a design (<c>OverlayRuntimeDesign.Parse</c>).</summary>
/// <param name="FrameTimes">Frame times, or frame rates made of them.</param>
/// <param name="DisplayTimes">
/// Times on the display: a chart of them, or a line or a stutter threshold in one. Only PresentMon knows them.
/// </param>
internal readonly record struct SceneSeries(bool FrameTimes, bool DisplayTimes)
{
    /// <summary>Reads a scene.</summary>
    public static SceneSeries Of(JsonElement scene) =>
        scene.ValueKind == JsonValueKind.Object && scene.TryGetProperty("root", out var root) ? In(root) : default;

    private static SceneSeries In(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            return default;
        }

        var found = default(SceneSeries);

        if (Text(node, "type") == "chart")
        {
            found = Named(Text(node, "series")).And(InEach(node, "lines", static line => Named(Text(line, "series"))));
        }

        return found.And(InEach(node, "children", In));
    }

    private static SceneSeries Named(string? series) =>
        new(series is "frametimes" or "framerates" or "framespersecond", series is "displaytimes");

    private SceneSeries And(SceneSeries other) => new(FrameTimes || other.FrameTimes, DisplayTimes || other.DisplayTimes);

    private static string? Text(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static SceneSeries InEach(JsonElement node, string name, Func<JsonElement, SceneSeries> read)
    {
        var found = default(SceneSeries);

        if (node.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                found = found.And(read(item));
            }
        }

        return found;
    }
}
