using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Records;

namespace CapFrameX.Service.Application.Records;

/// <summary>A folder worth offering to import from.</summary>
/// <param name="Path">The folder.</param>
/// <param name="Origin">Where the suggestion came from, so the user can tell them apart.</param>
/// <param name="CaptureCount">How many capture files are in it, including its subfolders.</param>
public sealed record ImportSource(string Path, string Origin, int CaptureCount);

/// <summary>
/// Decides which folders a first import offers.
/// </summary>
/// <remarks>
/// Where an earlier CapFrameX kept its captures is the platform's knowledge and comes through
/// <see cref="ILegacyCaptureLocator"/>; CapFrameX 1.x is a Windows application, so the Windows host
/// has a locator for it. What is decided here is the same everywhere: a folder is offered once,
/// only if it exists and holds captures, and never if the service watches it already. That is the
/// whole of the legacy relationship - the service does not follow an earlier version's folder, it
/// offers to import from it once, and a user who says no is never asked again.
/// </remarks>
public static class ImportSources
{
    /// <summary>The folders worth offering, each holding at least one capture.</summary>
    /// <param name="folders">Where earlier versions kept captures, as the host's locators found them.</param>
    /// <param name="exclude">A folder the service already watches, which needs no import.</param>
    /// <param name="pathComparer">How the platform tells two paths apart; case counts when none is given.</param>
    public static IReadOnlyList<ImportSource> Suggest(
        IEnumerable<LegacyCaptureFolder> folders,
        string? exclude = null,
        StringComparer? pathComparer = null)
    {
        ArgumentNullException.ThrowIfNull(folders);

        var comparer = pathComparer ?? StringComparer.Ordinal;
        var sources = new List<ImportSource>();

        foreach (var folder in folders)
        {
            Add(sources, folder, exclude, comparer);
        }

        return sources;
    }

    /// <summary>How many capture files a folder holds, including its subfolders.</summary>
    /// <param name="directory">The folder to count.</param>
    public static int Count(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return 0;
        }

        try
        {
            return Directory
                .EnumerateFiles(directory, "*" + RecordFileReader.Extension, SearchOption.AllDirectories)
                .Count();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static void Add(List<ImportSource> sources, LegacyCaptureFolder folder, string? exclude, StringComparer comparer)
    {
        var directory = folder.Path;

        if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathRooted(directory) || !Directory.Exists(directory))
        {
            return;
        }

        // The folder the service watches is already in the index; offering it would import nothing
        // and only raise the question of why.
        if (exclude is not null && Same(directory, exclude, comparer))
        {
            return;
        }

        // A folder already suggested under another name - 1.x often has the observed folder inside
        // the capture root, and once is enough.
        if (sources.Any(source => Same(source.Path, directory, comparer)))
        {
            return;
        }

        var count = Count(directory);

        if (count > 0)
        {
            sources.Add(new ImportSource(directory, folder.Origin, count));
        }
    }

    private static bool Same(string left, string right, StringComparer comparer) =>
        comparer.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)));
}
