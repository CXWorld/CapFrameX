using System.Diagnostics.CodeAnalysis;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Core.Platform;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>
/// Bringing captures that already exist into the database.
/// </summary>
/// <remarks>
/// An import copies the capture in rather than pointing at it, so the record survives the file
/// being moved, deleted or left on a drive that is not attached. It is the only way records arrive
/// from outside the folder the service watches - there is no second observed directory.
/// What the frontend starts runs in the background (<c>import/run</c>): for what the service suggests it names no folder at all, only
/// for one the user has typed or chosen.
/// </remarks>
/// <param name="importer">Reads the capture files.</param>
/// <param name="sources">Finds the captures that are not in the database.</param>
/// <param name="job">The import in the background.</param>
/// <param name="index">Says which folder the service watches.</param>
/// <param name="paths">Says where the database is.</param>
/// <param name="settings">Remembers whether the first import was offered.</param>
[ApiController]
[Route("api/records/import")]
public sealed class ImportController(
    RecordImporter importer,
    ImportSources sources,
    RecordImportJob job,
    RecordIndexOptions index,
    IAppPaths paths,
    SettingsStore settings) : ControllerBase
{
    /// <summary>Folders worth offering to import from, and whether the user was already asked.</summary>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    [HttpGet("sources")]
    public async Task<ActionResult<ImportSourcesResponse>> Sources(CancellationToken cancellationToken)
    {
        var found = await sources.FindAsync(cancellationToken);
        var current = settings.Current;

        return Ok(new ImportSourcesResponse(
            [.. found.Select(source => new ImportSourceDto(
                source.Path,
                source.Origin,
                source.CaptureCount,
                source.Bytes,
                StoredRecordFactory.SizeInDatabase(source.Bytes),
                source.Files.All(file => index.Follows(file.Path))))],
            current.Import.Offered || current.Welcome is { Answered: false },
            UserFiles.FreeSpace(paths.DataDirectory)));
    }

    /// <summary>How far the import in the background is, or what came of the last one.</summary>
    [HttpGet("run")]
    public ActionResult<ImportRunDto> Run() => Ok(job.Current);

    /// <summary>
    /// Starts an import in the background: of everything <see cref="Sources"/> suggests, or of a folder the user named.
    /// </summary>
    /// <param name="request">The folder, if one was named.</param>
    [HttpPost("run")]
    public ActionResult<ImportRunDto> StartRun([FromBody] ImportRunRequest request)
    {
        if (request?.Path is not { } named)
        {
            return Accepted(job.Start());
        }

        if (!TryRead(named, out var path, out var refusal))
        {
            return refusal;
        }

        if (!UserFiles.Exists(path) && !UserFiles.FolderExists(path))
        {
            return Problem(
                title: "Nothing could be imported.",
                detail: $"'{path}' does not exist.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (job.Current.State == ImportRunStates.Running)
        {
            return Problem(
                title: "An import is running already.",
                detail: "Wait for it to end, or stop it first.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return Accepted(job.Start(path));
    }

    /// <summary>Stops the import in the background after the file it is at. What was imported stays.</summary>
    [HttpPost("run/cancel")]
    public async Task<ActionResult<ImportRunDto>> CancelRun() => Ok(await job.CancelAsync());

    /// <summary>Forgets what came of the last import, for whoever has read it. One that runs goes on.</summary>
    [HttpDelete("run")]
    public ActionResult<ImportRunDto> DismissRun() => Ok(job.Dismiss());

    /// <summary>Imports captures from a folder or a single file.</summary>
    /// <param name="request">Where to import from.</param>
    /// <param name="cancellationToken">Cancels the import.</param>
    [HttpPost]
    public async Task<ActionResult<ImportResultDto>> Import(
        [FromBody] ImportRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryRead(request?.Path, out var path, out var refusal))
        {
            return refusal;
        }

        RecordImportResult result;

        try
        {
            result = UserFiles.Exists(path)
                ? await importer.ImportAsync([path], cancellationToken)
                : await importer.ImportDirectoryAsync(path, request!.Recursive, cancellationToken);
        }
        catch (ImportStoppedException exception)
        {
            return Problem(
                title: "The import was stopped.",
                detail: exception.Message,
                statusCode: StatusCodes.Status507InsufficientStorage);
        }

        // Whoever imported has answered the question, so the first-run dialog is done with.
        await settings.MarkImportOfferedAsync(cancellationToken);

        if (result.Total == 0 && result.Errors.Count > 0)
        {
            return Problem(
                title: "Nothing could be imported.",
                detail: string.Join(" ", result.Errors),
                statusCode: StatusCodes.Status400BadRequest);
        }

        return Ok(new ImportResultDto(
            result.Imported,
            result.AlreadyKnown,
            result.Failed,
            result.Total,
            result.Errors));
    }

    /// <summary>Reads the path a client sent, or says why not.</summary>
    private bool TryRead(string? text, [NotNullWhen(true)] out string? path, [NotNullWhen(false)] out ObjectResult? refusal)
    {
        path = null;
        refusal = null;
        string detail;

        try
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                path = UserFiles.Access.Read(text.Trim());

                return true;
            }

            detail = "An import needs a path to read from.";
        }
        catch (RefusedPathException exception)
        {
            detail = exception.Message;
        }

        refusal = Problem(title: "The request could not be read.", detail: detail, statusCode: StatusCodes.Status400BadRequest);

        return false;
    }
}
