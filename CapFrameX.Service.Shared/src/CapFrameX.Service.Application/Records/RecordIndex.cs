using CapFrameX.Service.Analysis;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Data;
using CapFrameX.Service.Data.Models;
using CapFrameX.Service.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Records;

/// <summary>
/// Brings the index in line with the capture folder.
/// </summary>
/// <remarks>
/// <para>
/// For a record that points at its file, the file stays the record. This only projects what the record list needs out of it, so
/// a folder the user fills by hand, a share, or captures written by CapFrameX 1.x are all in the
/// list without anything being copied or converted.
/// </para>
/// <para>
/// A record that holds its capture is not the folder's any more. Its file may lie there still and may change or go: the record stays as
/// it is, and only the first look at the file after each change costs reading it.
/// </para>
/// </remarks>
public sealed class RecordIndex
{
    /// <summary>Name of the suite that holds captures found in the folder.</summary>
    public const string DefaultSuiteName = "Captures";

    /// <summary>
    /// Identity of that suite. Fixed rather than generated so a rebuilt index does not leave a
    /// second one behind.
    /// </summary>
    public static readonly Guid DefaultSuiteId = new("b6f0f5c0-6a58-4a2f-9c3d-0a7f1c2e4d10");

    private readonly CapFrameXDbContext _context;
    private readonly RecordFileReader _reader;
    private readonly AnalysisService _analysis;
    private readonly RecordIndexOptions _options;
    private readonly RecordGate _gate;
    private readonly ILogger<RecordIndex> _logger;

    /// <summary>Creates the index over one database and one folder.</summary>
    /// <param name="context">The service database.</param>
    /// <param name="reader">Reads the capture files.</param>
    /// <param name="analysis">Computes the metrics the record list shows.</param>
    /// <param name="options">Which folder, and how the projection is built.</param>
    /// <param name="gate">Keeps an import out while a capture is looked up and stored.</param>
    /// <param name="logger">Receives what a scan did and what it could not read.</param>
    public RecordIndex(
        CapFrameXDbContext context,
        RecordFileReader reader,
        AnalysisService analysis,
        RecordIndexOptions options,
        RecordGate gate,
        ILogger<RecordIndex> logger)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _analysis = analysis ?? throw new ArgumentNullException(nameof(analysis));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _gate = gate ?? throw new ArgumentNullException(nameof(gate));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>Compares the folder against the index and applies the difference, one record at a time.</summary>
    /// <param name="cancellationToken">Cancels the scan. What it has found until then stays, and the next one goes on from there.</param>
    /// <param name="progress">Hears after every record what has been done so far.</param>
    public async Task<RecordIndexResult> ScanAsync(CancellationToken cancellationToken = default, Action<RecordIndexResult>? progress = null)
    {
        var plan = RecordIndexPlanner.Plan(
            OnDisk(),
            await IndexedAsync(cancellationToken),
            pathComparer: _options.PathComparer);

        var result = default(RecordIndexResult);

        // Removals first, and stored: a capture that was moved is a file that went and a file that
        // came with the same identity, and the one that came must not find the one that went.
        if (plan.Removed.Count > 0)
        {
            result = result with { Removed = await RemoveAsync(plan.Removed, cancellationToken) };
        }

        // Then what has changed, for the same reason: a capture whose file was moved aside for another one is a new file, and it must not
        // find the record that is about to become the other.
        foreach (var file in plan.Updated)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Count(await UpdateAsync(file, cancellationToken));
        }

        var known = plan.Added.Count > 0 ? await KnownAsync(cancellationToken) : [];

        foreach (var file in plan.Added)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (known.TryGetValue(file.Path, out var last) && last.StillHolds(file.Size, file.ModifiedUtc))
            {
                continue;
            }

