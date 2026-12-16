namespace CapFrameX.Service.Linux.Telemetry.FileSystem;

/// <summary>The file system of the machine the service runs on, over <c>System.IO</c>.</summary>
/// <remarks>
/// <para>
/// Every read opens the file, reads it to its end and closes it again. Files in <c>/proc</c>
/// report a length of zero and files in <c>/sys</c> one of a page whatever they hold, so nothing
/// here relies on a length: <see cref="File.ReadAllText(string)"/> reads until the kernel says
/// there is no more.
/// </para>
/// <para>
/// Not exercised by a test on a real kernel yet: the development machine and the CI runner are
/// Windows. Whether keeping the descriptors open and reading at offset zero is cheaper, and which
/// attributes tolerate it, is question T3 of the telemetry validation plan.
/// </para>
/// </remarks>
public sealed class LinuxFileSystem : ILinuxFileSystem
{
    /// <inheritdoc />
    public FileReadResult ReadText(string path)
    {
        try
        {
            return FileReadResult.Ok(File.ReadAllText(path));
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return FileReadResult.Unreadable(FileReadStatus.NotFound);
        }
        catch (UnauthorizedAccessException)
        {
            // .NET reports EACCES and EPERM as this.
            return FileReadResult.Unreadable(FileReadStatus.AccessDenied);
        }
        catch (Exception)
        {
            // An IOException for the errors a driver answers a read with, and whatever else a
            // path can provoke: none of it may leave a telemetry port.
            return FileReadResult.Unreadable(FileReadStatus.Failed);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string> ListDirectory(string path)
    {
        try
        {
            var names = new List<string>();

            foreach (var entry in Directory.EnumerateFileSystemEntries(path))
            {
                if (Path.GetFileName(entry) is { Length: > 0 } name)
                {
                    names.Add(name);
                }
            }

            return names;
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <inheritdoc />
    public bool Exists(string path)
    {
        try
        {
            return File.Exists(path) || Directory.Exists(path);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public string? ReadLink(string path)
    {
        try
        {
            // The link's own text, not its resolved target: resolving is done component by
            // component in LinuxFileSystemExtensions.Canonicalize, because sysfs links are relative
            // to the real directory they sit in, which the path leading to them does not show.
            return new FileInfo(path).LinkTarget;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
