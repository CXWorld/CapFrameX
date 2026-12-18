using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>
/// The in-game overlay: the shipped designs, which one is shown, and what became of it in the game.
/// </summary>
/// <remarks>
/// The process that shows it is the capture target (<see cref="CaptureController"/>). Every change -
/// also one nobody asked for here: a game that starts, a capture that hides the overlay - goes out on
/// the event stream as <c>overlay.stateChanged</c>. A machine that cannot show an overlay answers the
/// command with 409 and the reason, as the architecture plan asks of a capability that is missing.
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

    /// <summary>The shipped designs.</summary>
    [HttpGet("presets")]
    public ActionResult<OverlayPresetsResponse> GetPresets() =>
        Ok(new OverlayPresetsResponse(HttpContext.RequestServices.GetService<OverlayPresets>()?.All ?? []));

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

    private ObjectResult Refused(string reason, int status) =>
        Problem(title: "The overlay was not changed.", detail: reason, statusCode: status);
}