            Count(await AddAsync(file, cancellationToken));
        }

        foreach (var id in await OutdatedAsync(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Count(await ProjectAgainAsync(id, cancellationToken));
        }

        if (!result.IsEmpty || result.Failed + result.Duplicates > 0)
        {
            _logger.LogInformation(
                "Record index: {Added} added, {Updated} updated, {Removed} removed, {Failed} unreadable, "
                + "{Duplicates} there already under another name in '{Directory}'.",
                result.Added,
                result.Updated,
                result.Removed,
                result.Failed,
                result.Duplicates,
                _options.CaptureDirectory);
        }

        return result;

        void Count(Found found)
        {
            result = found switch
            {
                Found.Added => result with { Added = result.Added + 1 },
                Found.Updated => result with { Updated = result.Updated + 1 },
                Found.Failed => result with { Failed = result.Failed + 1 },
                Found.Duplicate => result with { Duplicates = result.Duplicates + 1 },
                _ => result,
            };

            progress?.Invoke(result);
        }
    }

    /// <summary>What became of one file or record.</summary>
    private enum Found
    {
        Nothing,
        Added,
        Updated,
        Failed,
        Duplicate,
    }

    /// <summary>Drops the records whose files are gone, unless one has taken its capture in since they were listed.</summary>
    private async Task<int> RemoveAsync(IReadOnlyList<IndexedRecord> gone, CancellationToken cancellationToken)
    {
        using var turn = await _gate.EnterAsync(cancellationToken);
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        var removed = 0;

        foreach (var record in gone)
        {
            removed += await _context.Sessions
                .Where(session => session.Id == record.Id && session.SourceFilePath == record.Path)
                .ExecuteDeleteAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return removed;
    }

    /// <summary>A file no record points at, and that nothing is known about or that has changed.</summary>
    private async Task<Found> AddAsync(RecordFile file, CancellationToken cancellationToken)
    {
        // What one record left behind is not needed for the next.
        _context.ChangeTracker.Clear();

        if (await IsSettledAsync(file, cancellationToken))
        {
            return Found.Nothing;
        }

        var read = await _reader.ReadAsync(file.Path, cancellationToken);

        if (RecordRow.Try(ref read, file.Path, _analysis, _options.SparklinePoints) is not { } row)
        {
            _logger.LogDebug("Record index: {Error}", read.Error);

            if (read.IsNoCapture)
            {
                using var remembering = await _gate.EnterAsync(cancellationToken);

                await _context.RememberAsync(file.Path, Seen(file), sessionId: null, cancellationToken);
                await _context.SaveChangesAsync(cancellationToken);
            }

            return Found.Failed;
        }

        using var turn = await _gate.EnterAsync(cancellationToken);

        if (UserFiles.Look(file.Path) != Seen(file))
        {
            // Deleted by the user while it was read, or written once more: the watcher has heard of it.
            return Found.Nothing;
        }

        if (await HolderAsync(file.Path, row.Hash, cancellationToken) is { } holder)
        {
            // The identity is unique in the index, and one file that repeats it used to fail
            // the whole scan - an empty library for a folder that holds a cloud download.
            _logger.LogInformation("Record index: '{Path}' holds a capture that is there already; left out.", file.Path);

            if (holder.SourceFilePath is null && holder.ImportedFrom is { Length: > 0 } origin && !UserFiles.Exists(origin))
            {
                // The file of a record that holds its capture was moved or renamed: the record goes by the new name.
                holder.ImportedFrom = file.Path;
            }

            await _context.RememberAsync(file.Path, Seen(file), holder.Id, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);

            return Found.Duplicate;
        }

        var record = new Session { Id = Guid.NewGuid(), SuiteId = await SuiteIdAsync(cancellationToken) };
        row.WriteTo(record);
        PointAt(record, file);
        _context.Sessions.Add(record);

        // Another capture was in it before, or none.
        await _context.CaptureFiles.Where(known => known.Path == file.Path).ExecuteDeleteAsync(cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);

        return Found.Added;
    }

    /// <summary>A file that changed since its record was written, or whose record an older version wrote.</summary>
    private async Task<Found> UpdateAsync(RecordFile file, CancellationToken cancellationToken)
    {
        _context.ChangeTracker.Clear();

        var read = await _reader.ReadAsync(file.Path, cancellationToken);

        if (RecordRow.Try(ref read, file.Path, _analysis, _options.SparklinePoints) is not { } row)
        {
            // The row keeps the size and time it was indexed with, so the next scan sees the
            // file as changed again and retries it.
            _logger.LogDebug("Record index: {Error}", read.Error);

            return Found.Failed;
        }

        using var turn = await _gate.EnterAsync(cancellationToken);

        if (await _context.Sessions.FirstOrDefaultAsync(session => session.SourceFilePath == file.Path, cancellationToken) is not { } record)
        {
            // Between the listing and here somebody removed the row, and the next scan adds it, or the record has taken its capture in.
            return Found.Nothing;
        }

        if (row.Hash is not null && await _context.Sessions.AnyAsync(session => session.Hash == row.Hash && session.Id != record.Id, cancellationToken))
        {
            // Rewritten into a capture another record already is. The row keeps the size and
            // time it had, so the next scan looks at the file again.
            return Found.Duplicate;
        }

        if (record.Hash != row.Hash)
        {
            await _context.ForgetCopiesAsync(record.Id, cancellationToken);
        }

        row.WriteTo(record);
        PointAt(record, file);
        await _context.SaveChangesAsync(cancellationToken);

        return Found.Updated;
    }

    /// <summary>The records that hold their capture and were projected by an older version, or with settings that have changed.</summary>
    private Task<List<Guid>> OutdatedAsync(CancellationToken cancellationToken) =>
        _context.Sessions
            .Where(session => session.SourceFilePath == null && session.IndexVersion < RecordIndexPlanner.CurrentIndexVersion)
            .Select(session => session.Id)
            .ToListAsync(cancellationToken);

    private async Task<Found> ProjectAgainAsync(Guid id, CancellationToken cancellationToken)
    {
        _context.ChangeTracker.Clear();

        var stored = await _context.Sessions
            .AsNoTracking()
            .Include(session => session.Runs)
            .FirstOrDefaultAsync(session => session.Id == id, cancellationToken);

        if (stored is null)
        {
            return Found.Nothing;
        }

        var runs = stored.Runs.OrderBy(run => run.RunIndex).ToArray();
        var row = StoredRecordFactory.HasCapture(runs)
            ? RecordRow.Of(StoredRecordFactory.Rebuild(stored, runs), stored.ImportedFrom ?? stored.Id.ToString(), _analysis, _options.SparklinePoints)
            : null;

        using var turn = await _gate.EnterAsync(cancellationToken);

        if (await _context.Sessions.FirstOrDefaultAsync(session => session.Id == id, cancellationToken) is not { } record
            || record.UpdatedAt != stored.UpdatedAt)
        {
            // Deleted or corrected meanwhile; a corrected one is still outdated for the next scan.
            return Found.Nothing;
        }

        if (row is null)
        {
            record.IndexVersion = RecordIndexPlanner.CurrentIndexVersion;
        }
        else
        {
            row.WriteTo(record);
        }

        await _context.SaveChangesAsync(cancellationToken);

        return row is null ? Found.Nothing : Found.Updated;
    }

    /// <summary>
    /// Re-reads one record from its file.
    /// </summary>
    /// <remarks>
    /// After the service itself changed a capture, so the answer to the next request is the edited
    /// one rather than what the watcher will get round to in a second or two. It writes the file's
    /// new size and time as well, which is what keeps that scan from finding work that is already
    /// done. Whoever calls this has the <see cref="RecordGate"/>.
    /// </remarks>
    /// <param name="id">Identity of the record.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Whether the row now describes the file.</returns>
    public async Task<bool> RefreshAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var record = await _context.Sessions.FirstOrDefaultAsync(session => session.Id == id, cancellationToken);

        if (record?.SourceFilePath is not { Length: > 0 } path)
        {
            return false;
        }

        if (UserFiles.Look(path) is not { } info)
        {
            return false;
        }

        var read = await _reader.ReadAsync(path, cancellationToken);

        if (RecordRow.Try(ref read, path, _analysis, _options.SparklinePoints) is not { } row)
        {
            return false;
        }

        row.WriteTo(record);
        PointAt(record, new RecordFile(path, info.Length, info.ModifiedUtc));
        await _context.SaveChangesAsync(cancellationToken);

        return true;
    }

    /// <summary>Whether a file lies in the folder this index follows. The database says where a capture is, and it is a file of the user's.</summary>
    /// <param name="path">The file.</param>
    public bool Follows(string path)
    {
        return _options.Follows(path);
    }

    private List<RecordFile> OnDisk()
    {
        var directory = _options.CaptureDirectory;

        if (!UserFiles.FolderExists(directory))
        {
            // The folder appears when the user first captures. Until then there is nothing to
            // compare against - which is not the same as everything having been deleted, so the
            // plan below must not see an empty listing here.
            return [];
        }

        var files = new List<RecordFile>();

        foreach (var path in UserFiles.List(directory, "*" + RecordFileReader.Extension, recursive: true))
        {
            // Deleted between the listing and the look: it is simply not there.
            if (UserFiles.Look(path) is { } info)
            {
                files.Add(new RecordFile(path, info.Length, info.ModifiedUtc));
            }
        }

        return files;
    }

    private async Task<List<IndexedRecord>> IndexedAsync(CancellationToken cancellationToken)
    {
        var rows = await _context.Sessions
            .AsNoTracking()
            .Where(session => session.SourceFilePath != null)
            .Select(session => new
            {
                session.Id,
                session.SourceFilePath,
                session.SourceFileSize,
                session.SourceModifiedUtc,
                session.IndexVersion,
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(row => new IndexedRecord(
                row.Id,
                row.SourceFilePath!,
                row.SourceFileSize ?? 0,
                row.SourceModifiedUtc ?? default,
                row.IndexVersion))
            .ToList();
    }

    /// <summary>What is known about the files no record points at, by their paths.</summary>
    private async Task<Dictionary<string, CaptureFile>> KnownAsync(CancellationToken cancellationToken)
    {
        var known = new Dictionary<string, CaptureFile>(_options.PathComparer);

        foreach (var file in await _context.CaptureFiles.AsNoTracking().ToListAsync(cancellationToken))
        {
            known[file.Path] = file;
        }

        return known;
    }

    /// <summary>Whether an import has dealt with the file since the scan began: it goes through the same ones on the first start.</summary>
    private async Task<bool> IsSettledAsync(RecordFile file, CancellationToken cancellationToken) =>
        await _context.CaptureFiles.AsNoTracking().FirstOrDefaultAsync(known => known.Path == file.Path, cancellationToken) is { } known
        && known.StillHolds(file.Size, file.ModifiedUtc);

    /// <summary>
    /// The record that is the capture in a file already: the one of the same identity. A capture without one is told by its file alone,
    /// so the record that came from it stays its record when the file is written again.
    /// </summary>
    private Task<Session?> HolderAsync(string path, string? hash, CancellationToken cancellationToken) =>
        hash is null
            ? _context.CaptureFiles
                .Where(known => known.Path == path && known.Session != null && known.Session.Hash == null)
                .Select(known => known.Session)
                .FirstOrDefaultAsync(cancellationToken)
            : _context.Sessions.FirstOrDefaultAsync(session => session.Hash == hash, cancellationToken);

    private static UserFile Seen(RecordFile file) => new(file.Size, file.ModifiedUtc);

    private static void PointAt(Session record, RecordFile file)
    {
        record.SourceFilePath = file.Path;
        record.SourceFileSize = file.Size;
        record.SourceModifiedUtc = file.ModifiedUtc;
    }

    private async Task<Guid> SuiteIdAsync(CancellationToken cancellationToken)
    {
        var known = await _context.Suites.FindAsync([DefaultSuiteId], cancellationToken);

        if (known is not null)
        {
            return known.Id;
        }

        var now = DateTime.UtcNow;

        _context.Suites.Add(new Suite
        {
            Id = DefaultSuiteId,
            Name = DefaultSuiteName,
            Description = "Captures found in the capture folder.",
            Type = SuiteType.Miscellaneous,
            CreatedAt = now,
            UpdatedAt = now,
        });

        return DefaultSuiteId;
    }
}
