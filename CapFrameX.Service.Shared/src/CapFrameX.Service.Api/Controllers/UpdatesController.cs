using CapFrameX.Service.Application.Updates;
using CapFrameX.Service.Contracts.Updates;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>Updates of CapFrameX by itself.</summary>
/// <remarks>
/// A request names a version of the update server's list and nothing else: no address, no file, no argument. Progress comes as
/// <c>updates.changed</c> on the event stream.
/// </remarks>
/// <param name="updates">The updates.</param>
[ApiController]
[Route("api/updates")]
public sealed class UpdatesController(AppUpdates updates) : ControllerBase
{
    /// <summary>How it is. Asks nobody.</summary>
    [HttpGet]
    public ActionResult<UpdatesDto> Get() => Ok(updates.Current);

    /// <summary>Reads the list of releases, and answers when it is read.</summary>
    /// <param name="cancellationToken">Cancels the look.</param>
    [HttpPost("check")]
    public async Task<ActionResult<UpdatesDto>> Check(CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await updates.CheckAsync(cancellationToken));
        }
        catch (UpdateRefusedException exception)
        {
            return Refused("Updates were not looked for.", exception);
        }
    }

    /// <summary>Begins to download a release and answers at once.</summary>
    /// <param name="request">Which.</param>
    [HttpPost("download")]
    public ActionResult<UpdatesDto> Download([FromBody] UpdateRequest request)
    {
        try
        {
            return Accepted(updates.Download(request.Version).Now);
        }
        catch (UpdateRefusedException exception)
        {
            return Refused("The update is not downloaded.", exception);
        }
    }

    /// <summary>Stops the download. No error where there is none.</summary>
    [HttpDelete("download")]
    public ActionResult<UpdatesDto> Cancel() => Ok(updates.Cancel());

    /// <summary>
    /// Runs the setup of the release that was downloaded. It ends this service and its window, replaces them, and opens the window again.
    /// </summary>
    /// <param name="request">Which, so that nobody installs another one than he sees.</param>
    [HttpPost("install")]
    public ActionResult<UpdatesDto> Install([FromBody] UpdateRequest request)
    {
        try
        {
            return Accepted(updates.Install(request.Version));
        }
        catch (UpdateRefusedException exception)
        {
            return Refused("The update is not installed.", exception);
        }
    }

    private ObjectResult Refused(string title, UpdateRefusedException exception) =>
        Problem(title: title, detail: exception.Message, statusCode: StatusCodes.Status409Conflict);
}
