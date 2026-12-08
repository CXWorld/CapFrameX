using CapFrameX.Service.Application.Aggregation;
using CapFrameX.Service.Contracts.Aggregation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>
/// The aggregation of saved captures: what joining them would give, and saving it as a new record.
/// </summary>
/// <remarks>
/// Both routes take the records in a body, in the order the user chose them, because the first one
/// decides the game and a list of identities does not belong in a URL. The preview is a POST for
/// that reason alone: it reads and changes nothing. A set that cannot be aggregated is no fault of
/// the request: the preview says why in <see cref="AggregationPreviewDto.Reason"/>, and saving it
/// answers 409 with the same words.
/// </remarks>
/// <param name="aggregation">Does the work.</param>
[ApiController]
[Route("api/aggregation")]
public sealed class AggregationController(AggregationService aggregation) : ControllerBase
{
    /// <summary>What aggregating the records would give: the runs, their outliers, the result.</summary>
    /// <param name="request">The records and the options; an option left out is the settings'.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    [HttpPost("preview")]
    public async Task<ActionResult<AggregationPreviewDto>> Preview(
        [FromBody] AggregationRequest request,
        CancellationToken cancellationToken)
    {
        var outcome = await aggregation.PreviewAsync(request, cancellationToken);

        return outcome.Preview is { } preview ? Ok(preview) : Invalid(outcome.Errors);
    }

    /// <summary>
    /// Writes the aggregate as a new record in the capture folder, in the format of CapFrameX 1.x.
    /// </summary>
    /// <remarks>
    /// Answers 201 with the new record as the library lists it, 409 with the reason when the records
    /// cannot be aggregated or are aggregated already (then with the record that holds them as
    /// <c>recordId</c>), 500 when the file cannot be written.
    /// </remarks>
    /// <param name="request">The records, the options, and whether outliers are written too.</param>
    /// <param name="cancellationToken">Cancels the reads and the write.</param>
    [HttpPost]
    public async Task<ActionResult<AggregationSavedDto>> Save(
        [FromBody] AggregationRequest request,
        CancellationToken cancellationToken)
    {
        var outcome = await aggregation.SaveAsync(request, cancellationToken);

        switch (outcome.Status)
        {
            case AggregationSaveStatus.Saved:
                var saved = outcome.Saved!;

                return saved.Record is { } record
                    ? Created($"/api/records/{record.Id}", saved)
                    : StatusCode(StatusCodes.Status201Created, saved);

            case AggregationSaveStatus.Invalid:
                return Invalid(outcome.Errors);

            case AggregationSaveStatus.CannotAggregate:
                return Problem(
                    title: "The chosen captures cannot be aggregated.",
                    detail: outcome.Reason,
                    statusCode: StatusCodes.Status409Conflict);

            case AggregationSaveStatus.AlreadySaved:
                var problem = new ProblemDetails
                {
                    Title = "These runs are aggregated already.",
                    Detail = outcome.Reason,
                    Status = StatusCodes.Status409Conflict,
                };

                problem.Extensions["recordId"] = outcome.Existing?.Id;

                return Conflict(problem);

            default:
                return Problem(
                    title: "The new record could not be written.",
                    detail: outcome.Reason,
                    statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private ObjectResult Invalid(IReadOnlyList<string> errors) =>
        Problem(
            title: "The request could not be read.",
            detail: string.Join(" ", errors),
            statusCode: StatusCodes.Status400BadRequest);
}
