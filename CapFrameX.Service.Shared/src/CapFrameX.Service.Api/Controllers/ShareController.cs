using System.Reflection;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Contracts.Records;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace CapFrameX.Service.Api.Controllers;

/// <summary>
/// Captures from one user to another, in a file they pass on however they like.
/// </summary>
/// <remarks>
/// No route here names a file or a folder. The page gets the file it makes and hands over the content of the one it opens, so what the service
/// reads the user has read before.
/// </remarks>
/// <param name="share">Writes such a file and reads it.</param>
[ApiController]
[Route("api/share")]
public sealed class ShareController(CaptureShare share) : ControllerBase
{
    /// <summary>Captures in one file, with a title, a note and a comparison of them.</summary>
    /// <remarks>Sent while it is made, as an export is, and whole if it ends with the same comment.</remarks>
    /// <param name="request">Which, and what there is to say about them.</param>
    /// <param name="cancellationToken">Gives up.</param>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] ShareRequest request, CancellationToken cancellationToken)
    {
        var ids = request is null ? [] : await share.FindAsync(request, cancellationToken);

        if (ids.Count == 0)
        {
            return Problem(title: "There is nothing to share.", detail: "None of these captures is there.", statusCode: StatusCodes.Status404NotFound);
        }

        if (ids.Count > SharedFile.MostCaptures)
        {
            return Problem(
                title: "These are too many captures for one file.",
                detail: $"A file has room for {SharedFile.MostCaptures}, and these are {ids.Count}.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var disposition = new ContentDispositionHeaderValue("attachment");
        disposition.SetHttpFileName(CaptureShare.FileNameOf(request!));
        Response.ContentType = "application/octet-stream";
        Response.Headers.ContentDisposition = disposition.ToString();
        await share.WriteAsync(ids, request!, Version, Response.Body, cancellationToken);

        return new EmptyResult();
    }

    /// <summary>What is in a file, which is the body of the request. Nothing of it is stored.</summary>
    /// <param name="cancellationToken">Gives up.</param>
    [HttpPost("look")]
    [RequestSizeLimit(SharedFile.LargestFile)]
    public Task<IActionResult> Look(CancellationToken cancellationToken) =>
        ReadAsync(content => share.LookAsync(content, cancellationToken), cancellationToken);

    /// <summary>Takes captures over from a file, which is the body of the request.</summary>
    /// <param name="captures">Which, by their place in the file. Left out: all.</param>
    /// <param name="comparison">Whether to save the comparison in it.</param>
    /// <param name="cancellationToken">Stops after the capture it is at; what was stored stays.</param>
    [HttpPost("import")]
    [RequestSizeLimit(SharedFile.LargestFile)]
    public Task<IActionResult> Import([FromQuery] int[]? captures, [FromQuery] bool comparison, CancellationToken cancellationToken) =>
        ReadAsync(content => share.ImportAsync(content, captures is { Length: > 0 } ? captures.ToHashSet() : null, comparison, cancellationToken), cancellationToken);

    private static string Version =>
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "2.0";

    private async Task<IActionResult> ReadAsync<T>(Func<Stream, Task<T>> read, CancellationToken cancellationToken)
    {
        // In memory and not in a file: an archive is read from its end, and this service writes nothing of a stranger's onto the drive.
        using var content = new MemoryStream(Request.ContentLength is > 0 and <= SharedFile.LargestFile and var length ? (int)length : 0);

        try
        {
            await Request.Body.CopyToAsync(content, cancellationToken);
            content.Position = 0;

            return Ok(await read(content));
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return Problem(
                title: "The file is too large.",
                detail: $"CapFrameX opens files of up to {SharedFile.LargestFile / 1024 / 1024} MB.",
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }
        catch (SharedFileException exception)
        {
            return Problem(title: "The file could not be opened.", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (ImportStoppedException exception)
        {
            return Problem(title: "The import was stopped.", detail: exception.Message, statusCode: StatusCodes.Status507InsufficientStorage);
        }
    }
}
