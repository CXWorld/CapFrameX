using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Analysis;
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

/// <summary>What one import did.</summary>
/// <param name="Imported">Captures that entered the database.</param>
/// <param name="AlreadyKnown">Captures the database already held.</param>
/// <param name="Failed">Files that could not be read.</param>
/// <param name="Errors">Why each of those failed, for the user to act on.</param>
public sealed record RecordImportResult(
    int Imported,
    int AlreadyKnown,
    int Failed,
    IReadOnlyList<string> Errors)
{
    /// <summary>Files the import looked at.</summary>
    public int Total => Imported + AlreadyKnown + Failed;
}

/// <summary>What became of one file.</summary>
public enum RecordImportStatus
{
    /// <summary>Its capture is a new record.</summary>
    Added,

    /// <summary>A record that pointed at a file holds its capture now.</summary>
    TakenIn,

    /// <summary>The database held the capture already.</summary>
    AlreadyKnown,

    /// <summary>It is no capture, or could not be read or stored.</summary>
    Failed,
}

/// <summary>What became of one file.</summary>
/// <param name="Status">Which.</param>
/// <param name="Reason">Why it failed: a sentence for the user, without the name of the file.</param>
/// <param name="Error">The same for a log, with it.</param>
public readonly record struct RecordImportOutcome(RecordImportStatus Status, string? Reason = null, string? Error = null)
{
    /// <summary>Whether a capture entered the database.</summary>
    public bool IsImported => Status is RecordImportStatus.Added or RecordImportStatus.TakenIn;
}

/// <summary>Nothing more can be written into the database, so there is no use in trying the next file. The message is for the user.</summary>
/// <param name="message">Why.</param>
/// <param name="inner">What the database said.</param>
public sealed class ImportStoppedException(string message, Exception inner) : Exception(message, inner);

