using System.Text.Json;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Overlay.Rows;
using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Capabilities;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>What became of a question for a preview.</summary>
public enum OverlayPreviewStatus
{
    /// <summary>There is one.</summary>
    Ok,

    /// <summary>There is no design of that id.</summary>
    NotFound,

    /// <summary>The design or a number cannot be used.</summary>
    Invalid,

    /// <summary>This service has no renderer for it.</summary>
    Unavailable,
}

/// <summary>An answer, or why there is none.</summary>
/// <param name="Status">What became of the question.</param>
/// <param name="Value">The answer.</param>
/// <param name="Error">Why there is none, phrased for a user.</param>
public readonly record struct OverlayPreviewOutcome<T>(OverlayPreviewStatus Status, T? Value = default, string? Error = null)
{
    /// <summary>The game whose frames a live preview shows; <c>null</c> without one, and for any other preview.</summary>
    public string? Game { get; init; }
}

/// <summary>
/// Pictures of overlay designs: a shipped one, a profile, or one an editor has open and nobody saved.
/// </summary>
/// <remarks>
/// They show sample readings (<see cref="OverlaySampleData"/>), for which no sensor is read and no game is needed, or what
/// this PC reads now (<see cref="OverlayLiveReadings"/>), and whatever the caller knows better.
/// </remarks>
/// <param name="presets">The shipped designs.</param>
/// <param name="profiles">The user's.</param>
/// <param name="settings">The analysis options, which set the rounding.</param>
/// <param name="renderer">The host's renderer; <c>null</c> where it registered none.</param>
/// <param name="platform">Names the system the sample PC runs: this one's, since the name of another looks like
/// a mistake in a picture.</param>
/// <param name="editor">The editor, whose designs are drawn as they stand; <c>null</c> where there is none.</param>
/// <param name="live">The readings of this PC; <c>null</c> where the host has none.</param>
/// <param name="designs">Shows a design as it is on this PC; <c>null</c> shows it as its file has it.</param>
public sealed class OverlayPreviews(
    OverlayPresets presets,
    OverlayProfiles profiles,
    AnalysisSettings settings,
    IOverlayPreviewRenderer? renderer = null,
    IPlatformInfo? platform = null,
    IOverlayEditor? editor = null,
    OverlayLiveReadings? live = null,
    OverlayShownDesigns? designs = null)
{
    private const int MaximumValues = 4096;

    private sealed record OpenDesign(string Json, OverlayDesign Design);

    private volatile OpenDesign? _open;

    private sealed record RowsOfDesign(string Design, string Rows);

    private volatile RowsOfDesign? _rows;

    private static readonly JsonSerializerOptions Compact = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Whether there are previews at all, with a reason when there are none.</summary>
    public PlatformAvailability Availability =>
        renderer?.Availability ?? PlatformAvailability.Unavailable("This service cannot draw a preview of an overlay.");

    /// <summary>Draws a preview.</summary>
    /// <param name="request">What to draw.</param>
    /// <param name="cancellationToken">Cancels it before it begins.</param>
    public Task<OverlayPreviewOutcome<OverlayPreviewPicture>> RenderAsync(OverlayPreviewRequest request, CancellationToken cancellationToken = default) =>
        DoAsync(request, withReadings: true, (_, scene) => renderer!.RenderAsync(scene, cancellationToken), cancellationToken);

    /// <summary>Says where the tiles of a preview lie.</summary>
    /// <param name="request">What would be drawn; its readings do not matter.</param>
    /// <param name="cancellationToken">Cancels it before it begins.</param>
    public Task<OverlayPreviewOutcome<OverlayPreviewLayoutDto>> MeasureAsync(OverlayPreviewRequest request, CancellationToken cancellationToken = default) =>
        DoAsync(request, withReadings: false, async (design, scene) =>
        {
            var layout = await renderer!.MeasureAsync(scene, cancellationToken);

            return new OverlayPreviewLayoutDto(
                layout.Width,
                layout.Height,
                layout.Scale,
                Bounds(layout.Panel),
                [.. layout.Tiles.Select(Bounds)],
                layout.Problem,
                design.FullWidth && !request.Rows,
                request.Rows ? null : design.Edge);
        }, cancellationToken);

    private static OverlayPreviewBoundsDto Bounds(OverlayPreviewBounds bounds) => new(bounds.X, bounds.Y, bounds.Width, bounds.Height);

    private async Task<OverlayPreviewOutcome<T>> DoAsync<T>(
        OverlayPreviewRequest request,
        bool withReadings,
        Func<OverlayDesign, OverlayPreviewScene, Task<T>> ask,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (Complaint(request) is { } complaint)
        {
            return new(OverlayPreviewStatus.Invalid, Error: complaint);
        }

        if (Availability is { IsAvailable: false } unavailable)
        {
            return new(OverlayPreviewStatus.Unavailable, Error: unavailable.Reason);
        }

        if (request.Live && live is null)
        {
            return new(OverlayPreviewStatus.Unavailable, Error: "This service has no readings of this PC.");
        }

        try
        {
            var design = request switch
            {
                { ProfileId.Length: > 0 } => profiles.Find(request.ProfileId) ?? presets.Find(request.ProfileId),
                { EditorId.Length: > 0 } => editor is null ? null : await editor.DesignAsync(request.EditorId),
                { TemplateId.Length: > 0 } => editor is null ? null : (await editor.TemplateAsync(request.TemplateId))?.Design,
                _ => Open(request.Design!.Value.GetRawText()),
            };

            if (design is null)
            {
                return new(OverlayPreviewStatus.NotFound, Error: string.IsNullOrEmpty(request.EditorId)
                    ? $"There is no overlay design '{(string.IsNullOrEmpty(request.ProfileId) ? request.TemplateId : request.ProfileId)}'."
                    : "The design is not being edited any more.");
            }

            // The editor has its design as this PC shows it already.
            if (designs is not null && string.IsNullOrEmpty(request.EditorId))
            {
                design = await designs.ForThisPcAsync(design, cancellationToken);
            }

            var template = request.Rows ? RowsOf(design) : design.TemplateJson;
            var now = withReadings && request.Live ? live?.Read(design.Keys) : null;
            var sample = now is not null ? now.Sample
                : withReadings ? OverlaySampleData.Create(design.Keys, request.Stress, request.Time, settings)
                : new OverlaySample(new Dictionary<string, object>(), []);

            return new(OverlayPreviewStatus.Ok, await ask(
                design,
                new OverlayPreviewScene(template, Compose(sample.Values, request.Values), sample.Frames)
                {
                    Zoom = request.ZoomPercent / 100.0,
                    Width = request.Width,
                    Height = request.Height,
                    Margin = request.Margin,
                    Checkerboard = request.Background == OverlayPreviewBackgrounds.Checkerboard,
                }))
            {
                Game = now?.Game,
            };
        }
        catch (OverlaySceneException exception)
        {
            return new(OverlayPreviewStatus.Invalid, Error: exception.Message);
        }
    }

    /// <summary>The rows of a design, as a design. The last ones are kept: a moving preview asks for them ten times a second.</summary>
    private string RowsOf(OverlayDesign design)
    {
        if (_rows is { } known && known.Design == design.TemplateJson)
        {
            return known.Rows;
        }

        var rows = OverlayRowsPicture.Of(OverlayRows.Of(design.TemplateJson));
        _rows = new RowsOfDesign(design.TemplateJson, rows);

        return rows;
    }

    /// <summary>The design an editor has open: the same one for picture after picture, so it is read once.</summary>
    private OverlayDesign Open(string json)
    {
        if (_open is { } open && open.Json == json)
        {
            return open.Design;
        }

        var design = OverlayDesign.Parse("preview", json);
        _open = new OpenDesign(json, design);

        return design;
    }

    private static string? Complaint(OverlayPreviewRequest request)
    {
        var designs = new[]
        {
            request.Design is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) },
            !string.IsNullOrEmpty(request.ProfileId),
            !string.IsNullOrEmpty(request.EditorId),
            !string.IsNullOrEmpty(request.TemplateId),
        };

        if (designs.Count(named => named) != 1)
        {
            return "A preview needs a design or the id of one, and not both.";
        }

        if (request.ZoomPercent is < (int)(OverlayPreviewScene.MinimumZoom * 100) or > (int)(OverlayPreviewScene.MaximumZoom * 100))
        {
            return $"The zoom goes from {OverlayPreviewScene.MinimumZoom * 100} to {OverlayPreviewScene.MaximumZoom * 100} percent.";
        }

        if (IsNoSide(request.Width) || IsNoSide(request.Height))
        {
            return $"A picture has {OverlayPreviewScene.MinimumSide} to {OverlayPreviewScene.MaximumSide} pixels on a side.";
        }

        if (request is { Width: { } width, Height: { } height } && width * height > OverlayPreviewScene.MaximumPixels)
        {
            return $"A picture has at most {OverlayPreviewScene.MaximumPixels} pixels.";
        }

        if (request.Margin is < 0 or > OverlayPreviewScene.MaximumMargin)
        {
            return $"The margin goes from 0 to {OverlayPreviewScene.MaximumMargin} pixels.";
        }

        if (request.Background is not (OverlayPreviewBackgrounds.Transparent or OverlayPreviewBackgrounds.Checkerboard))
        {
            return $"The background is '{OverlayPreviewBackgrounds.Transparent}' or '{OverlayPreviewBackgrounds.Checkerboard}'.";
        }

        if (request.Time is not (>= 0 and <= 1e9))
        {
            return "The time is a number of seconds from 0 on.";
        }

        return request.Values is { } values
            && (values.Count > MaximumValues
                || values.Values.Any(value => value.ValueKind is not (JsonValueKind.Number or JsonValueKind.String or JsonValueKind.Null)))
            ? "A value is a number, a text or null."
            : null;

        static bool IsNoSide(int? pixels) => pixels is < OverlayPreviewScene.MinimumSide or > OverlayPreviewScene.MaximumSide;
    }

    /// <summary>The sample's values with the caller's in their place; a null takes the reading away.</summary>
    private string Compose(IReadOnlyDictionary<string, object> sample, IReadOnlyDictionary<string, JsonElement>? given)
    {
        var values = new Dictionary<string, object>(sample, StringComparer.Ordinal);

        if (platform is not null && values.ContainsKey("osVersion"))
        {
            values["osVersion"] = platform.Description;
        }

        foreach (var (key, value) in given ?? new Dictionary<string, JsonElement>())
        {
            if (value.ValueKind == JsonValueKind.Null)
            {
                values.Remove(key);
            }
            else
            {
                values[key] = value;
            }
        }

        return JsonSerializer.Serialize(values, Compact);
    }
}

