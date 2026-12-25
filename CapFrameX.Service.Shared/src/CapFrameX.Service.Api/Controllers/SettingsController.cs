using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Core.Platform;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>
/// What the user has set.
/// </summary>
/// <remarks>
/// A change takes effect at once rather than on the next start: the analysis reads these options on
/// every request, and the indexer watches the folder they name. Whoever made the change gets the
/// new settings back, and everyone else hears about it as <c>settings.changed</c> on the event
/// stream.
/// </remarks>
/// <param name="settings">The live settings.</param>
[ApiController]
[Route("api/settings")]
public sealed class SettingsController(SettingsStore settings) : ControllerBase
{
    /// <summary>Returns the settings as they are.</summary>
    [HttpGet]
    public ActionResult<AppSettingsDto> Get() => Ok(settings.Current);

    /// <summary>Returns the settings a fresh installation starts with.</summary>
    /// <remarks>
    /// So "Reset this page" in the frontend puts back what the service would choose, instead of a
    /// copy of the defaults that drifts from these.
    /// </remarks>
    [HttpGet("defaults")]
    public ActionResult<AppSettingsDto> GetDefaults() => Ok(settings.Defaults);

    /// <summary>Changes the settings.</summary>
    /// <remarks>
    /// A section left out is left alone, and so is a field inside one. The whole patch is checked
    /// before any of it is applied, so one bad value changes nothing rather than half of what was
    /// asked for, and the answer names every fault at once.
    /// </remarks>
    /// <param name="patch">What to change.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    [HttpPatch]
    public async Task<ActionResult<AppSettingsDto>> Patch(
        [FromBody] AppSettingsPatch patch,
        CancellationToken cancellationToken)
    {
        if (patch is null)
        {
            return Problem(
                title: "The request could not be read.",
                detail: "A patch needs a body naming the settings to change.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        // Which ways an overlay has is up to the host, which the settings themselves do not know.
        if (StoredOverlaySettings.WayOf(patch.Overlay?.Delivery) is { } way and not OverlayWay.InGame
            && HttpContext.RequestServices.GetService<IOverlayBackend>() is { } overlay
            && !overlay.Ways.Contains(way))
        {
            return Problem(
                title: "The settings were not changed.",
                detail: way is OverlayWay.Rtss ? "RTSS is not installed on this PC." : "CapFrameX has no window above the game on this system.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var change = await settings.ApplyAsync(patch, cancellationToken);

        if (!change.IsValid)
        {
            return Problem(
                title: "The settings were not changed.",
                detail: string.Join(" ", change.Errors),
                statusCode: StatusCodes.Status400BadRequest);
        }

        return Ok(change.Settings);
    }
}
