using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Telemetry;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>What the sensors read during a recorded capture.</summary>
/// <remarks>
/// A controller of its own beside the records' rather than another action of theirs: it belongs to
/// the sensors, and the two change for different reasons.
/// </remarks>
/// <param name="statistics">Reads a record's capture and describes its sensors.</param>
[ApiController]
[Route("api/records/{id:guid}/sensors")]
public sealed class RecordSensorsController(RecordSensorStatistics statistics) : ControllerBase
{
    /// <summary>The minimum, average and maximum of every sensor the capture logged, over all runs.</summary>
    /// <param name="id">The record.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    [HttpGet]
    public async Task<ActionResult<RecordSensorsResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var (load, result) = await statistics.DescribeAsync(id, cancellationToken);

        if (result is not null)
        {
            return Ok(result);
        }

        return load.Status == RecordLoadStatus.NotIndexed
            ? Problem(title: "Record not found.", detail: load.Error, statusCode: StatusCodes.Status404NotFound)
            : Problem(
                title: "The capture behind this record could not be read.",
                detail: load.Error,
                statusCode: StatusCodes.Status409Conflict);
    }
}
