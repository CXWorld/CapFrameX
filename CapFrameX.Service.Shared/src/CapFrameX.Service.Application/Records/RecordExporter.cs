using System.IO.Compression;
using System.Text;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Data;
using CapFrameX.Service.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Records;

/// <summary>A capture as the file CapFrameX 1.x would have written.</summary>
/// <param name="Name">What to call the file.</param>
/// <param name="Text">What is in it.</param>
/// <param name="CreatedAt">When the capture was taken, in UTC.</param>
public sealed record ExportedCapture(string Name, string Text, DateTime CreatedAt);

/// <summary>What an archive has in it.</summary>
/// <param name="Exported">Captures in it.</param>
/// <param name="Total">Captures that were to be in it.</param>
public readonly record struct ExportedArchive(int Exported, int Total)
{
    /// <summary>
    /// The comment at the end of the archive. The answer has begun long before the last capture is read, so what became of it cannot
    /// stand in its head: an archive without this line is not whole.
    /// </summary>
    public string Comment => $"CapFrameX export: {Exported} of {Total}";
}

/// <summary>
/// Gives captures out as files of CapFrameX 1.x, which 1.9 opens and an import reads.
/// </summary>
/// <remarks>
/// The way out of the database, which is the only place a capture of 2.0 is kept: for a copy, for somebody else, and for the way back to 1.9.
/// Of a record that points at its file it is that file. Nothing is written here: what becomes of it, the caller decides, so no path of a
/// client's has to be taken.
/// </remarks>
/// <param name="context">The service database.</param>
/// <param name="logger">Records what could not be read.</param>
public sealed class RecordExporter(CapFrameXDbContext context, ILogger<RecordExporter> logger)
{
    /// <summary>What an archive says of the captures that are not in it.</summary>
    public const string Missing = "Not exported.txt";

    // Windows takes 255 letters for a name and 1.x's folders are deep.
    private const int LongestStem = 150;

    /// <summary>The name of the file for a record: that of the file it came from, or the one 1.x would have given it.</summary>
    /// <param name="record">The record.</param>
    public static string NameOf(Session record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var name = (record.SourceFilePath ?? record.ImportedFrom) is { Length: > 0 } origin
            ? LegacyCaptureRecordWriter.FileNameOf(origin)
            : LegacyCaptureRecordWriter.FileName(record.ProcessName, DateTime.SpecifyKind(record.CreatedAt, DateTimeKind.Utc).ToLocalTime());
        var stem = Path.GetFileNameWithoutExtension(name);

        return stem.Length <= LongestStem ? name : stem[..LongestStem].TrimEnd(' ', '.') + Path.GetExtension(name);
    }

    /// <summary>Reads one capture.</summary>
    /// <param name="id">Identity of the record.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public async Task<(RecordLoad Load, ExportedCapture? Capture)> ReadAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var record = await context.Sessions
            .AsNoTracking()
            .Include(session => session.Runs)
            .FirstOrDefaultAsync(session => session.Id == id, cancellationToken);

        if (record is null)
        {
            return (new RecordLoad(RecordLoadStatus.NotIndexed, null, $"No record with id '{id}' is indexed."), null);
        }

        var runs = record.Runs.OrderBy(run => run.RunIndex).ToArray();
        string text;

        if (StoredRecordFactory.HasCapture(runs))
        {
            try
            {
                text = StoredRecordFactory.ToFile(record, runs);
            }
            catch (DamagedCaptureException exception)
            {
                logger.LogWarning(exception, "Record '{Id}' could not be exported.", id);

                return (new RecordLoad(RecordLoadStatus.Unreadable, null, $"{NameOf(record)}: {exception.Message}"), null);
            }
        }
        else if (record.SourceFilePath is { Length: > 0 } path)
        {
            try
            {
                text = await UserFiles.ReadTextAsync(path, cancellationToken);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(exception, "'{Path}' could not be read for an export.", path);

                return (new RecordLoad(RecordLoadStatus.Unreadable, null, $"'{path}' could not be read: {exception.Message}"), null);
            }
        }
        else
        {
            return (new RecordLoad(RecordLoadStatus.NoSourceFile, null, $"Record '{id}' holds no capture and points at no file."), null);
        }

