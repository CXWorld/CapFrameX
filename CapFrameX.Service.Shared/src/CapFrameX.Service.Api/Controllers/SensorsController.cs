using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Contracts.Telemetry;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>
/// The sensors: what this machine has, which ones captures log, and their live values.
/// </summary>
/// <remarks>
/// Live values are on demand. Nothing is read until a client takes a lease, and the values then
/// arrive as <c>sensors.snapshot</c> on the event stream rather than in an answer here: the view
/// already listens there, and a second stream for a few snapshots a second would only be a second
/// connection to keep alive. A lease ends unless it is renewed within
/// <see cref="SensorHub.LeaseLifetime"/>, so a window that closed without releasing it stops the
/// reading anyway.
/// </remarks>
/// <param name="hub">The sensor hub.</param>
/// <param name="settings">Where the selection and the polling interval are kept.</param>
[ApiController]
[Route("api/sensors")]
public sealed class SensorsController(SensorHub hub, SettingsStore settings) : ControllerBase
{
    /// <summary>The catalogue: the hardware, its sensors and which ones are logged.</summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    [HttpGet]
    public async Task<ActionResult<SensorsResponse>> Get(CancellationToken cancellationToken) =>
        Ok(await hub.GetCatalogAsync(cancellationToken));

    /// <summary>Changes which sensors captures log, and how often the sensors are read.</summary>
    /// <remarks>
    /// The same change as the <c>sensors</c> section of <c>PATCH /api/settings</c>, answered with
    /// the catalogue instead of the settings, because that is what the view that made it shows.
    /// </remarks>
    /// <param name="patch">What to change.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    [HttpPatch]
    public async Task<ActionResult<SensorsResponse>> Patch(
        [FromBody] SensorSettingsPatch patch,
        CancellationToken cancellationToken)
    {
        if (patch is null)
        {
            return Problem(
                title: "The request could not be read.",
                detail: "A change needs a body naming what to change.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var change = await settings.ApplyAsync(new AppSettingsPatch(Sensors: patch), cancellationToken);

        if (!change.IsValid)
        {
            return Problem(
                title: "The change was not applied.",
                detail: string.Join(" ", change.Errors),
                statusCode: StatusCodes.Status400BadRequest);
        }

        return Ok(await hub.GetCatalogAsync(cancellationToken));
    }

    /// <summary>Asks the platform for its hardware again, after a device was plugged in.</summary>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    [HttpPost("refresh")]
    public async Task<ActionResult<SensorsResponse>> Refresh(CancellationToken cancellationToken) =>
        Ok(await hub.RefreshAsync(cancellationToken));

    /// <summary>Starts reading sensors for a client, until it lets go or stops renewing.</summary>
    /// <param name="request">Which sensors, and over which window the statistics run.</param>
    /// <param name="cancellationToken">Cancels the first read.</param>
    [HttpPost("leases")]
    public async Task<ActionResult<SensorLeaseDto>> Acquire(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] SensorLeaseRequest? request,
        CancellationToken cancellationToken)
    {
        var result = await hub.Acquire(request ?? new SensorLeaseRequest(), cancellationToken);

        if (result.Lease is { } lease)
        {
            return Ok(lease);
        }

        // A window out of range is the caller's mistake; no sensors to read is the machine's.
        return Problem(
            title: result.Invalid ? "The request was not valid." : "Sensors cannot be read.",
            detail: result.Error,
            statusCode: result.Invalid ? StatusCodes.Status400BadRequest : StatusCodes.Status409Conflict);
    }

    /// <summary>Keeps a lease alive, and changes its window if the request names one.</summary>
    /// <param name="id">The lease.</param>
    /// <param name="request">The new window, if any; the sensors of a lease stay what they were.</param>
    [HttpPut("leases/{id}")]
    public ActionResult<SensorLeaseDto> Renew(
        string id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] SensorLeaseRequest? request)
    {
        var result = hub.Renew(id, request?.WindowSeconds);

        if (result.Lease is { } lease)
        {
            return Ok(lease);
        }

        return result.Error is { } error
            ? Problem(title: "The request was not valid.", detail: error, statusCode: StatusCodes.Status400BadRequest)
            : Problem(
                title: "The lease has ended.",
                detail: "It was released or not renewed in time. Take a new one.",
                statusCode: StatusCodes.Status404NotFound);
    }

    /// <summary>Lets go of a lease. The sensors stop being read once nothing else needs them.</summary>
    /// <param name="id">The lease.</param>
    [HttpDelete("leases/{id}")]
    public IActionResult Release(string id) => hub.Release(id) ? NoContent() : NotFound();

    /// <summary>What the sensors read over a window back from the latest reading.</summary>
    /// <remarks>
    /// Only what was read while something needed it: a chart that opens with the view starts
    /// empty and fills, a chart that opens beside a running capture shows what the capture read.
    /// </remarks>
    /// <param name="ids">The sensors; none for every sensor being read.</param>
    /// <param name="seconds">How far back, at most ten minutes.</param>
    [HttpGet("history")]
    public ActionResult<SensorHistoryDto> History([FromQuery] string[]? ids, [FromQuery] int seconds = 120) =>
        Ok(hub.History(ids, seconds));
}
