using System.Text;

namespace CapFrameX.Service.Core.Platform;

/// <summary>What there is to know about a file without reading it.</summary>
/// <param name="Length">Its size in bytes.</param>
/// <param name="ModifiedUtc">When it was written last.</param>
public readonly record struct UserFile(long Length, DateTime ModifiedUtc);

/// <summary>
/// The user's files and folders: settings, captures, designs, the database, the log, and what the service leaves for its window.
/// </summary>
/// <remarks>
/// <para>
/// Every one of them is touched through here, with the rights the host's <see cref="IUserFileAccess"/> gives. That is not left to whoever
/// writes the next line: a test goes through the compiled code and fails where <see cref="File"/>, <see cref="Directory"/> and
/// the like are used elsewhere (<c>FileUseTests</c>). What ships with the program is read directly.
/// </para>
/// <para>
/// One for the whole process and not handed in, so that nobody can be without it. The host says it before it touches the first folder,
/// and the API refuses to start where it did not.
/// </para>
/// </remarks>
public static class UserFiles
{
    private static readonly UTF8Encoding Text = new(encoderShouldEmitUTF8Identifier: false);

    private static IUserFileAccess _access = new OwnFileAccess();

    /// <summary>With whose rights.</summary>
    public static IUserFileAccess Access => Volatile.Read(ref _access);

    /// <summary>Says with whose rights, once, at the start of the host.</summary>
    /// <param name="access">The platform's.</param>
    public static void UseAccess(IUserFileAccess access)
    {
        ArgumentNullException.ThrowIfNull(access);

        Volatile.Write(ref _access, access);
    }

    /// <summary>Whether there is a file.</summary>
    /// <param name="path">The file.</param>
    public static bool Exists(string path) => Access.Use(path, () => File.Exists(path));

    /// <summary>Whether there is a folder.</summary>
    /// <param name="path">The folder.</param>
    public static bool FolderExists(string path) => Access.Use(path, () => Directory.Exists(path));

    /// <summary>Looks at a file.</summary>
    /// <param name="path">The file.</param>
    /// <returns>Its size and time; <c>null</c> where there is none, or none that can be seen.</returns>
    public static UserFile? Look(string path) =>
        Access.Use<UserFile?>(path, () =>
        {
            var file = new FileInfo(path);

            return file.Exists ? new UserFile(file.Length, file.LastWriteTimeUtc) : null;
        });

    private static int ByFolderAndName(string one, string other)
    {
        var folders = StringComparer.OrdinalIgnoreCase.Compare(Path.GetDirectoryName(one), Path.GetDirectoryName(other));

        if (folders != 0)
        {
            return folders;
        }

        var names = StringComparer.OrdinalIgnoreCase.Compare(Path.GetFileName(one), Path.GetFileName(other));

        // Linux has "a.json" beside "A.json".
        return names != 0 ? names : StringComparer.Ordinal.Compare(one, other);
    }

    /// <summary>The files of a folder.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="pattern">Which ones, such as <c>*.json</c>.</param>
    /// <param name="recursive">Whether to look into its folders too.</param>
    /// <param name="withoutClosed">
    /// Whether folders in it that the user may not read are left out. Else they are an error: whoever takes what is missing for deleted
    /// must not take those for it.
    /// </param>
    /// <returns>
    /// Their full paths, those of a folder by name and before those of its folders. Windows lists them so, Linux in the order of the file
    /// system, and of two copies of one capture the first is the one its record belongs to. A list and no sequence: that one would go on
    /// reading with other rights.
    /// </returns>
    public static IReadOnlyList<string> List(string folder, string pattern, bool recursive = false, bool withoutClosed = false) =>
        Access.Use(folder, () =>
        {
            var files = Directory.GetFiles(folder, pattern, new EnumerationOptions
            {
                RecurseSubdirectories = recursive,
                IgnoreInaccessible = withoutClosed,
                AttributesToSkip = 0,
                MatchType = MatchType.Win32,
            });
            Array.Sort(files, ByFolderAndName);

            return files;
        });

    /// <summary>Reads a text.</summary>
    /// <param name="path">The file.</param>
    public static string ReadText(string path) => Access.Use(path, () => File.ReadAllText(path));

    /// <summary>Reads a text.</summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static Task<string> ReadTextAsync(string path, CancellationToken cancellationToken = default) =>
        Access.UseAsync(path, () => File.ReadAllTextAsync(path, cancellationToken));

    /// <summary>Reads a file.</summary>
    /// <param name="path">The file.</param>
    public static byte[] ReadBytes(string path) => Access.Use(path, () => File.ReadAllBytes(path));

    /// <summary>Writes a text as UTF-8, over what was there.</summary>
    /// <param name="path">The file.</param>
    /// <param name="text">The text.</param>
    public static void WriteText(string path, string text) => Use(path, () => File.WriteAllText(path, text, Text));

    /// <summary>Writes a text as UTF-8, over what was there.</summary>
    /// <param name="path">The file.</param>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    public static Task WriteTextAsync(string path, string text, CancellationToken cancellationToken = default) =>
        UseAsync(path, () => File.WriteAllTextAsync(path, text, Text, cancellationToken));

