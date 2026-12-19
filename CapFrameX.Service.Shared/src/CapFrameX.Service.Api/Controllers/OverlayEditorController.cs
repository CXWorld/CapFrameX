using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>Edits the user's overlay designs, one session per design.</summary>
/// <remarks>
/// A session lives in the service until it is closed, so a page that is loaded again finds it by opening the same
/// profile. Every change names the revision it was made on; one on an older revision is refused with 409, and an edit the
/// design does not take with 422 and the reason. In both cases nothing has changed. Changes go out as
/// <c>overlay.editorChanged</c>.
/// </remarks>
[ApiController]
[Route("api/overlay/editor")]
public sealed class OverlayEditorController : ControllerBase
{
    private const string NoEditor = "This build of the service has no overlay editor.";

    private IOverlayEditor? Editor => HttpContext.RequestServices.GetService<IOverlayEditor>();

    /// <summary>The designs that are being edited; none where there is no editor.</summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpGet]
    public async Task<ActionResult<OverlayEditorsResponse>> GetAll(CancellationToken cancellationToken) =>
        Ok(new OverlayEditorsResponse(Editor is { } editor ? await editor.ListAsync(cancellationToken) : []));

    /// <summary>What a new design can begin with; a profile is created from one by its id.</summary>
    [HttpGet("templates")]
    public ActionResult<OverlayTemplatesResponse> GetTemplates() => Ok(new OverlayTemplatesResponse(Editor?.Templates ?? []));

    /// <summary>The tiles of a saved design, which an edit can add to another one.</summary>
    /// <param name="overlayId">The profile, or the shipped design.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpGet("contents/{overlayId}")]
    public Task<ActionResult<OverlayContentsDto>> GetContents(string overlayId, CancellationToken cancellationToken) =>
        AnswerAsync(editor => editor.ContentsAsync(overlayId, cancellationToken));

    /// <summary>Opens a profile, or joins the session that has it open.</summary>
    /// <param name="request">The profile.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPost]
    public Task<ActionResult<OverlayEditorDto>> Open([FromBody] OpenOverlayEditorRequest request, CancellationToken cancellationToken) =>
        AnswerAsync(editor => editor.OpenAsync(request.ProfileId, cancellationToken));

    /// <summary>A session as it stands.</summary>
    /// <param name="id">The session.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpGet("{id}")]
    public Task<ActionResult<OverlayEditorDto>> Get(string id, CancellationToken cancellationToken) =>
        AnswerAsync(editor => editor.GetAsync(id, cancellationToken));

    /// <summary>Edits the design: every operation of the body, or none.</summary>
    /// <param name="id">The session.</param>
    /// <param name="request">What to do.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPost("{id}/edit")]
    public Task<ActionResult<OverlayEditorDto>> Edit(string id, [FromBody] OverlayEditRequest request, CancellationToken cancellationToken) =>
        AnswerAsync(editor => editor.EditAsync(id, request, cancellationToken));

    /// <summary>Takes the last edit back.</summary>
    /// <param name="id">The session.</param>
    /// <param name="request">The revision it was asked for on.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPost("{id}/undo")]
    public Task<ActionResult<OverlayEditorDto>> Undo(string id, [FromBody] OverlayEditorStepRequest request, CancellationToken cancellationToken) =>
        AnswerAsync(editor => editor.StepAsync(id, request.Revision, forward: false, cancellationToken));

    /// <summary>Brings back the edit taken back last.</summary>
    /// <param name="id">The session.</param>
    /// <param name="request">The revision it was asked for on.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPost("{id}/redo")]
    public Task<ActionResult<OverlayEditorDto>> Redo(string id, [FromBody] OverlayEditorStepRequest request, CancellationToken cancellationToken) =>
        AnswerAsync(editor => editor.StepAsync(id, request.Revision, forward: true, cancellationToken));

    /// <summary>Says where a tile lands that is being moved or resized, and what it aligns with. Changes nothing.</summary>
    /// <param name="id">The session.</param>
    /// <param name="request">The tile and where the pointer has it.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPost("{id}/snap")]
    public Task<ActionResult<OverlaySnapDto>> Snap(string id, [FromBody] OverlaySnapRequest request, CancellationToken cancellationToken) =>
        AnswerAsync(editor => editor.SnapAsync(id, request, cancellationToken));

    /// <summary>Saves the design to its profile. An overlay that shows it shows the change at once.</summary>
    /// <param name="id">The session.</param>
    /// <param name="request">The revision to save.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPost("{id}/save")]
    public Task<ActionResult<OverlayEditorDto>> Save(string id, [FromBody] SaveOverlayEditorRequest request, CancellationToken cancellationToken) =>
        AnswerAsync(editor => editor.SaveAsync(id, request, cancellationToken));

    /// <summary>Ends a session. What was not saved is lost.</summary>
    /// <param name="id">The session.</param>
    [HttpDelete("{id}")]
    public async Task<IActionResult> Close(string id) => Editor is { } editor && await editor.CloseAsync(id) ? NoContent() : NotFound();

    private async Task<ActionResult<T>> AnswerAsync<T>(Func<IOverlayEditor, Task<OverlayEditorOutcome<T>>> ask)
    {
        if (Editor is not { } editor)
        {
            return Problem(title: "The overlay was not edited.", detail: NoEditor, statusCode: StatusCodes.Status409Conflict);
        }

        var outcome = await ask(editor);

        return outcome.Status == OverlayEditorStatus.Ok
            ? Ok(outcome.Value)
            : Problem(
                title: "The overlay was not edited.",
                detail: outcome.Error,
                statusCode: outcome.Status switch
                {
                    OverlayEditorStatus.NotFound => StatusCodes.Status404NotFound,
                    OverlayEditorStatus.Conflict => StatusCodes.Status409Conflict,
                    OverlayEditorStatus.Refused => StatusCodes.Status422UnprocessableEntity,
                    _ => StatusCodes.Status500InternalServerError,
                });
    }
}
