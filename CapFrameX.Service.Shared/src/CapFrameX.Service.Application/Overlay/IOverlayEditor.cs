using CapFrameX.Service.Contracts.Overlay;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>What became of a request to the editor.</summary>
public enum OverlayEditorStatus
{
    /// <summary>It was done.</summary>
    Ok,

    /// <summary>There is no such session or profile.</summary>
    NotFound,

    /// <summary>The design does not take it, or the request makes no sense. Nothing changed.</summary>
    Refused,

    /// <summary>It was made on an older revision, or the profile was changed elsewhere. Nothing changed.</summary>
    Conflict,

    /// <summary>The profile's file could not be written.</summary>
    Failed,
}

/// <summary>An answer of the editor.</summary>
/// <param name="Status">What became of the request.</param>
/// <param name="Value">The answer.</param>
/// <param name="Error">Why there is none, phrased for a user.</param>
public readonly record struct OverlayEditorOutcome<T>(OverlayEditorStatus Status, T? Value = default, string? Error = null);

/// <summary>What a new design begins with.</summary>
/// <param name="Json">The design as a profile holds it.</param>
/// <param name="Design">The same for its preview.</param>
public sealed record OverlayTemplate(string Json, OverlayDesign Design);

/// <summary>A design fitted to this PC.</summary>
/// <param name="Json">The design; the text it was given where nothing had to be changed.</param>
/// <param name="Import">What was done, and what nothing here reads.</param>
public sealed record OverlayFit(string Json, OverlayImportDto Import);

/// <summary>
/// Edits the user's overlay designs by the rules of CapFrameX 1.x's designer. A host registers one where the service
/// was built with that designer's model.
/// </summary>
public interface IOverlayEditor
{
    /// <summary>The sessions there are.</summary>
    Task<IReadOnlyList<OverlayEditorSummaryDto>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>What a new design can begin with.</summary>
    IReadOnlyList<OverlayTemplateDto> Templates { get; }

    /// <summary>The design of a template; <c>null</c> for one there is not.</summary>
    Task<OverlayTemplate?> TemplateAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Opens a profile, or joins the session that has it open.</summary>
    Task<OverlayEditorOutcome<OverlayEditorDto>> OpenAsync(string profileId, CancellationToken cancellationToken = default);

    /// <summary>A session as it stands.</summary>
    Task<OverlayEditorOutcome<OverlayEditorDto>> GetAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Edits the design.</summary>
    Task<OverlayEditorOutcome<OverlayEditorDto>> EditAsync(string id, OverlayEditRequest request, CancellationToken cancellationToken = default);

    /// <summary>Takes the last edit back, or brings it back.</summary>
    Task<OverlayEditorOutcome<OverlayEditorDto>> StepAsync(string id, int revision, bool forward, CancellationToken cancellationToken = default);

    /// <summary>Says where a tile lands that is being moved or resized.</summary>
    Task<OverlayEditorOutcome<OverlaySnapDto>> SnapAsync(string id, OverlaySnapRequest request, CancellationToken cancellationToken = default);

    /// <summary>Saves the design to its profile.</summary>
    Task<OverlayEditorOutcome<OverlayEditorDto>> SaveAsync(string id, SaveOverlayEditorRequest request, CancellationToken cancellationToken = default);

    /// <summary>Ends a session with what was not saved.</summary>
    Task<bool> CloseAsync(string id);

    /// <summary>Says which tiles a design has, for somebody who adds some of them to another one.</summary>
    /// <param name="overlayId">The profile, or the shipped design. What is edited in a session and not saved is not among them.</param>
    /// <param name="cancellationToken">Cancels asking the renderer for their places.</param>
    Task<OverlayEditorOutcome<OverlayContentsDto>> ContentsAsync(string overlayId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Fits a design made on another PC to this one: what it reads there is read here, as far as there is something that
    /// stands for it.
    /// </summary>
    /// <param name="json">The design.</param>
    /// <param name="cancellationToken">Cancels the question for the sensors, which may take seconds the first time.</param>
    /// <returns><c>null</c> for a design the editor does not open, or on a PC whose sensors nobody knows: it stays as it is.</returns>
    Task<OverlayFit?> FitAsync(string json, CancellationToken cancellationToken = default);

    /// <summary>Ends the session of a profile that was deleted: another one may get its id.</summary>
    Task ForgetAsync(string profileId);

    /// <summary>The design of a session as it stands, for its preview; <c>null</c> for an unknown session.</summary>
    Task<OverlayDesign?> DesignAsync(string id, CancellationToken cancellationToken = default);
}
