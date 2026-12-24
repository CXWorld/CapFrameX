using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace CapFrameX.Service.Windows.Platform.Files;

/// <summary>Where a file or folder really is, with every link on the way followed.</summary>
[SupportedOSPlatform("windows")]
internal static partial class RealPath
{
    private const uint AnyShare = 7;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;
    private const uint OpenReparsePoint = 0x00200000;
    private const uint DeleteAccess = 0x00010000;

    /// <summary>Of something that is open.</summary>
    /// <param name="handle">Its handle.</param>
    /// <returns>Its path with a drive's letter or a share; <c>null</c> where Windows has none for it.</returns>
    public static string? Of(SafeFileHandle handle)
    {
        var path = new char[1024];
        var length = GetFinalPathNameByHandle(handle, ref path[0], (uint)path.Length, 0);

        if (length >= path.Length)
        {
            path = new char[length + 1];
            length = GetFinalPathNameByHandle(handle, ref path[0], (uint)path.Length, 0);
        }

        if (length == 0 || length >= path.Length)
        {
            return null;
        }

        const string share = @"\\?\UNC\";
        const string prefix = @"\\?\";
        var real = new string(path, 0, (int)length);

        return real.StartsWith(share, StringComparison.OrdinalIgnoreCase) ? @"\\" + real[share.Length..]
            : real.StartsWith(prefix, StringComparison.Ordinal) && real.Length > 6 && real[5] == ':' ? real[prefix.Length..]
            : null;
    }

    /// <summary>Of a file or folder.</summary>
    /// <param name="path">Its name.</param>
    /// <returns>Its path; <c>null</c> where there is none, or none that may be looked at.</returns>
    public static string? Of(string path)
    {
        using var handle = CreateFile(path, 0, AnyShare, 0, OpenExisting, BackupSemantics, 0);

        return handle.IsInvalid ? null : Of(handle);
    }

    /// <summary>
    /// Of a folder that need not exist: of the first one above it that does, with the rest behind it.
    /// </summary>
    /// <param name="folder">Its full path.</param>
    public static string OfWhatThereIs(string folder)
    {
        var rest = new Stack<string>();

        for (var above = Path.TrimEndingDirectorySeparator(folder); above is not null; above = Path.GetDirectoryName(above))
        {
            if (Of(above) is { } real)
            {
                return rest.Aggregate(real, Path.Combine);
            }

            rest.Push(Path.GetFileName(above));
        }

        return folder;
    }

    /// <summary>Opens a file, or a link as the link it is, for being deleted. Nothing happens to it by that.</summary>
    /// <param name="path">The file.</param>
    /// <returns>Its handle; invalid where it may not be deleted.</returns>
    public static SafeFileHandle OpenToDelete(string path) => CreateFile(path, DeleteAccess, AnyShare, 0, OpenExisting, OpenReparsePoint, 0);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetFinalPathNameByHandle(SafeFileHandle file, ref char path, uint length, uint flags);
}
