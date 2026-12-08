using CapFrameX.Service.Application.Report;
using CapFrameX.Service.Contracts.Report;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>Reports: a table of several records, one row each.</summary>
/// <remarks>
/// A POST although it changes nothing: the records are a list the size of a selection, and fifty
/// identities do not belong in a query string.
/// </remarks>
/// <param name="report">Builds the report.</param>
[ApiController]
[Route("api/report")]
public sealed class ReportController(ReportBuilder report) : ControllerBase
{
    /// <summary>
    /// The report of the records named: every column, one row per record in the order named, and
    /// the row of averages.
    /// </summary>
    /// <param name="request">The records, and where power comes from.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <remarks>
    /// A record that is not indexed or whose capture cannot be read still has its row, with the
    /// reason; the report as a whole does not fail for it.
    /// </remarks>
    [HttpPost]
    public async Task<ActionResult<ReportResponse>> Build([FromBody] ReportRequest request, CancellationToken cancellationToken)
    {
        if (request?.Ids is null)
        {
            return Problem(
                title: "No records named.",
                detail: "The request needs the records' ids, as 'ids'.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (request.Ids.Count > ReportBuilder.MaximumRecords)
        {
            return Problem(
                title: "Too many records.",
                detail: $"A report holds at most {ReportBuilder.MaximumRecords} records; {request.Ids.Count} were named.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        return Ok(await report.BuildAsync(request, cancellationToken));
    }
}
