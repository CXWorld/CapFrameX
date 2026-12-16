using CapFrameX.Service.Application.Comparison;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Comparison;
using CapFrameX.Service.Contracts.Settings;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>
/// The comparisons the user saved under a name.
/// </summary>
/// <remarks>
/// A set names its records by their ids, in order, with what the comparison view needs to show it
/// as it was saved. Its numbers are not here: the view asks each record's analysis for them, as it
/// does for a comparison that was never saved. A record deleted from the library stays in the sets
/// that name it, with no record (<see cref="ComparisonSetItemDto.Record"/> is <c>null</c>), until
/// the user takes it out.
/// </remarks>
/// <param name="sets">Reads and changes the sets.</param>
/// <param name="settings">Remembers which set was open last, and forgets one that is deleted.</param>
[ApiController]
[Route("api/comparisons")]
public sealed class ComparisonsController(ComparisonSets sets, SettingsStore settings) : ControllerBase
{
    /// <summary>Lists the sets, A to Z, with how many records each names and how many are gone.</summary>
    /// <param name="cancellationToken">Cancels the query.</param>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ComparisonSetSummaryDto>>> List(CancellationToken cancellationToken) =>
        Ok(await sets.ListAsync(cancellationToken));

    /// <summary>Returns one set with its records as the library has them now.</summary>
    /// <param name="id">The set.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ComparisonSetDto>> Get(Guid id, CancellationToken cancellationToken) =>
        Answer(await sets.GetAsync(id, cancellationToken));

    /// <summary>Saves a comparison as a new set.</summary>
    /// <param name="request">Its name, its records in their order, and how the view shows it.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    [HttpPost]
    public async Task<ActionResult<ComparisonSetDto>> Create(
        [FromBody] CreateComparisonSetRequest request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return Refused(ComparisonOutcome<ComparisonSetDto>.Invalid("A set needs a body with its name and records."));
        }

        var outcome = await sets.CreateAsync(request, cancellationToken);

        return outcome.IsSuccess
            ? CreatedAtAction(nameof(Get), new { id = outcome.Value!.Id }, outcome.Value)
            : Refused(outcome);
    }

    /// <summary>Changes a set: what the body names, nothing else.</summary>
    /// <remarks>
    /// Send <c>expectedRevision</c> with a save, and a set changed meanwhile - in another window -
    /// is refused with 409 rather than written over.
    /// </remarks>
    /// <param name="id">The set.</param>
    /// <param name="request">What to change.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<ComparisonSetDto>> Update(
        Guid id,
        [FromBody] UpdateComparisonSetRequest request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return Refused(ComparisonOutcome<ComparisonSetDto>.Invalid("A change needs a body naming what to change."));
        }

        return Answer(await sets.UpdateAsync(id, request, cancellationToken));
    }

    /// <summary>Copies a set under another name.</summary>
    /// <param name="id">The set to copy.</param>
    /// <param name="request">The copy's name.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    [HttpPost("{id:guid}/duplicate")]
    public async Task<ActionResult<ComparisonSetDto>> Duplicate(
        Guid id,
        [FromBody] DuplicateComparisonSetRequest request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return Refused(ComparisonOutcome<ComparisonSetDto>.Invalid("A copy needs a name."));
        }

        var outcome = await sets.DuplicateAsync(id, request, cancellationToken);

        return outcome.IsSuccess
            ? CreatedAtAction(nameof(Get), new { id = outcome.Value!.Id }, outcome.Value)
            : Refused(outcome);
    }

    /// <summary>Deletes a set. Its records stay in the library.</summary>
    /// <param name="id">The set.</param>
    /// <param name="cancellationToken">Cancels the deletion.</param>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var outcome = await sets.DeleteAsync(id, cancellationToken);

        if (!outcome.IsSuccess)
        {
            return Refused(outcome);
        }

        // A set that is gone is not the one to open again at the next start.
        if (settings.Current.Comparison?.LastSetId == id)
        {
            await settings.ApplyAsync(
                new AppSettingsPatch(Comparison: new ComparisonSettingsPatch(ForgetLastSet: true)),
                cancellationToken);
        }

        return NoContent();
    }

    private ActionResult<ComparisonSetDto> Answer(ComparisonOutcome<ComparisonSetDto> outcome) =>
        outcome.IsSuccess ? Ok(outcome.Value) : Refused(outcome);

    private ObjectResult Refused<T>(ComparisonOutcome<T> outcome) =>
        outcome.Status switch
        {
            ComparisonOutcomeStatus.NotFound => Problem(
                title: "Comparison set not found.",
                detail: outcome.Error,
                statusCode: StatusCodes.Status404NotFound),
            ComparisonOutcomeStatus.Conflict => Problem(
                title: "The set could not be saved.",
                detail: outcome.Error,
                statusCode: StatusCodes.Status409Conflict),
            _ => Problem(
                title: "The request could not be read.",
                detail: outcome.Error,
                statusCode: StatusCodes.Status400BadRequest),
        };
}
