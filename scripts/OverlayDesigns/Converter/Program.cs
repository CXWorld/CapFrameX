using System.IO;
using System.Text.Json;
using CapFrameX.OSD.Controls;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Rendering;
using CapFrameX.View.OverlayDesignAuthoring;
using Newtonsoft.Json.Linq;

/// <summary>
/// Turns tile documents into design files as CapFrameX 1.9's designer saves them, and designs into tile documents.
/// </summary>
/// <remarks>
/// <code>
/// extract &lt;templates&gt; &lt;folder&gt;      every design of a folder as &lt;id&gt;.doc.json
/// build &lt;folder&gt; [id ...]           every &lt;id&gt;.tile.json as &lt;id&gt;.json, with pictures at 100 and 200 %
/// </code>
/// The designs are built, checked and written by 1.9's own classes, so its designer imports them.
/// </remarks>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args) => args switch
    {
        ["extract", var from, var to] => Extract(from, to),
        ["build", var folder, .. var ids] => Build(folder, ids),
        _ => throw new ArgumentException("extract <templates> <folder> | build <folder> [id ...]"),
    };

    private static int Extract(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from, "*.json"))
        {
            var json = File.ReadAllText(file);

            // The folder also holds the row list of 1.x.
            if (JToken.Parse(json) is JObject { } design && design.ContainsKey("root"))
            {
                File.WriteAllText(
                    Path.Combine(to, Path.GetFileNameWithoutExtension(file) + ".doc.json"),
                    OverlayTileDocument.ToJson(OsdDesignDocument.FromJson(json)).ToString());
            }
        }

        return 0;
    }

    private static int Build(string folder, string[] ids)
    {
        var library = Environment.GetEnvironmentVariable("CFX_OSD_PREVIEW_LIBRARY")
            ?? Path.Combine(AppContext.BaseDirectory, "cfx_osd_core.dll");
        var empty = Directory.CreateTempSubdirectory("cfx-designs").FullName;
        using var renderer = new OverlayPreviewRenderer(library);
        var presets = new OverlayPresets(empty);
        var previews = new OverlayPreviews(presets, new OverlayProfiles(new Paths(empty), presets, new NoEvents()), new AnalysisSettings(), renderer);
        var refused = 0;

        foreach (var file in Directory.GetFiles(folder, "*.tile.json").Order(StringComparer.Ordinal))
        {
            var id = Path.GetFileName(file)[..^".tile.json".Length];

            if (ids.Length > 0 && !ids.Contains(id))
            {
                continue;
            }

            try
            {
                var document = JObject.Parse(File.ReadAllText(file));
                var picture = (JObject)document["_render"]!;
                document.Remove("_render");

                var design = OverlayTileDocument.FromJson(document, (string)picture["name"]!, []);

                // Once more through the designer's own reader: the form it saves.
                var json = OsdDesignDocument.FromJson(design.ToJson()).ToJson();
                File.WriteAllText(Path.Combine(folder, id + ".json"), json);

                Draw(previews, json, JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(picture["values"]!.ToString())!, Path.Combine(folder, id));
                Console.WriteLine($"{id}: {json.Length / 1024} KB");
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                Console.WriteLine($"{id}: {exception.Message}");
                refused++;
            }
        }

        Directory.Delete(empty, recursive: true);

        return refused == 0 ? 0 : 1;
    }

    private static void Draw(OverlayPreviews previews, string json, Dictionary<string, JsonElement> values, string path)
    {
        using var design = JsonDocument.Parse(json);

        foreach (var zoom in new[] { 100, 200 })
        {
            var outcome = previews.RenderAsync(new OverlayPreviewRequest(Design: design.RootElement, ZoomPercent: zoom, Time: 3, Values: values)).GetAwaiter().GetResult();

            File.WriteAllBytes($"{path}@{zoom}.png", (outcome.Value ?? throw new InvalidOperationException(outcome.Error)).Png);
        }
    }

    private sealed class Paths(string root) : IAppPaths
    {
        public string ConfigurationDirectory => root;

        public string DataDirectory => root;

        public string CaptureDirectory => root;

        public string LogDirectory => root;

        public string RuntimeDirectory => root;

        public bool IsPortable => false;
    }

    private sealed class NoEvents : IBridgeEventPublisher
    {
        public void Publish(string type, object payload, int version = 1)
        {
        }
    }
}