/// <summary>
/// Reads capture files into the database.
/// </summary>
/// <remarks>
/// <para>
/// An imported record keeps nothing but its origin on disk: the frames, the sensor readings and
/// everything else the file held are copied in, so the record survives the file being moved,
/// deleted or left on a drive that is not attached. That is what makes an import different from
/// the folder scan, which only points at files and depends on them staying put.
/// </para>
/// <para>
/// A capture is one record, however it came here. Where the scan has found it already, that record takes the capture in and stays the
/// one it is, with its id: a saved comparison goes on naming it. The files are read and never written.
/// </para>
/// <para>One file at a time, stored before the next is read: a folder of thousands needs the memory of its largest capture.</para>
/// </remarks>
/// <param name="context">The service database.</param>
/// <param name="reader">Reads the capture files.</param>
/// <param name="analysis">Computes the metrics the record list shows.</param>
/// <param name="options">Supplies the sparkline budget.</param>
/// <param name="gate">Keeps the folder scan out while a capture is looked up and stored.</param>
/// <param name="events">Tells the frontend that records arrived.</param>
/// <param name="logger">Records what was imported and what refused to be.</param>
public sealed class RecordImporter(
    CapFrameXDbContext context,
    RecordFileReader reader,
    AnalysisService analysis,
    RecordIndexOptions options,
    RecordGate gate,
    IBridgeEventPublisher events,
    ILogger<RecordImporter> logger)
{
    /// <summary>Name of the suite imported captures land in.</summary>
    public const string SuiteName = "Imported";

    /// <summary>Identity of that suite, fixed so a second import does not make a second one.</summary>
    public static readonly Guid SuiteId = new("b6f0f5c0-6a58-4a2f-9c3d-0a7f1c2e4d11");

    /// <summary>Imports every capture in a folder.</summary>
    /// <param name="directory">The folder to read.</param>
    /// <param name="recursive">Whether to look in its subfolders too.</param>
    /// <param name="cancellationToken">Cancels the import.</param>
    public async Task<RecordImportResult> ImportDirectoryAsync(
        string directory,
        bool recursive = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        if (!UserFiles.FolderExists(directory))
        {
            return new RecordImportResult(0, 0, 0, [$"'{directory}' does not exist."]);
        }

        return await ImportAsync(UserFiles.List(directory, "*" + RecordFileReader.Extension, recursive, withoutClosed: true), cancellationToken);
    }

    /// <summary>Imports the named capture files. What was imported before it was cancelled stays.</summary>
    /// <param name="paths">The files to read.</param>
    /// <param name="cancellationToken">Cancels the import.</param>
    public async Task<RecordImportResult> ImportAsync(
        IEnumerable<string> paths,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var added = 0;
        var takenIn = 0;
        var known = 0;
        var failed = 0;
        var errors = new List<string>();

        try
        {
            foreach (var path in paths)
            {
                var outcome = await ImportFileAsync(path, cancellationToken);

                switch (outcome.Status)
                {
                    case RecordImportStatus.Added:
                        added++;
                        break;
                    case RecordImportStatus.TakenIn:
                        takenIn++;
                        break;
                    case RecordImportStatus.AlreadyKnown:
                        known++;
                        break;
                    default:
                        failed++;

                        // Capped: a folder of a thousand unreadable files should not answer with a
                        // thousand lines, and the first few say what is wrong with them.
                        if (errors.Count < 20 && outcome.Error is not null)
                        {
                            errors.Add(outcome.Error);
                        }

                        break;
                }
            }
        }
        finally
        {
            if (added + takenIn > 0)
            {
                events.Publish(BridgeEventTypes.RecordsChanged, new RecordsChangedDto(added, takenIn, 0));
            }
        }

        logger.LogInformation(
            "Import: {Added} imported, {TakenIn} taken in from the files their records pointed at, {Known} already known, {Failed} unreadable.",
            added,
            takenIn,
            known,
            failed);

        return new RecordImportResult(added + takenIn, known, failed, errors);
    }

    /// <summary>Imports one file, and has stored it when it returns. Nobody is told; that is for who imports many.</summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellationToken">Cancels before it is stored.</param>
    /// <exception cref="ImportStoppedException">The database takes nothing more.</exception>
    public async Task<RecordImportOutcome> ImportFileAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        try
        {
            return await ImportFileAsync(path, into: null, cancellationToken);
        }
        catch (Exception exception) when (DatabaseProblem.Cause(exception) is { } cause)
        {
            if (DatabaseProblem.Of(exception) is { Lasts: true } problem)
            {
                throw new ImportStoppedException(problem.Message, exception);
            }

            logger.LogWarning(exception, "Importing '{Path}' failed.", path);

            return new RecordImportOutcome(
                RecordImportStatus.Failed, "The capture could not be stored in the database.", $"'{path}' could not be stored: {cause.Message}");
        }
        finally
        {
            // A capture is megabytes of text, and the context would keep each until the import ends.
            context.ChangeTracker.Clear();
        }
    }

    /// <summary>Imports a capture somebody has handed over, which is no file of this PC, and has stored it when it returns.</summary>
    /// <param name="name">What it was called.</param>
    /// <param name="text">The capture, as the text of a file of 1.x.</param>
    /// <param name="cancellationToken">Cancels before it is stored.</param>
    /// <returns>What became of it, and the record that has it: a new one, or the one that had the same runs before.</returns>
    /// <exception cref="ImportStoppedException">The database takes nothing more.</exception>
    public async Task<(RecordImportOutcome Outcome, Guid? Id)> ImportTextAsync(string name, string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        context.ChangeTracker.Clear();

        var read = reader.Parse(text, name);

        if (RecordRow.Try(ref read, name, analysis, options.SparklinePoints) is not { Summary.FrameCount: > 0 } row)
        {
            return (new RecordImportOutcome(RecordImportStatus.Failed, read.Reason ?? "The capture has no frames.", read.Error), null);
        }

        try
        {
            var packed = StoredRecordFactory.Pack(RecordFileParts.Read(text), read.Session!);

            using var turn = await gate.EnterAsync(cancellationToken);

            if (row.Hash is { } hash && await context.Sessions.AsNoTracking().FirstOrDefaultAsync(session => session.Hash == hash, cancellationToken) is { } same)
            {
                return (new RecordImportOutcome(RecordImportStatus.AlreadyKnown), same.Id);
            }

            // No origin: a name from another PC leads nowhere here. An export calls the file as 1.x would have.
            var record = new Session { Id = Guid.NewGuid(), SuiteId = await SuiteIdAsync(cancellationToken) };
            row.WriteTo(record);
            StoredRecordFactory.Hold(record, packed);
            context.Sessions.Add(record);
            await context.SaveChangesAsync(cancellationToken);

            return (new RecordImportOutcome(RecordImportStatus.Added), record.Id);
        }
        catch (Exception exception) when (DatabaseProblem.Cause(exception) is { } cause)
        {
            if (DatabaseProblem.Of(exception) is { Lasts: true } problem)
            {
                throw new ImportStoppedException(problem.Message, exception);
            }

            logger.LogWarning(exception, "Importing '{Name}' failed.", name);

            return (new RecordImportOutcome(
                RecordImportStatus.Failed, "The capture could not be stored in the database.", $"'{name}' could not be stored: {cause.Message}"), null);
        }
        finally
        {
            context.ChangeTracker.Clear();
        }
    }

    /// <param name="path">The file.</param>
    /// <param name="into">A record to take the capture in although it points at another file, which cannot be read.</param>
    /// <param name="cancellationToken">Cancels before it is stored.</param>
    private async Task<RecordImportOutcome> ImportFileAsync(string path, Guid? into, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        context.ChangeTracker.Clear();

        // Looked at before it is read: what is written meanwhile makes it another file to the next scan.
        if (UserFiles.Look(path) is not { } file)
        {
            return new RecordImportOutcome(RecordImportStatus.Failed, "The file is not there any more.", $"'{path}' does not exist.");
        }

        if (into is null && await IsHeldAsync(path, file, cancellationToken))
        {
            return new RecordImportOutcome(RecordImportStatus.AlreadyKnown);
        }

        var (content, read) = await reader.ReadWithTextAsync(path, cancellationToken);

        if (RecordRow.Try(ref read, path, analysis, options.SparklinePoints) is not { Summary.FrameCount: > 0 } row)
        {
            if (read.IsSuccess)
            {
                // The list shows such a file. There is nothing in it to be kept, and a record that held nothing could not be opened.
                read = RecordReadResult.NoCapture($"'{path}' has no frames.", "The capture has no frames.");
            }

            if (read.IsNoCapture)
            {
                using var turn = await gate.EnterAsync(cancellationToken);

                await context.RememberAsync(path, file, sessionId: null, cancellationToken);
                await context.SaveChangesAsync(cancellationToken);
            }

            return new RecordImportOutcome(RecordImportStatus.Failed, read.Reason, read.Error);
        }

        var capture = read.Session!;
        var packed = StoredRecordFactory.Pack(RecordFileParts.Read(content!), capture);
        Session? elsewhere = null;

        using (await gate.EnterAsync(cancellationToken))
        {
            if (UserFiles.Look(path) != file)
            {
                // The user has deleted the record meanwhile, and its file with it. It must not come back.
                return new RecordImportOutcome(
                    RecordImportStatus.Failed, "The file was deleted or changed while it was imported.", $"'{path}' was deleted or changed while it was read.");
            }

            var record = await RecordOfAsync(path, row.Hash, into, cancellationToken);

            if (record is null)
            {
                record = new Session { Id = Guid.NewGuid(), SuiteId = await SuiteIdAsync(cancellationToken) };
                row.WriteTo(record);
                Hold(record, path, file, packed);
                context.Sessions.Add(record);
                await context.RememberAsync(path, file, record.Id, cancellationToken);
                await context.SaveChangesAsync(cancellationToken);

                return new RecordImportOutcome(RecordImportStatus.Added);
            }

            if (record.SourceFilePath is null)
            {
                // Imported before the database kept all of it; the rest is still in the file.
                record.InfoJson ??= packed.Info;
                await context.RememberAsync(path, file, record.Id, cancellationToken);
                await context.SaveChangesAsync(cancellationToken);

                return new RecordImportOutcome(RecordImportStatus.AlreadyKnown);
            }

            if (into is not null || options.PathComparer.Equals(record.SourceFilePath, path))
            {
                await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

                if (into is null)
                {
                    if (record.Hash != row.Hash)
                    {
                        await context.ForgetCopiesAsync(record.Id, cancellationToken);
                    }

                    row.WriteTo(record);
                }

                await context.SessionRuns.Where(run => run.SessionId == record.Id).ExecuteDeleteAsync(cancellationToken);
                Hold(record, path, file, packed);
                context.SessionRuns.AddRange(record.Runs);
                await context.RememberAsync(path, file, record.Id, cancellationToken);
                await context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                return new RecordImportOutcome(RecordImportStatus.TakenIn);
            }

            elsewhere = record;
        }

        // A copy of a capture that a record points at, under another name. The record takes its own file in, which has the user's
        // corrections, and this one only if there is nothing to be had from that.
        if ((await ImportFileAsync(elsewhere.SourceFilePath!, into: null, cancellationToken)).Status != RecordImportStatus.TakenIn)
        {
            return await ImportFileAsync(path, elsewhere.Id, cancellationToken);
        }

        // Its own file may have become another capture since the last scan. Then this one is still to come.
        var again = await ImportFileAsync(path, into: null, cancellationToken);

        return again.Status == RecordImportStatus.AlreadyKnown ? new RecordImportOutcome(RecordImportStatus.TakenIn) : again;
    }

    /// <summary>Whether this very file has been taken in, so that it need not be read to find that out.</summary>
    private Task<bool> IsHeldAsync(string path, UserFile file, CancellationToken cancellationToken) =>
        context.CaptureFiles.AnyAsync(
            known => known.Path == path
                && known.Size == file.Length
                && known.ModifiedUtc == file.ModifiedUtc
                && known.Session != null
                && known.Session.SourceFilePath == null
                && known.Session.InfoJson != null,
            cancellationToken);

    /// <summary>The record a capture belongs to: by its identity, else the one that points at the file.</summary>
    private async Task<Session?> RecordOfAsync(string path, string? hash, Guid? into, CancellationToken cancellationToken)
    {
        if (into is { } id)
        {
            return await context.Sessions.FirstOrDefaultAsync(session => session.Id == id, cancellationToken);
        }

        if (hash is not null && await context.Sessions.FirstOrDefaultAsync(session => session.Hash == hash, cancellationToken) is { } same)
        {
            return same;
        }

        return await context.Sessions.FirstOrDefaultAsync(session => session.SourceFilePath == path, cancellationToken);
    }

    /// <summary>Puts the capture into the record, which from then on needs no file.</summary>
    private static void Hold(Session record, string path, UserFile file, PackedCapture capture)
    {
        // Where the capture is known from stays the file the record pointed at.
        record.ImportedFrom = record.SourceFilePath ?? path;
        record.SourceFilePath = null;
        record.SourceFileSize = file.Length;
        record.SourceModifiedUtc = file.ModifiedUtc;
        record.UpdatedAt = DateTime.UtcNow;
        StoredRecordFactory.Hold(record, capture);
    }

    private async Task<Guid> SuiteIdAsync(CancellationToken cancellationToken)
    {
        if (await context.Suites.AnyAsync(suite => suite.Id == SuiteId, cancellationToken))
        {
            return SuiteId;
        }

        var now = DateTime.UtcNow;

        context.Suites.Add(new Suite
        {
            Id = SuiteId,
            Name = SuiteName,
            Description = "Captures imported from files.",
            Type = SuiteType.Miscellaneous,
            CreatedAt = now,
            UpdatedAt = now,
        });

        return SuiteId;
    }
}
