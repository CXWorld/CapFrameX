using CapFrameX.Service.Application.Crashes;
using CapFrameX.Service.Contracts.Crashes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>What is left of an end with an error, for the user to read, and to send or not.</summary>
/// <param name="reports">The reports.</param>
[ApiController]
[Route("api/crash-report")]
public sealed class CrashReportController(CrashReports reports) : ControllerBase
{
    /// <summary>The report that waits for an answer; no content where there is none.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    [HttpGet]
    public async Task<ActionResult<CrashReportDto>> Get(CancellationToken cancellationToken) =>
        await reports.LookAsync(cancellationToken) is { } report ? Ok(report) : NoContent();

    /// <summary>Sends it to CapFrameX' server, and answers when it is there.</summary>
    /// <param name="id">Its id.</param>
    /// <param name="request">What the user says to it.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    [HttpPost("{id:guid}/send")]
    public async Task<IActionResult> Send(Guid id, [FromBody] SendCrashReportRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await reports.SendAsync(id, request.Comment, cancellationToken) ? NoContent() : NotFound();
        }
        catch (CrashReportNotSentException exception)
        {
            return Problem(title: "The report was not sent.", detail: exception.Message, statusCode: StatusCodes.Status502BadGateway);
        }
    }

    /// <summary>Throws it away. No error where there is none.</summary>
    /// <param name="id">Its id.</param>
    [HttpDelete("{id:guid}")]
    public IActionResult Discard(Guid id)
    {
        reports.Discard(id);

        return NoContent();
    }
}
