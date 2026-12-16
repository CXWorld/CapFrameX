using System.Diagnostics.CodeAnalysis;

namespace CapFrameX.Service.Linux.Telemetry.FileSystem;

/// <summary>How reading a kernel file ended.</summary>
public enum FileReadStatus
{
    /// <summary>The file was read.</summary>
    Ok,

    /// <summary>There is no such file.</summary>
    NotFound,

    /// <summary>
    /// The file exists and this user may not read it: <c>EACCES</c> or <c>EPERM</c>. The energy
    /// counters of RAPL answer so for everyone but root.
    /// </summary>
    AccessDenied,

    /// <summary>
    /// The read failed for another reason. Drivers answer a read with an error while their device
    /// cannot say anything: <c>ENODATA</c> from a fan that is not connected, <c>EAGAIN</c> or
    /// <c>EIO</c> from a bus that timed out.
    /// </summary>
    Failed,
}

/// <summary>The outcome of reading a text file.</summary>
/// <param name="Status">How the read ended.</param>
/// <param name="Text">The file's whole content when it was read, otherwise <c>null</c>.</param>
public readonly record struct FileReadResult(FileReadStatus Status, string? Text)
{
    /// <summary>Whether the file was read; <see cref="Text"/> is its content then.</summary>
    [MemberNotNullWhen(true, nameof(Text))]
    public bool IsOk => Status == FileReadStatus.Ok && Text is not null;

    /// <summary>A file that was read.</summary>
    /// <param name="text">Its content.</param>
    public static FileReadResult Ok(string text) => new(FileReadStatus.Ok, text);

    /// <summary>A read that ended without content.</summary>
    /// <param name="status">Why.</param>
    public static FileReadResult Unreadable(FileReadStatus status) =>
        new(status == FileReadStatus.Ok ? FileReadStatus.Failed : status, null);
}

/// <summary>
/// Everything the Linux telemetry source does with a file system: read a small text file, list a
/// directory, ask whether something exists, read where a symbolic link points.
/// </summary>
/// <remarks>
/// <para>
/// The kernel publishes its sensors as files under <c>/proc</c> and <c>/sys</c>, so this interface
/// is the whole boundary between the source and the machine. It exists because the source is
/// developed and tested where there is no Linux kernel: the tests hand it a file system in memory
/// that holds what a real machine shows. A directory tree on disk would not do, since names such
/// as <c>intel-rapl:0</c> are not valid file names on Windows.
/// </para>
/// <para>
/// Paths are absolute POSIX paths with forward slashes. No member throws: a file that vanished, a
/// permission that is missing and a driver that answers with an error are ordinary answers here.
/// </para>
/// </remarks>
public interface ILinuxFileSystem
{
    /// <summary>Reads a text file as a whole.</summary>
    /// <param name="path">The file.</param>
    FileReadResult ReadText(string path);

    /// <summary>
    /// The names of the entries of a directory, without their path and in no particular order;
    /// empty when the directory does not exist or cannot be listed.
    /// </summary>
    /// <param name="path">The directory; symbolic links in it are followed.</param>
    IReadOnlyList<string> ListDirectory(string path);

    /// <summary>Whether a file or a directory exists at the path, following symbolic links.</summary>
    /// <param name="path">The path.</param>
    bool Exists(string path);

    /// <summary>
    /// The target of the symbolic link at the path exactly as the link stores it - sysfs links are
    /// relative, <c>../../devices/platform/coretemp.0</c> - or <c>null</c> when the path is not a
    /// symbolic link or does not exist.
    /// </summary>
    /// <param name="path">
    /// The link. Callers hand in a path whose directories are resolved already, as
    /// <see cref="LinuxFileSystemExtensions.Canonicalize"/> does, so an implementation need not
    /// follow links above the last component.
    /// </param>
    string? ReadLink(string path);
}
