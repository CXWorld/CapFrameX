using System.Buffers;
using System.Text;

namespace CapFrameX.Service.Linux.Telemetry.FileSystem;

/// <summary>The file system of the machine the service runs on, over <c>System.IO</c>.</summary>
/// <remarks>
/// <para>
/// Every read opens the file, reads it to its end and closes it again. Files in <c>/proc</c>
/// report a length of zero and files in <c>/sys</c> one of a page whatever they hold, so nothing
/// here relies on a length: a read goes on until the kernel says there is no more.
/// </para>
/// <para>
/// Run on a real kernel through the telemetry probe (kernel 7.2, 2026-12-17); no automated test
/// exercises it there, since the development machine and the CI runner are Windows. Whether
/// keeping the descriptors open and reading at offset zero is cheaper still, and which attributes
/// tolerate it, is question T3 of the telemetry validation plan and was not tried.
/// </para>
/// </remarks>
public sealed class LinuxFileSystem : ILinuxFileSystem
{
    // A page: no file of /sys is longer, and few of /proc are.
    private const int InitialBuffer = 4096;

    /// <inheritdoc />
    public FileReadResult ReadText(string path)
    {
        try
        {
            // The handle alone, without a stream and a reader over it: the files are a few
            // hundred bytes, and a pass reads dozens of them.
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            var buffer = ArrayPool<byte>.Shared.Rent(InitialBuffer);

            try
            {
                var length = 0;

                // Until the kernel says there is no more: a file of /proc may hand out less than
                // it has in one read.
                while (RandomAccess.Read(handle, buffer.AsSpan(length), length) is > 0 and var read)
                {
                    length += read;

                    if (length == buffer.Length)
                    {
                        var larger = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);

                        buffer.AsSpan(0, length).CopyTo(larger);
                        ArrayPool<byte>.Shared.Return(buffer);
                        buffer = larger;
                    }
                }

                return FileReadResult.Ok(Encoding.UTF8.GetString(buffer, 0, length));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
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