    /// <summary>Creates an empty file that whoever may read another one may read, and nobody else.</summary>
    /// <param name="path">The file. There must be none, nor a link of that name.</param>
    /// <param name="model">The other one.</param>
    public static void CreateLike(string path, string model) => Use(path, () =>
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };

#pragma warning disable CA1416 // Where a file has no such permissions, it has them from its folder like the other one, and there is nothing to do.
        try
        {
            options.UnixCreateMode = File.GetUnixFileMode(model);
        }
        catch (PlatformNotSupportedException)
        {
        }

        using var created = new FileStream(path, options);

        // What the process takes away from every new file is given to this one.
        if (options.UnixCreateMode is { } mode)
        {
            File.SetUnixFileMode(created.SafeFileHandle, mode);
        }
#pragma warning restore CA1416
    });

    /// <summary>Moves a file, over one of the new name.</summary>
    /// <param name="from">The file.</param>
    /// <param name="to">Its new name.</param>
    public static void Move(string from, string to) => Use(to, () => File.Move(from, to, overwrite: true));

    /// <summary>Deletes a file; none is no error. Never a capture: those go to the trash (<see cref="IFileTrash"/>).</summary>
    /// <param name="path">The file.</param>
    public static void Delete(string path) => Use(path, () => File.Delete(path));

    /// <summary>Deletes a folder that is empty.</summary>
    /// <param name="folder">The folder.</param>
    /// <exception cref="IOException">There is something in it, or it is not there.</exception>
    public static void DeleteEmptyFolder(string folder) => Use(folder, () => Directory.Delete(folder, recursive: false));

    /// <summary>Creates a folder and those above it; one that is there is no error.</summary>
    /// <param name="folder">The folder.</param>
    public static void CreateFolder(string folder) => Use(folder, () => Directory.CreateDirectory(folder));

    /// <summary>Opens a file. What was opened stays that file, whatever happens to its name.</summary>
    /// <param name="path">The file.</param>
    /// <param name="mode">Whether it has to be there.</param>
    /// <param name="access">To read, to write, or both.</param>
    /// <param name="share">What others may do meanwhile.</param>
    /// <param name="options">Such as to delete it when it is closed.</param>
    public static FileStream Open(string path, FileMode mode, FileAccess access, FileShare share, FileOptions options = FileOptions.None) =>
        Access.Use(path, () => new FileStream(path, mode, access, share, bufferSize: 4096, options));

    /// <summary>Watches the files of a folder and of those in it.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="pattern">Which files.</param>
    /// <param name="changed">Hears of every file that is new, gone, renamed or written, more than once for one change.</param>
    /// <param name="failed">Hears that changes were lost, or that the folder is gone.</param>
    /// <returns>To be disposed of when nobody listens any more.</returns>
    public static IDisposable Watch(string folder, string pattern, Action changed, Action<Exception> failed) =>
        Access.Use(folder, () =>
        {
            var watcher = new FileSystemWatcher(folder, pattern)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };

            watcher.Created += (_, _) => changed();
            watcher.Changed += (_, _) => changed();
            watcher.Deleted += (_, _) => changed();
            watcher.Renamed += (_, _) => changed();
            watcher.Error += (_, error) => failed(error.GetException());

            // This is what opens the folder.
            watcher.EnableRaisingEvents = true;

            return watcher;
        });

    /// <summary>Creates a folder where it is missing and makes sure that files can be written into it.</summary>
    /// <param name="folder">The folder.</param>
    /// <exception cref="IOException">They cannot, or there can be no such folder.</exception>
    /// <exception cref="UnauthorizedAccessException">The user may not.</exception>
    public static void RequireWritableFolder(string folder)
    {
        CreateFolder(folder);

        using var tried = Open(
            Path.Combine(folder, $".{Guid.NewGuid():N}.tmp"), FileMode.CreateNew, FileAccess.Write, FileShare.None, FileOptions.DeleteOnClose);
    }

    /// <summary>What the user can still write on the drive of a folder, in bytes.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns><c>null</c> where that cannot be found out, as for a share.</returns>
    public static long? FreeSpace(string folder) =>
        Access.Use<long?>(folder, () =>
        {
            try
            {
                return new DriveInfo(folder).AvailableFreeSpace;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return null;
            }
        });

    /// <summary>For what needs more than the above: see <see cref="IUserFileAccess.Use{T}"/>.</summary>
    /// <param name="path">The file or folder.</param>
    /// <param name="work">What to do.</param>
    public static void Use(string path, Action work)
    {
        ArgumentNullException.ThrowIfNull(work);

        Access.Use(path, () =>
        {
            work();

            return true;
        });
    }

    /// <summary>For what needs more than the above: see <see cref="IUserFileAccess.UseAsync{T}"/>.</summary>
    /// <param name="path">The file or folder.</param>
    /// <param name="work">What to do.</param>
    public static Task UseAsync(string path, Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        return Access.UseAsync(path, async () =>
        {
            await work();

            return true;
        });
    }
}
