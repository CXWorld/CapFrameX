using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Data;
using CapFrameX.Service.Records;
using Microsoft.EntityFrameworkCore;

namespace CapFrameX.Service.Application.Records;

/// <summary>A folder worth offering to import from.</summary>
/// <param name="Path">The folder.</param>
/// <param name="Origin">Where the suggestion came from, so the user can tell them apart.</param>
/// <param name="Files">The capture files in it and its subfolders whose captures are not in the database, one for each as far as is known.</param>
public sealed record ImportSource(string Path, string Origin, IReadOnlyList<RecordFile> Files)
{
    /// <summary>How many there are.</summary>
    public int CaptureCount => Files.Count;

    /// <summary>
    /// How large they are together. In the database a capture takes about as much: it is kept as the text it was in its file.
    /// </summary>
    public long Bytes => Files.Sum(file => file.Size);
}

/// <summary>
/// Decides which captures an import offers: those that are files so far.
/// </summary>
/// <remarks>
/// <para>
/// Where an earlier CapFrameX kept its captures is the platform's knowledge and comes through
/// <see cref="ILegacyCaptureLocator"/>; CapFrameX 1.x is a Windows application, so the Windows host
/// has a locator for it. What is decided here is the same everywhere: a folder is offered once and a file in one of them only,
/// and only if there is something in it that the database has not got.
/// </para>
/// <para>
/// The folder the service watches is one of them. CapFrameX 1.x keeps its captures in the same place unless told otherwise, and there
/// the scan makes records that point at the files. An import has these take their captures in.
/// </para>
/// <para>
/// A capture that lies there twice, as one downloaded from the cloud does, is offered once, with its record's own file: the list shows
/// it once, and the question beside it must not speak of more. Copies the scan has not come to yet are not known as such.
/// </para>
/// </remarks>
/// <param name="context">The service database.</param>
/// <param name="options">Says which folder the service watches.</param>
/// <param name="locators">The host's knowledge of where earlier versions kept captures; none on a platform that had none.</param>
public sealed class ImportSources(CapFrameXDbContext context, RecordIndexOptions options, IEnumerable<ILegacyCaptureLocator> locators)
{
    /// <summary>What the folder the service watches is called where no earlier version is known to have used it.</summary>
    public const string WatchedOrigin = "Capture folder";

    /// <summary>The folders worth offering now.</summary>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    public async Task<IReadOnlyList<ImportSource>> FindAsync(CancellationToken cancellationToken = default)
    {
        var known = await context.CaptureFiles
            .AsNoTracking()
            .Select(file => new { File = file, IsHeld = file.Session != null && file.Session.SourceFilePath == null })
            .ToListAsync(cancellationToken);

        // Imported before the service kept what it knows about files.
        var origins = await context.Sessions
            .Where(record => record.SourceFilePath == null && record.ImportedFrom != null)
            .Select(record => record.ImportedFrom!)
            .ToListAsync(cancellationToken);

        var pointedAt = await context.Sessions
            .Where(record => record.SourceFilePath != null)
            .Select(record => new { record.Id, Path = record.SourceFilePath! })
            .ToListAsync(cancellationToken);

        var files = known.DistinctBy(entry => entry.File.Path, options.PathComparer).ToDictionary(entry => entry.File.Path, options.PathComparer);
        var held = new HashSet<string>(origins, options.PathComparer);
        held.ExceptWith(pointedAt.Select(record => record.Path));
        var own = pointedAt.ToDictionary(record => record.Id, record => record.Path);

        return Suggest(
            [.. locators.SelectMany(locator => locator.Locate()), new LegacyCaptureFolder(options.CaptureDirectory, WatchedOrigin)],
            file => files.TryGetValue(file.Path, out var entry) && entry.File.StillHolds(file.Size, file.ModifiedUtc)
                ? entry.IsHeld || entry.File.SessionId is not { } record || HasItsOwn(record, file.Path)
                : held.Contains(file.Path),
            options.PathComparer);

        // Where that is gone, the copy is what there is to import.
        bool HasItsOwn(Guid record, string copy) =>
            own.TryGetValue(record, out var path) && !options.PathComparer.Equals(path, copy) && UserFiles.Exists(path);
    }

    /// <summary>The folders worth offering, each holding at least one capture to import.</summary>
    /// <param name="folders">Where captures are, the one to be named first at the beginning.</param>
    /// <param name="settled">Whether there is nothing to import from a file: its capture is in the database or comes from another file, or it is no capture.</param>
    /// <param name="pathComparer">How the platform tells two paths apart; case counts when none is given.</param>
    public static IReadOnlyList<ImportSource> Suggest(
        IEnumerable<LegacyCaptureFolder> folders,
        Func<RecordFile, bool>? settled = null,
        StringComparer? pathComparer = null)
    {
        ArgumentNullException.ThrowIfNull(folders);

        // 1.x often has the folder it shows inside the one it writes to, and once is enough for each file.
        var counted = new HashSet<string>(pathComparer ?? StringComparer.Ordinal);
        var sources = new List<ImportSource>();

        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder.Path) || !Path.IsPathRooted(folder.Path))
            {
                continue;
            }

            var files = In(folder.Path).Where(file => counted.Add(file.Path) && settled?.Invoke(file) != true).ToList();

            if (files.Count > 0)
            {
                sources.Add(new ImportSource(folder.Path, folder.Origin, files));
            }
        }

        return sources;
    }

    /// <summary>The capture files of a folder and its subfolders, without those the user may not read; none where there is no folder.</summary>
    /// <param name="directory">The folder.</param>
    public static IReadOnlyList<RecordFile> In(string directory)
    {
        try
        {
            if (!UserFiles.FolderExists(directory))
            {
                return [];
            }

            // One spelling for a folder that is named with a separator at its end and without one, or by way of "..".
            var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            var files = new List<RecordFile>();

            foreach (var path in UserFiles.List(folder, "*" + RecordFileReader.Extension, recursive: true, withoutClosed: true))
            {
                if (UserFiles.Look(path) is { } file)
                {
                    files.Add(new RecordFile(path, file.Length, file.ModifiedUtc));
                }
            }

            return files;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
