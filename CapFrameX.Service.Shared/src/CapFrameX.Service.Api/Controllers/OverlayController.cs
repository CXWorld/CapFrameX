using System.Text.Json;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Platform;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>
/// The in-game overlay: the shipped designs and the user's, which one is shown, and what became of it in the game.
/// </summary>
/// <remarks>
/// The process that shows it is the capture target (<see cref="CaptureController"/>). Every change -
/// also one nobody asked for here: a game that starts, a capture that hides the overlay - goes out on
/// the event stream as <c>overlay.stateChanged</c>. A machine that cannot show an overlay answers the
/// command with 409 and the reason, as the architecture plan asks of a capability that is missing. Its
/// profiles can be managed all the same. A change of them goes out as <c>overlay.profilesChanged</c>.
/// </remarks>
[ApiController]
[Route("api/overlay")]
public sealed class OverlayController : ControllerBase
{
    private static readonly OverlayStateDto NoOverlay = new(
        Available: false,
        UnavailableReason: "This service has no overlay.",
        ProfileId: null,
        ProfileName: null,
        Visible: false,
        State: OverlayStates.Off,
        Detail: null,
        DeliveryPath: null,
        TargetProcessId: null,
        TargetProcessName: null,
        Width: null,
        Height: null,
        UnboundKeys: []);

    private OverlayCoordinator? Overlay => HttpContext.RequestServices.GetService<OverlayCoordinator>();

    private OverlayProfiles? Profiles => HttpContext.RequestServices.GetService<OverlayProfiles>();

    private OverlayPreviews? Previews => HttpContext.RequestServices.GetService<OverlayPreviews>();

    /// <summary>The ways of the overlay to the screen, and the displays, that there are on this PC to choose from.</summary>
    [HttpGet("ways")]
    public ActionResult<OverlayWaysResponse> GetWays() =>
        Ok(HttpContext.RequestServices.GetService<IOverlayBackend>() is { } backend ? StoredOverlaySettings.Ways(backend) : new OverlayWaysResponse([], []));

    /// <summary>The shipped designs.</summary>
    [HttpGet("presets")]
    public ActionResult<OverlayPresetsResponse> GetPresets() =>
        Ok(new OverlayPresetsResponse(HttpContext.RequestServices.GetService<OverlayPresets>()?.All ?? []));

    /// <summary>The user's profiles, A to Z, without their designs.</summary>
    [HttpGet("profiles")]
    public ActionResult<OverlayProfilesResponse> GetProfiles() =>
        Ok(new OverlayProfilesResponse(Profiles?.All ?? []));

    /// <summary>A profile with its design.</summary>
    /// <param name="id">The profile.</param>
    [HttpGet("profiles/{id}")]
    public ActionResult<OverlayProfileDto> GetProfile(string id) =>
        Profiles is { } profiles ? Answer(profiles.Get(id)) : NoProfiles();

