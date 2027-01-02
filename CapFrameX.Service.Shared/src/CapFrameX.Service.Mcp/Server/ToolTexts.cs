#nullable enable

using Newtonsoft.Json.Linq;

namespace CapFrameX.Service.Mcp.Server;

/// <summary>Says for this service what the descriptions of 1.9's tools say for that program.</summary>
/// <remarks>There a record is a file, the display times can be the default of every number, and an overlay without a design shows rows of text.</remarks>
internal static class ToolTexts
{
    // A tool can be asked to open the editor, which is a page of the window here.
    private const string EditorParameter = "openInEditor";

    private static readonly (string Of1, string Here)[] Texts =
    [
        (" (absolute file paths)", string.Empty),
        (" (absolute file path)", string.Empty),
        (" (absolute path)", string.Empty),
        ("follows AppSettings.UseDisplayChangeMetrics by default (matches Analysis tab)", "is the time between presents by default"),
        ("follows AppSettings.UseDisplayChangeMetrics (matches the Analysis tab)", "is the time between presents"),
        ("follows AppSettings.UseDisplayChangeMetrics by default — important for Frame Generation captures, where", "is the time between presents by default. For Frame Generation captures set useDisplayChangeMetrics = true: there"),
        ("Override with useDisplayChangeMetrics if needed.", string.Empty),
        ("follows AppSettings.UseDisplayChangeMetrics by default", "is the time between presents by default"),
        ("omit = follow AppSettings.UseDisplayChangeMetrics", "omit = present times"),
        (" Requires the in-game or hook-free renderer; with RTSS or Off selected, change the renderer with cfx_set_osd_options first.",
            " cfx_get_config and cfx_set_config with the section 'overlay' hold its way to the screen, place and size."),
        (" (needs the in-game or hook-free renderer)", string.Empty),
        ("Returns the CapFrameX OSD from the tile profile to the classic row overlay. Visibility and renderer stay unchanged.", "Takes the overlay off the screen. The profile stays."),
        ("The last profile cannot be deleted; deleting the active profile returns the OSD to the classic row overlay.", "Deleting the active profile takes the overlay off the screen."),
        (", whether a tile profile can be activated with the selected renderer, and the state of the tile editor window (open profile, unsaved changes)",
            ", whether there can be an overlay here, and what is open in the editor (profile, unsaved changes)"),
        (" The editor reloads the profile when it has no unsaved changes, and an active", " An active"),
        ("container, classicRows, runHistory", "container, runHistory"),
        (" Sensors of a mainboard's embedded controller have no value unless the overlay, a running capture or the active tile profile uses them.", string.Empty),
    ];

    /// <summary>A description as it holds here.</summary>
    public static string Of(string description) => Texts.Aggregate(description, (text, change) => text.Replace(change.Of1, change.Here, StringComparison.Ordinal)).TrimEnd();

    /// <summary>The parameters of a tool as they hold here.</summary>
    public static JObject Of(JObject schema)
    {
        foreach (var description in schema.Descendants().OfType<JProperty>().Where(property => property is { Name: "description", Value.Type: JTokenType.String }))
        {
            description.Value = Of((string)description.Value!);
        }

        (schema["properties"] as JObject)?.Remove(EditorParameter);

        return schema;
    }
}