        return (new RecordLoad(RecordLoadStatus.Ok, null, null), new ExportedCapture(NameOf(record), text, record.CreatedAt));
    }

    /// <summary>The records of an export that are there, the oldest first.</summary>
    /// <param name="ids">Those the user chose; <c>null</c> for all.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    public async Task<IReadOnlyList<Guid>> FindAsync(IReadOnlyCollection<Guid>? ids, CancellationToken cancellationToken = default)
    {
        var all = await context.Sessions
            .AsNoTracking()
            .OrderBy(record => record.CreatedAt)
            .ThenBy(record => record.Id)
            .Select(record => record.Id)
            .ToListAsync(cancellationToken);

        // Sorted out here: a query takes only so many parameters, and nobody has so many records that their ids would matter.
        return ids is null ? all : [.. all.Where(ids.ToHashSet().Contains)];
    }

    /// <summary>Writes captures into a ZIP archive, one read after the other: it needs the memory of the largest, not of all.</summary>
    /// <param name="ids">The records (<see cref="FindAsync"/>).</param>
    /// <param name="to">Where the archive goes. It is written from its beginning to its end and never read.</param>
    /// <param name="cancellationToken">Gives up; what has been written is no archive then.</param>
    public Task<ExportedArchive> WriteAsync(IReadOnlyList<Guid> ids, Stream to, CancellationToken cancellationToken = default) =>
        WriteAsync(ids, to, about: null, cancellationToken);

    /// <summary>The same with a text about it.</summary>
    /// <param name="ids">The records.</param>
    /// <param name="to">Where the archive goes.</param>
    /// <param name="about">The name and the text of one more file, once it is known what each record is called in the archive.</param>
    /// <param name="cancellationToken">Gives up.</param>
    public async Task<ExportedArchive> WriteAsync(
        IReadOnlyList<Guid> ids, Stream to, Func<IReadOnlyDictionary<Guid, string>, (string Name, string Text)>? about, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(to);

        // Windows makes no difference between two names by their case, and an archive goes from one system to the other.
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var missing = new StringBuilder();
        var files = new Dictionary<Guid, string>();

        await using var archive = await ZipArchive.CreateAsync(to, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, cancellationToken);

        foreach (var id in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (load, capture) = await ReadAsync(id, cancellationToken);

            if (capture is null)
            {
                missing.AppendLine(load.Error);

                continue;
            }

            await AddAsync(files[id] = Free(capture.Name), capture.Text, DateTime.SpecifyKind(capture.CreatedAt, DateTimeKind.Utc).ToLocalTime());
        }

        if (about?.Invoke(files) is { } text)
        {
            await AddAsync(text.Name, text.Text, DateTime.Now);
        }

        if (missing.Length > 0)
        {
            await AddAsync(Missing, missing.ToString(), DateTime.Now);
        }

        var result = new ExportedArchive(files.Count, ids.Count);
        archive.Comment = result.Comment;
        logger.LogInformation("Export: {Exported} of {Total} captures.", files.Count, ids.Count);

        return result;

        async Task AddAsync(string name, string text, DateTime time)
        {
            // Of real captures the fastest leaves 40 % at 200 MB a second; the next one a quarter, at a quarter of the speed.
            var entry = archive.CreateEntry(name, CompressionLevel.Fastest);

            if (time.Year is >= 1980 and < 2108)
            {
                entry.LastWriteTime = time;
            }

            await using var content = await entry.OpenAsync(cancellationToken);
            await content.WriteAsync(Encoding.UTF8.GetBytes(text), cancellationToken);
        }

        string Free(string name)
        {
            var free = name;

            for (var number = 2; !names.Add(free); number++)
            {
                free = $"{Path.GetFileNameWithoutExtension(name)}-{number}{Path.GetExtension(name)}";
            }

            return free;
        }
    }
}
