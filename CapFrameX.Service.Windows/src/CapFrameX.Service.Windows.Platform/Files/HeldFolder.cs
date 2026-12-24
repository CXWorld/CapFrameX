using System.Runtime.Versioning;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Platform.Files;

/// <summary>
/// A folder nobody can replace for as long as this is there, for what has to be done in it with administrator rights.
/// </summary>
/// <remarks>
/// A file of it is open. Windows then neither renames nor deletes the folder or one above it, and makes no link out of a folder that is
/// not empty. The file goes when it is closed, also with a service that is killed. Tried on Windows 11 on 2026-12-24, renaming
/// with POSIX semantics included.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class HeldFolder : IDisposable
{
    private readonly FileStream _file;

    private HeldFolder(string folder, FileStream file)
    {
        Folder = folder;
        _file = file;
    }

    /// <summary>Where it really is. Only this path is held, not one that leads there by a link.</summary>
    public string Folder { get; }

    /// <summary>Holds a folder, which is created where it is missing. Both happen with the user's rights.</summary>
    /// <param name="folder">The folder.</param>
    /// <exception cref="IOException">It cannot be held.</exception>
    /// <exception cref="UnauthorizedAccessException">The user may write nothing into it.</exception>
    public static HeldFolder Hold(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        UserFiles.CreateFolder(folder);

        // Others may read and write it, and nobody may delete it.
        var file = UserFiles.Open(
            Path.Combine(folder, $".{Guid.NewGuid():N}.held"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite, FileOptions.DeleteOnClose);

        if (RealPath.Of(file.SafeFileHandle) is { } real)
        {
            return new HeldFolder(Path.GetDirectoryName(real)!, file);
        }

        file.Dispose();

        throw new IOException($"Windows does not say where '{folder}' is.");
    }

    /// <summary>Lets go of it.</summary>
    public void Dispose() => _file.Dispose();
}
