using CapFrameX.Service.Application.Power;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Contracts.Power;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>The power over the time of a recorded capture.</summary>
/// <param name="records">Loads a record's capture.</param>
[ApiController]
[Route("api/records/{id:guid}/power")]
public sealed class RecordPowerController(RecordAnalyzer records) : ControllerBase
{
    /// <summary>What a power measurement device measured during the capture, and beside it what the sensors said.</summary>
    /// <param name="id">The record.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    [HttpGet]
    public async Task<ActionResult<RecordPowerResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var load = await records.LoadAsync(id, cancellationToken);

        if (load.Session is { } session)
        {
            return Ok(new RecordPowerResponse(id, CapturePowerCurves.Of(session)));
        }

        return load.Status == RecordLoadStatus.NotIndexed
            ? Problem(title: "Record not found.", detail: load.Error, statusCode: StatusCodes.Status404NotFound)
            : Problem(title: "The capture behind this record could not be read.", detail: load.Error, statusCode: StatusCodes.Status409Conflict);
    }
}
