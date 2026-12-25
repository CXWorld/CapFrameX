using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Data;
using CapFrameX.Service.Data.Models;
using CapFrameX.Service.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Records;

/// <summary>How a change to a record went.</summary>
public enum RecordChangeStatus
{
    /// <summary>It was applied.</summary>
    Ok,

    /// <summary>Nothing about the record differed from what was asked for.</summary>
    Unchanged,

    /// <summary>No record with that identity is indexed.</summary>
    NotIndexed,

    /// <summary>The record neither points at a capture nor holds one, so there is nothing to change.</summary>
    NoCapture,

    /// <summary>The file is there but could not be read.</summary>
    Unreadable,

    /// <summary>The file could not be written, and is unchanged.</summary>
    NotWritable,

    /// <summary>The file could not be moved to the trash, and is still there.</summary>
    NotRemovable,
}

/// <summary>The outcome of one change.</summary>
/// <param name="Status">How it went.</param>
/// <param name="Error">What went wrong, phrased for the caller.</param>
public readonly record struct RecordChange(RecordChangeStatus Status, string? Error = null)
{
    /// <summary>Whether the record is now what the caller asked for.</summary>
    public bool IsSuccess => Status is RecordChangeStatus.Ok or RecordChangeStatus.Unchanged;
}

/// <summary>
/// Changes a record: its editable fields, or its existence.
/// </summary>
/// <remarks>
/// <para>
/// Where a record points at its file, both go through that, because the file is the record. An edit is written into it so
/// the correction survives being copied to another machine and CapFrameX 1.x reads it too. The index is brought up to date immediately
/// afterwards rather than left to the folder watcher, so the next request answers with what just happened.
/// </para>
/// <para>Where a record holds its capture, an edit is one of the row. The file it came from is left as it is.</para>
/// <para>
/// A deletion ends in the platform's trash either way - a record is hours of
/// benchmarking that cannot be recaptured. A capture whose file is still in the capture folder goes there as that file, which would
/// bring the record back with the next scan otherwise; one that has none any more is written as a file for it.
/// </para>
/// </remarks>
/// <param name="context">The service database.</param>
/// <param name="reader">Reads the capture files.</param>
/// <param name="writer">Writes them back.</param>
/// <param name="index">Re-projects a record after its file changed.</param>
/// <param name="options">Says where the capture folder is.</param>
/// <param name="gate">Keeps the folder scan and an import out meanwhile.</param>
/// <param name="trash">Moves a capture to the platform's trash.</param>
/// <param name="events">Tells the frontend what changed.</param>
/// <param name="logger">Records what was changed and what refused to be.</param>
public sealed class RecordStore(
    CapFrameXDbContext context,
    RecordFileReader reader,
    RecordFileWriter writer,
    RecordIndex index,
    RecordIndexOptions options,
    RecordGate gate,
    IFileTrash trash,
    IBridgeEventPublisher events,
    ILogger<RecordStore> logger)
{
    /// <summary>Applies a patch to one record, where its capture is: in the file, or in the database.</summary>
    /// <param name="id">Identity of the record.</param>
    /// <param name="edit">What to change; a field left out is left alone.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    public async Task<RecordChange> EditAsync(Guid id, RecordEdit edit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(edit);

        using var turn = await gate.EnterAsync(cancellationToken);
        var record = await context.Sessions.FirstOrDefaultAsync(session => session.Id == id, cancellationToken);

        if (record is null)
        {
            return NotIndexed(id);
        }

        var change = record.SourceFilePath is { Length: > 0 } path
            ? await EditFileAsync(id, path, edit, cancellationToken)
            : await EditRowAsync(record, edit, cancellationToken);

        if (change.Status == RecordChangeStatus.Ok)
        {
            events.Publish(BridgeEventTypes.RecordsChanged, new RecordsChangedDto(0, 1, 0));
            logger.LogInformation("Record '{Id}' was edited.", id);
        }

        return change;
    }

    /// <summary>Moves one record's capture to the trash and drops it from the index.</summary>
    /// <param name="id">Identity of the record.</param>
    /// <param name="cancellationToken">Cancels the removal.</param>
    public async Task<RecordChange> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        using var turn = await gate.EnterAsync(cancellationToken);
        var record = await context.Sessions.FirstOrDefaultAsync(session => session.Id == id, cancellationToken);

        if (record is null)
        {
            return NotIndexed(id);
        }

        if (record.SourceFilePath is { Length: > 0 } source && !index.Follows(source))
        {
            return new RecordChange(RecordChangeStatus.NotRemovable, Elsewhere(source));
        }

        string? path;
        var written = false;

        try
        {
            path = record.SourceFilePath is { Length: > 0 } own ? own : await FileInTheFolderAsync(record, cancellationToken);

            if (path is null)
            {
                path = await WriteForTheTrashAsync(record, cancellationToken);
                written = path is not null;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Writing record '{Id}' for the trash failed.", id);

            return new RecordChange(RecordChangeStatus.NotRemovable, $"The capture could not be written for the trash: {exception.Message}");
        }

        if (path is not null)
        {
            var result = await trash.MoveAsync(path, cancellationToken);

            if (!result.IsRemoved)
            {
                // The row stays: a record the list no longer shows while its file is still in the
                // folder would come back on the next scan anyway, under a new identity.
                logger.LogWarning("Trashing '{Path}' failed: {Error}", path, result.Error);

                if (written)
                {
                    UserFiles.Delete(path);
                }

                return new RecordChange(RecordChangeStatus.NotRemovable, result.Error);
            }
        }

        context.Sessions.Remove(record);
        await context.SaveChangesAsync(cancellationToken);

        events.Publish(BridgeEventTypes.RecordsChanged, new RecordsChangedDto(0, 0, 1));
        logger.LogInformation("Record '{Id}' was moved to the trash.", id);

        return new RecordChange(RecordChangeStatus.Ok);
    }

    private async Task<RecordChange> EditFileAsync(Guid id, string path, RecordEdit edit, CancellationToken cancellationToken)
    {
        if (!index.Follows(path))
        {
            return new RecordChange(RecordChangeStatus.NotWritable, Elsewhere(path));
        }

        var read = await reader.ReadAsync(path, cancellationToken);

        if (!read.IsSuccess)
        {
            return new RecordChange(RecordChangeStatus.Unreadable, read.Error);
        }

        try
        {
            if (!await writer.EditAsync(path, edit, cancellationToken))
            {
                // Nothing was written: that would change the file's timestamp, wake the watcher and
                // re-index a record for nothing.
                return new RecordChange(RecordChangeStatus.Unchanged);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Editing '{Path}' failed.", path);

            return new RecordChange(RecordChangeStatus.NotWritable, $"'{path}' could not be written: {exception.Message}");
        }

        await index.RefreshAsync(id, cancellationToken);

        return new RecordChange(RecordChangeStatus.Ok);
    }

    private async Task<RecordChange> EditRowAsync(Session record, RecordEdit edit, CancellationToken cancellationToken)
    {
        if (!await HoldsCaptureAsync(record.Id, cancellationToken))
        {
            return new RecordChange(RecordChangeStatus.NoCapture, $"Record '{record.Id}' holds no capture and points at no file.");
        }

        var changed = false;

        record.GameName = Edited(record.GameName, edit.GameName) ?? string.Empty;
        record.Comment = Edited(record.Comment, edit.Comment);
        record.Processor = Edited(record.Processor, edit.Processor) ?? string.Empty;
        record.Gpu = Edited(record.Gpu, edit.Gpu) ?? string.Empty;
        record.SystemRam = Edited(record.SystemRam, edit.SystemRam);
        record.Motherboard = Edited(record.Motherboard, edit.Motherboard);
        record.ResolutionInfo = Edited(record.ResolutionInfo, edit.ResolutionInfo);

        if (!changed)
        {
            return new RecordChange(RecordChangeStatus.Unchanged);
        }

        // What tells a cached copy of the capture from this one.
        record.UpdatedAt = DateTime.UtcNow;
        await context.SaveChangesAsync(cancellationToken);

        return new RecordChange(RecordChangeStatus.Ok);

        string? Edited(string? now, string? wanted)
        {
            if (wanted is null || string.Equals(now ?? string.Empty, wanted, StringComparison.Ordinal))
            {
                return now;
            }

            changed = true;

            return wanted;
        }
    }

    /// <summary>
    /// The file a record took its capture from, if it is in the capture folder and still that file. One that lies elsewhere is not the
    /// library's to move, and one that was changed since may be something else.
    /// </summary>
    private async Task<string?> FileInTheFolderAsync(Session record, CancellationToken cancellationToken)
    {
        if (record.ImportedFrom is not { Length: > 0 } path || !index.Follows(path) || UserFiles.Look(path) is not { } file)
        {
            return null;
        }

        return await context.CaptureFiles.AnyAsync(
            known => known.Path == path && known.SessionId == record.Id && known.Size == file.Length && known.ModifiedUtc == file.ModifiedUtc,
            cancellationToken)
            ? path
            : null;
    }

    /// <summary>Writes the capture a record holds into the capture folder, where the trash can restore it to; <c>null</c> where it holds none.</summary>
    private async Task<string?> WriteForTheTrashAsync(Session record, CancellationToken cancellationToken)
    {
        var runs = await context.SessionRuns
            .AsNoTracking()
            .Where(run => run.SessionId == record.Id)
            .OrderBy(run => run.RunIndex)
            .ToListAsync(cancellationToken);

        if (!StoredRecordFactory.HasCapture(runs))
        {
            return null;
        }

        var folder = options.CaptureDirectory;
        var path = LegacyCaptureRecordWriter.FreePath(folder, RecordExporter.NameOf(record));

        UserFiles.CreateFolder(folder);

        // Not under its own name until it is whole, and gone again before the watcher has let the folder settle.
        var temporary = path + RecordFileWriter.TemporaryExtension;
        // Of a damaged capture what can be read of it: the user wants it gone, and there will be nothing else of it.
        await UserFiles.WriteTextAsync(temporary, StoredRecordFactory.ToFile(record, runs, withoutDamaged: true), cancellationToken);
        UserFiles.Move(temporary, path);

        return path;
    }

    private Task<bool> HoldsCaptureAsync(Guid id, CancellationToken cancellationToken) =>
        context.SessionRuns.Where(run => run.SessionId == id).AnyAsync(StoredRecordFactory.IsHeld, cancellationToken);

    private static RecordChange NotIndexed(Guid id) => new(RecordChangeStatus.NotIndexed, $"No record with id '{id}' is indexed.");

    // Until the next scan a record of the folder before this one, else a line somebody wrote into the database.
    private static string Elsewhere(string path) => $"'{path}' is not in the capture folder.";
}
