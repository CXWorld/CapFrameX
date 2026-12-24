using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Records;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>
/// Bringing captures that already exist into the database.
/// </summary>
/// <remarks>
/// An import copies the capture in rather than pointing at it, so the record survives the file
/// being moved, deleted or left on a drive that is not attached. It is the only way records arrive
/// from outside the folder the service watches - there is no second observed directory, and what
/// an earlier CapFrameX left on the machine is looked up once, to suggest where to look.
/// </remarks>
/// <param name="importer">Reads the capture files.</param>
/// <param name="paths">Supplies the folder the service already watches.</param>
/// <param name="settings">Remembers whether the first import was offered.</param>
/// <param name="locators">
/// The host's knowledge of where earlier versions kept captures; none on a platform that had none.
/// </param>
[ApiController]
[Route("api/records/import")]
public sealed class ImportController(
    RecordImporter importer,
    IAppPaths paths,
    SettingsStore settings,
    IEnumerable<ILegacyCaptureLocator> locators) : ControllerBase
{
    /// <summary>Folders worth offering to import from, and whether the user was already asked.</summary>
    [HttpGet("sources")]
    public ActionResult<ImportSourcesResponse> Sources()
    {
        var offered = settings.Current.Import.Offered;

        var sources = ImportSources
            .Suggest(locators.SelectMany(locator => locator.Locate()), paths.CaptureDirectory, paths.PathComparer)
            .Select(source => new ImportSourceDto(source.Path, source.Origin, source.CaptureCount))
            .ToList();

        return Ok(new ImportSourcesResponse(sources, offered));
    }

    /// <summary>Imports captures from a folder or a single file.</summary>
    /// <param name="request">Where to import from.</param>
    /// <param name="cancellationToken">Cancels the import.</param>
    [HttpPost]
    public async Task<ActionResult<ImportResultDto>> Import(
        [FromBody] ImportRequest request,
        CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Path))
        {
            return Problem(
                title: "The request could not be read.",
                detail: "An import needs a path to read from.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        string path;

        try
        {
            path = UserFiles.Access.Read(request.Path.Trim());
        }
        catch (RefusedPathException exception)
        {
            return Problem(
                title: "The request could not be read.",
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }

        var result = UserFiles.Exists(path)
            ? await importer.ImportAsync([path], cancellationToken)
            : await importer.ImportDirectoryAsync(path, request.Recursive, cancellationToken);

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
}
