using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Data;
using CapFrameX.Service.Data.Models;
using CapFrameX.Service.Records;
using Microsoft.EntityFrameworkCore;

namespace CapFrameX.Service.Application.Records;

/// <summary>What was found out about a file that no record points at (<see cref="CaptureFile"/>).</summary>
internal static class KnownFiles
{
    /// <summary>Keeps it for the next scan; saved with whatever else the context holds.</summary>
    /// <param name="context">The service database.</param>
    /// <param name="path">The file.</param>
    /// <param name="file">Its size and time before it was read.</param>
    /// <param name="sessionId">The record that has the capture in it; <c>null</c> where there is none in it.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    public static async Task RememberAsync(
        this CapFrameXDbContext context,
        string path,
        UserFile file,
        Guid? sessionId,
        CancellationToken cancellationToken)
    {
        var known = await context.CaptureFiles.FindAsync([path], cancellationToken);

        if (known is null)
        {
            known = new CaptureFile { Path = path };
            context.CaptureFiles.Add(known);
        }

        known.Size = file.Length;
        known.ModifiedUtc = file.ModifiedUtc;
        known.IndexVersion = RecordIndexPlanner.CurrentIndexVersion;
        known.SessionId = sessionId;
    }

    /// <summary>
    /// For a record that becomes another capture, because its file has: what else had the one it was is none of its copies any more, and the
    /// next scan has to look at it again. Left as it is, that capture would be in the folder and not in the list.
    /// </summary>
    /// <param name="context">The service database.</param>
    /// <param name="sessionId">The record.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    public static Task ForgetCopiesAsync(this CapFrameXDbContext context, Guid sessionId, CancellationToken cancellationToken) =>
        context.CaptureFiles.Where(known => known.SessionId == sessionId).ExecuteDeleteAsync(cancellationToken);

    /// <summary>Whether a file still is what it was, so that there is nothing to be learnt from reading it.</summary>
    /// <param name="known">What was found out.</param>
    /// <param name="size">Its size now.</param>
    /// <param name="modifiedUtc">Its time now.</param>
    public static bool StillHolds(this CaptureFile known, long size, DateTime modifiedUtc) =>
        known.Size == size
        && known.ModifiedUtc == modifiedUtc
        && (known.SessionId is not null || known.IndexVersion >= RecordIndexPlanner.CurrentIndexVersion);
}