/// <summary>Reports <c>overlay.preview</c> from what the host's renderer says about itself.</summary>
/// <param name="previews">The previews.</param>
public sealed class OverlayPreviewCapability(OverlayPreviews previews) : ICapabilitySource
{
    /// <inheritdoc />
    public IEnumerable<CapabilityDto> GetCapabilities()
    {
        var availability = previews.Availability;

        yield return new CapabilityDto(
            CapabilityIds.OverlayPreview,
            "Overlay preview",
            availability.IsAvailable ? CapabilityStates.Available : CapabilityStates.Unavailable,
            "overlay",
            availability.IsAvailable ? null : availability.Reason);
    }
}

/// <summary>Reports <c>overlay.editor</c>.</summary>
/// <param name="editor">The editor; <c>null</c> where the service was built without one.</param>
public sealed class OverlayEditorCapability(IOverlayEditor? editor) : ICapabilitySource
{
    /// <inheritdoc />
    public IEnumerable<CapabilityDto> GetCapabilities()
    {
        yield return new CapabilityDto(
            CapabilityIds.OverlayEditor,
            "Overlay editor",
            editor is null ? CapabilityStates.Unavailable : CapabilityStates.Available,
            "overlay",
            editor is null ? "This build of the service has no overlay editor." : null);
    }
}