    /// <summary>
    /// Says what fitting a design file to this PC comes to, for somebody who is about to import it with <c>fit</c>.
    /// Nothing is saved.
    /// </summary>
    /// <remarks>
    /// CapFrameX 1.x saves the sensors of the PC a design was made on. A design that names none, or only this PC's, has no
    /// devices in the answer. The first question finds the hardware, which may take seconds.
    /// </remarks>
    /// <param name="request">The design.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPost("import")]
    public async Task<ActionResult<OverlayImportDto>> LookAtImport([FromBody] OverlayImportRequest request, CancellationToken cancellationToken)
    {
        var json = request.Design.GetRawText();

        if (HttpContext.RequestServices.GetService<IOverlayEditor>() is { } editor && await editor.FitAsync(json, cancellationToken) is { } fit)
        {
            return Ok(fit.Import);
        }

        // Without the editor, or for a design it does not open, the import takes the file as it is, or says why not.
        try
        {
            return Ok(new OverlayImportDto(OverlayDesign.Parse("Overlay", json).Name, false, [], []));
        }
        catch (OverlaySceneException exception)
        {
            return Problem(title: "The request could not be read.", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>Saves a design, a copy of one or what a template begins with as a new profile.</summary>
    /// <param name="request">The design, what to copy or the template, and the name.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPost("profiles")]
    public async Task<ActionResult<OverlayProfileDto>> CreateProfile([FromBody] CreateOverlayProfileRequest request, CancellationToken cancellationToken)
    {
        if (Profiles is not { } profiles)
        {
            return NoProfiles();
        }

        if (request is { Template: { } template, Design: null, CopyOf: null })
        {
            if (HttpContext.RequestServices.GetService<IOverlayEditor>() is not { } editor || await editor.TemplateAsync(template, cancellationToken) is not { } begun)
            {
                return Problem($"There is no template '{template}'.", statusCode: StatusCodes.Status404NotFound);
            }

            using var design = JsonDocument.Parse(begun.Json);
            request = request with { Template = null, Design = design.RootElement.Clone() };
        }

        if (request is { Fit: true, Design: { } file }
            && HttpContext.RequestServices.GetService<IOverlayEditor>() is { } fitter
            && await fitter.FitAsync(file.GetRawText(), cancellationToken) is { Import.Changed: true } fit)
        {
            using var design = JsonDocument.Parse(fit.Json);
            request = request with { Design = design.RootElement.Clone() };
        }

        var outcome = profiles.Create(request);

        return outcome.IsSuccess
            ? CreatedAtAction(nameof(GetProfile), new { id = outcome.Profile!.Id }, outcome.Profile)
            : Answer(outcome);
    }

    /// <summary>Changes a profile: what the body names, nothing else. The overlay shows the change at once.</summary>
    /// <remarks>
    /// Send <c>expectedRevision</c> with a save, and a profile changed meanwhile - in another window, or its
    /// file - is refused with 409 rather than written over.
    /// </remarks>
    /// <param name="id">The profile.</param>
    /// <param name="request">What to change.</param>
    [HttpPatch("profiles/{id}")]
    public async Task<ActionResult<OverlayProfileDto>> UpdateProfile(string id, [FromBody] UpdateOverlayProfileRequest request)
    {
        if (Profiles is not { } profiles)
        {
            return NoProfiles();
        }

        var outcome = profiles.Update(id, request);

        if (outcome.IsSuccess && Overlay is { } overlay)
        {
            await overlay.FollowProfileAsync(id);
        }

        return Answer(outcome);
    }

    /// <summary>Deletes a profile. An overlay that shows it ends.</summary>
    /// <param name="id">The profile.</param>
    [HttpDelete("profiles/{id}")]
    public async Task<IActionResult> DeleteProfile(string id)
    {
        if (Profiles is not { } profiles)
        {
            return NoProfiles();
        }

        var outcome = profiles.Delete(id);

        if (!outcome.IsSuccess)
        {
            return Answer(outcome).Result!;
        }

        if (HttpContext.RequestServices.GetService<IOverlayEditor>() is { } editor)
        {
            await editor.ForgetAsync(id);
        }

        if (Overlay is { } overlay)
        {
            await overlay.FollowProfileAsync(id);
        }

        return NoContent();
    }

    /// <summary>What a tile of a design can read: the readings every PC has, and this PC's sensors.</summary>
    /// <remarks>The first question finds the hardware, which may take seconds.</remarks>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpGet("sources")]
    public async Task<ActionResult<OverlaySourcesResponse>> GetSources(CancellationToken cancellationToken) =>
        Ok(HttpContext.RequestServices.GetService<OverlaySources>() is { } sources
            ? await sources.GetAsync(cancellationToken)
            : new OverlaySourcesResponse([], []));

    /// <summary>The fonts a design can name, as the overlay draws them on this PC.</summary>
    [HttpGet("fonts")]
    public ActionResult<OverlayFontsResponse> GetFonts() =>
        Ok(HttpContext.RequestServices.GetService<OverlayFonts>()?.Get() ?? new OverlayFontsResponse([]));

    /// <summary>The overlay as it stands; answers on a machine without one as well.</summary>
    [HttpGet("state")]
    public ActionResult<OverlayStateDto> GetState() => Ok(Overlay?.State ?? NoOverlay);

    /// <summary>Applies a design, shows or hides it, or ends the overlay with an empty <c>profileId</c>.</summary>
    /// <param name="request">What is to change.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPost("active")]
    public async Task<ActionResult<OverlayStateDto>> SetActive(
        [FromBody] OverlayActiveRequest request,
        CancellationToken cancellationToken)
    {
        if (Overlay is not { } overlay)
        {
            return Refused(NoOverlay.UnavailableReason!, StatusCodes.Status409Conflict);
        }

        var result = await overlay.SetAsync(request, cancellationToken);

        return result switch
        {
            { Accepted: true } => Ok(result.State),
            { Unknown: true } => Refused(result.Problem!, StatusCodes.Status404NotFound),
            _ => Refused(result.Problem ?? "The overlay cannot be shown.", StatusCodes.Status409Conflict),
        };
    }

    /// <summary>
    /// A picture of a design as the overlay draws it, with sample readings or with those of this PC: <c>image/png</c>. Needs
    /// neither a game nor a machine that can show an overlay.
    /// </summary>
    /// <param name="request">The design, saved or not, and how to draw it.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPost("preview")]
    public async Task<IActionResult> Preview([FromBody] OverlayPreviewRequest request, CancellationToken cancellationToken)
    {
        if (Previews is not { } previews)
        {
            return NoPreview(OverlayPreviewStatus.Unavailable, NoOverlay.UnavailableReason);
        }

        var outcome = await previews.RenderAsync(request, cancellationToken);

        if (request.Live && outcome.Value is not null)
        {
            Response.Headers[OverlayPreviewHeaders.Game] = Uri.EscapeDataString(outcome.Game ?? string.Empty);
        }

        return outcome.Value is { } picture ? File(picture.Png, "image/png") : NoPreview(outcome.Status, outcome.Error);
    }

    /// <summary>Where the tiles of a preview lie, for an editor that lets the user point at them.</summary>
    /// <param name="request">The same request as for the picture; its readings do not matter.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPost("preview/layout")]
    public async Task<ActionResult<OverlayPreviewLayoutDto>> PreviewLayout([FromBody] OverlayPreviewRequest request, CancellationToken cancellationToken)
    {
        if (Previews is not { } previews)
        {
            return NoPreview(OverlayPreviewStatus.Unavailable, NoOverlay.UnavailableReason);
        }

        var outcome = await previews.MeasureAsync(request, cancellationToken);

        return outcome.Value is { } layout ? Ok(layout) : NoPreview(outcome.Status, outcome.Error);
    }

    private ObjectResult NoPreview(OverlayPreviewStatus status, string? error) => Problem(
        title: "There is no preview.",
        detail: error,
        statusCode: status switch
        {
            OverlayPreviewStatus.NotFound => StatusCodes.Status404NotFound,
            OverlayPreviewStatus.Unavailable => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        });

    private ObjectResult NoProfiles() => Refused(NoOverlay.UnavailableReason!, StatusCodes.Status409Conflict);

    private ActionResult<OverlayProfileDto> Answer(OverlayProfileOutcome outcome) => outcome.Status switch
    {
        OverlayProfileStatus.Ok => Ok(outcome.Profile),
        OverlayProfileStatus.NotFound => Problem(
            title: "Overlay profile not found.",
            detail: outcome.Error,
            statusCode: StatusCodes.Status404NotFound),
        OverlayProfileStatus.Conflict => Problem(
            title: "The profile could not be saved.",
            detail: outcome.Error,
            statusCode: StatusCodes.Status409Conflict),
        OverlayProfileStatus.Failed => Problem(
            title: "The profile's file could not be used.",
            detail: outcome.Error,
            statusCode: StatusCodes.Status500InternalServerError),
        _ => Problem(
            title: "The request could not be read.",
            detail: outcome.Error,
            statusCode: StatusCodes.Status400BadRequest),
    };

    private ObjectResult Refused(string reason, int status) =>
        Problem(title: "The overlay was not changed.", detail: reason, statusCode: status);
}
