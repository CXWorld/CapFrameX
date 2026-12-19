using System.Globalization;
using System.Text.Json;
using System.Windows;
using CapFrameX.OSD.Controls;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.OverlayEditor;

namespace CapFrameX.EditorParity;

/// <summary>Where something lands, and the lines that say why there; none where the window does not tell.</summary>
internal sealed record Landing(Rect Frame, string? Guides)
{
    public Landing(Rect frame, IEnumerable<OsdSnapGuide> guides)
        : this(frame, string.Join("; ", guides.Select(guide =>
            Line(guide.Kind == OsdSnapGuideKind.Distance, guide.From.X, guide.From.Y, guide.To.X, guide.To.Y))))
    {
    }

    public Landing(OverlaySnapDto landing)
        : this(
            new Rect(landing.Frame.X, landing.Frame.Y, landing.Frame.Width, landing.Frame.Height),
            string.Join("; ", landing.Guides.Select(guide => Line(guide.Distance, guide.X1, guide.Y1, guide.X2, guide.Y2))))
    {
    }

    /// <summary>What the two say differently; <c>null</c> when nothing.</summary>
    public string? DifferenceTo(Landing service) =>
        Frame != service.Frame ? $"lands at {Frame}, in the service at {service.Frame}"
        : Guides is not null && Guides != service.Guides ? $"the guides are\n  {Guides}\nand in the service\n  {service.Guides}"
        : null;

    private static string Line(bool distance, double x1, double y1, double x2, double y2) =>
        string.Create(CultureInfo.InvariantCulture, $"{(distance ? "distance" : "line")} {x1:R},{y1:R} {x2:R},{y2:R}");
}

/// <summary>The editing session of the service, without the API around it.</summary>
internal sealed class ServiceSession
{
    private readonly EditingSession _session;

    public ServiceSession(string json, IReadOnlyList<OsdTelemetrySource> sources, IReadOnlyList<OsdSourceGroup> groups)
    {
        // Without a renderer: what it refuses is asked for where it matters (DesignerWindow.Draws).
        _session = EditingSession.OpenAsync("parity", json, renderer: null, CancellationToken.None).GetAwaiter().GetResult();
        _session.SetSources(new OverlaySourcesResponse(
            [.. sources.Select(source => new OverlaySourceDto(source.Key, source.Name, source.Unit ?? string.Empty, source.Category ?? string.Empty, null, source.IsText, source.IsAvailable))],
            [.. groups.SelectMany(group => TypesOf(group).Prepend(null).Select(type => new OverlaySourceGroupDto(
                KeyOf(group, type),
                group.Name,
                group.Unit,
                [.. group.Sources
                    .Where(member => type is null || member.CoreType == type)
                    .Select(member => new OverlaySourceGroupMemberDto(member.Key, member.Name, member.CoreType, member.CoreIndex ?? 0, member.ThreadIndex))])))]));
    }

    /// <summary>The types of cores a group can be narrowed to; none where they are all of one.</summary>
    public static IReadOnlyList<string?> TypesOf(OsdSourceGroup group) =>
        group.Sources.Select(source => source.CoreType).Distinct().ToArray() is { Length: > 1 } types ? types : [];

    /// <summary>What a tile with the readings of a group, or of one type of its cores, names them.</summary>
    public static string KeyOf(OsdSourceGroup group, string? coreType) => coreType is null ? group.Key : $"{group.Key}|{coreType}";

    /// <summary>Brings a design whose tiles the next edit adds; says why not where it is none.</summary>
    public void Bring(string id, string json) => _session.AddOtherAsync(id, json).GetAwaiter().GetResult();

    /// <summary>The picture of a tile nobody has chosen one for.</summary>
    public static string Grey => EditingSession.Placeholder;

    /// <summary>The design as it would be saved.</summary>
    public string Json => _session.Json;

    /// <summary>Does it; says why not where it is refused.</summary>
    public string? Edit(OverlayEditOperation operation) => _session.EditAsync([operation]).GetAwaiter().GetResult();

    /// <summary>Says where something lands; <c>null</c> with the reason where it is refused.</summary>
    public Landing? Snap(OverlaySnapRequest request, out string? refusal)
    {
        try
        {
            refusal = null;

            return new Landing(_session.Snap(request));
        }
        catch (EditRefusedException exception)
        {
            refusal = exception.Message;

            return null;
        }
    }

    /// <summary>A change of one field.</summary>
    public static OverlayEditOperation Update(string path, string field, object? value) =>
        new(OverlayEditOperations.UpdateTile, path, Values: Values(field, value));

    /// <summary>The values of an operation that changes one.</summary>
    public static Dictionary<string, JsonElement> Values(string field, object? value) => new() { [field] = JsonSerializer.SerializeToElement(value) };
}
