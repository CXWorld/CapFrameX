#nullable enable

using System.ComponentModel;
using CapFrameX.Mcp.Attributes;
using CapFrameX.Mcp.Tools;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Application.SystemInfo;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Core.Capabilities;
using Newtonsoft.Json.Linq;

namespace CapFrameX.Service.Mcp.Tools;

/// <summary>The PC, the settings, and what this service can do here.</summary>
/// <param name="settings">The settings.</param>
/// <param name="system">The PC.</param>
/// <param name="capabilities">What works, and why something does not.</param>
/// <param name="capture">The capture, whose last problems are part of a diagnosis.</param>
[McpServerToolType]
internal sealed class ServiceTools(SettingsStore settings, SystemInformation system, IEnumerable<ICapabilitySource> capabilities, CaptureOrchestrator capture)
{
    [McpServerTool(Name = "cfx_get_current_system", ReadOnly = true,
        Description = "Returns the PC as CapFrameX sees it now: processor, graphics card and driver, memory, mainboard, operating system, and where they are known "
            + "resizable BAR, hardware-accelerated GPU scheduling and the game mode of Windows. Compare it with the snapshot in a record (cfx_get_record, cfx_detect_system_drift).")]
    public async Task<string> GetCurrentSystem() => Answer.Of((await system.LookAsync()).Description);

    [McpServerTool(Name = "cfx_diagnose_general", ReadOnly = true,
        Description = "Says what of CapFrameX works on this PC and why something does not (captures, overlay, sensors, power measurement, hotkeys), and what the capture reported last. "
            + "Use it first when a capture did not happen, values are missing or the overlay does not show.")]
    public string Diagnose()
    {
        var all = capabilities.SelectMany(source => source.GetCapabilities()).ToArray();

        return Answer.Of(new
        {
            notWorking = all.Where(capability => capability.Reason is not null),
            working = all.Where(capability => capability.Reason is null).Select(capability => capability.Name),
            captureProblems = capture.Log.Where(entry => entry.Level is not "info").OrderByDescending(entry => entry.At).Take(10),
        });
    }

    [McpServerTool(Name = "cfx_get_config", ReadOnly = true,
        Description = "Returns the settings of CapFrameX by section: analysis, paths, sensors, report, capture, aggregation, comparison, overlay, updates, power and others. "
            + "'section' scopes the answer to one of them.")]
    public string GetConfig([Description("Optional name of one section, e.g. 'capture' or 'overlay'.")] string? section = null)
    {
        // A client that read the token here would carry it into its own logs.
        var current = System.Text.Json.Nodes.JsonNode.Parse(Answer.Of(settings.Current with { Mcp = null }))!.AsObject();

        return string.IsNullOrWhiteSpace(section) ? current.ToJsonString()
            : current.FirstOrDefault(part => string.Equals(part.Key, section, StringComparison.OrdinalIgnoreCase)) is { Value: { } found } ? found.ToJsonString()
            : throw new ArgumentException($"There is no section '{section}'. Sections: {string.Join(", ", current.Select(part => part.Key))}.");
    }

    [McpServerTool(Name = "cfx_set_config",
        Description = "Changes settings. Pass a JSON object in the form cfx_get_config returns, with only what is to change, for example "
            + "{\"capture\":{\"captureTimeSeconds\":30}}. All of it is applied or, with one wrong value, nothing. Returns the settings of the changed sections. "
            + "Not possible here: where captures are stored, and the MCP server's own settings.")]
    public async Task<string> SetConfig([Description("The changes, by section.")] JObject changes)
    {
        ArgumentNullException.ThrowIfNull(changes);

        var patch = Answer.Read<AppSettingsPatch>(changes.ToString(Newtonsoft.Json.Formatting.None), nameof(changes));

        if (patch.Paths is not null || patch.Mcp is not null)
        {
            throw new ArgumentException("The capture folder and the MCP server are changed in CapFrameX itself.");
        }

        var change = await settings.ApplyAsync(patch);

        if (!change.IsValid)
        {
            throw new ArgumentException(string.Join(" ", change.Errors));
        }

        var asked = changes.Properties().Select(part => part.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var now = System.Text.Json.Nodes.JsonNode.Parse(Answer.Of(change.Settings with { Mcp = null }))!.AsObject();

        foreach (var other in now.Select(part => part.Key).Where(key => !asked.Contains(key)).ToArray())
        {
            now.Remove(other);
        }

        return now.ToJsonString();
    }
}

/// <summary>Changes to records.</summary>
/// <param name="store">Changes them.</param>
/// <param name="records">Reads them.</param>
[McpServerToolType]
internal sealed class RecordChangeTools(RecordStore store, RecordTools records)
{
    [McpServerTool(Name = "cfx_set_record_comment",
        Description = "Updates the comment of a record. Nothing else in it changes. Use to annotate records, e.g. 'before driver upgrade', 'baseline', 'with VRR off'.")]
    public async Task<SetRecordCommentResult> SetRecordComment(
        [Description("Record id from cfx_list_records")] string id,
        [Description("New comment. Empty clears it.")] string? comment)
    {
        var before = records.GetRecord(id).Comment;
        var change = await store.EditAsync(Guid.Parse(id), new RecordEdit(Comment: comment ?? string.Empty));

        return change.IsSuccess
            ? new SetRecordCommentResult { Id = id, OldComment = before, NewComment = comment ?? string.Empty }
            : throw new InvalidOperationException(change.Error ?? "The record could not be changed.");
    }
}

/// <summary>What the next record holds of the sensors.</summary>
/// <param name="sensors">The sensors.</param>
/// <param name="settings">Which of them captures log.</param>
[McpServerToolType]
internal sealed class LoggedSensorTools(SensorHub sensors, SettingsStore settings)
{
    [McpServerTool(Name = "cfx_set_logged_sensors",
        Description = "Chooses which sensors captures log. Use cfx_get_logged_sensors first to get valid identifiers. The choice is kept and holds for future captures.")]
    public async Task<SetLoggedSensorsResult> SetLoggedSensors(
        [Description("Sensor identifiers. Use cfx_get_logged_sensors.sensors[].identifier.")] string[] identifiers,
        [Description("true = captures log them, false = they do not.")] bool selected = true)
    {
        if (identifiers is not { Length: > 0 })
        {
            throw new ArgumentException("identifiers must contain at least one entry.");
        }

        var known = (await sensors.GetSensorsAsync()).Select(sensor => sensor.Id).ToHashSet(StringComparer.Ordinal);
        var (applied, missing) = (identifiers.Where(known.Contains).Distinct().ToList(), identifiers.Where(id => !known.Contains(id)).ToList());

        if (applied.Count > 0)
        {
            var change = await settings.ApplyAsync(new AppSettingsPatch(Sensors: new SensorSettingsPatch(Logged: applied.ToDictionary(id => id, _ => selected))));

            if (!change.IsValid)
            {
                throw new InvalidOperationException(string.Join(" ", change.Errors));
            }
        }

        return new SetLoggedSensorsResult { Selected = selected, Applied = applied, Missing = missing };
    }
}
