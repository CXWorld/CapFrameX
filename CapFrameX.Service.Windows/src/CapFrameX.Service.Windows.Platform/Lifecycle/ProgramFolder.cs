using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace CapFrameX.Service.Windows.Platform.Lifecycle;

/// <summary>
/// Whether only administrators can change the program that is about to be started as one without a question.
/// </summary>
/// <remarks>
/// <para>
/// The scheduled task starts the service with administrator rights and without a prompt (Windows service plan 2.2). If a program
/// without them could put a file of its own there, or a folder of its own in the place of one on the way, it would have them with the
/// next start. So the task is only registered for a folder where that is impossible: every folder down to the program, and
/// every file and folder beside and below it, belongs to an administrator and is writable for nobody else.
/// </para>
/// <para>
/// The user counts as somebody else, although he may be an administrator: until he confirms a prompt, his programs run without the rights.
/// Rules that deny are not counted in favour of a folder. A folder this cannot judge is refused.
/// </para>
/// </remarks>
[SupportedOSPlatform("windows")]
internal static partial class ProgramFolder
{
    // On an object of the installation itself.
    private const FileSystemRights Change =
        FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.DeleteSubdirectoriesAndFiles
        | FileSystemRights.Delete | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    // On a folder above it: what is needed to put another one in its place. New files beside it do no harm.
    private const FileSystemRights Replace =
        FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.Delete | FileSystemRights.ChangePermissions
        | FileSystemRights.TakeOwnership;

    // The root of a drive cannot be renamed or deleted, and everybody may do so on paper on a second drive.
    private const FileSystemRights ReplaceInRoot = Replace & ~FileSystemRights.Delete;

    // GENERIC_ALL and GENERIC_WRITE, which a rule may name instead.
    private const FileSystemRights Generic = (FileSystemRights)0x50000000;

    private static readonly HashSet<SecurityIdentifier> Administrative =
    [
        new(WellKnownSidType.LocalSystemSid, null),
        new(WellKnownSidType.BuiltinAdministratorsSid, null),
        // TrustedInstaller, the owner of Windows' own files.
        new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"),
        // Stand for the owner, who is looked at by himself.
        new(WellKnownSidType.CreatorOwnerSid, null),
        new("S-1-3-4"),
    ];

    /// <summary>Where a folder really is, with every link on the way followed.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>Its path; <c>null</c> where it is not on a fixed drive of this PC.</returns>
    public static string? Locate(string folder)
    {
        using var handle = CreateFile(folder, 0, 7, 0, 3, 0x02000000, 0);

        if (handle.IsInvalid)
        {
            return null;
        }

        var path = new char[1024];
        var length = GetFinalPathNameByHandle(handle, ref path[0], (uint)path.Length, 0);

        if (length == 0 || length >= path.Length)
        {
            return null;
        }

        const string prefix = @"\\?\";
        var real = new string(path, 0, (int)length);

        // Else a share, \\?\UNC\..., or a volume without a letter.
        return real.StartsWith(prefix, StringComparison.Ordinal) && real.Length > 6 && real[5] == ':'
            && new DriveInfo(real[4..7]).DriveType == DriveType.Fixed
            ? real[4..]
            : null;
    }

    /// <summary>Who else can change the program.</summary>
    /// <param name="folder">Its folder, from <see cref="Locate"/>.</param>
    /// <returns>The first finding, phrased as "x can change y"; <c>null</c> where only administrators can.</returns>
    public static string? WhoElseCanChange(string folder) =>
        WhoElseCanChange(folder, entry => entry is DirectoryInfo directory ? directory.GetAccessControl(Read) : ((FileInfo)entry).GetAccessControl(Read));

    /// <summary>The same with permissions from somewhere else, for a test: it cannot give anything to an administrator.</summary>
    internal static string? WhoElseCanChange(string folder, Func<FileSystemInfo, FileSystemSecurity> permissions)
    {
        try
        {
            var directory = new DirectoryInfo(folder);

            for (var above = directory.Parent; above is not null; above = above.Parent)
            {
                if (SomebodyElse(permissions(above), above.Parent is null ? ReplaceInRoot : Replace) is { } account)
                {
                    return $"{account} can replace folders in '{above.FullName}'";
                }
            }

            if (SomebodyElse(permissions(directory), Change) is { } owner)
            {
                return $"{owner} can change '{directory.FullName}'";
            }

            foreach (var entry in directory.EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false }))
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    return $"'{entry.FullName}' is a link to another place";
                }

                if (SomebodyElse(permissions(entry), Change) is { } other)
                {
                    return $"{other} can change '{entry.FullName}'";
                }
            }

            return null;
        }
        catch (SystemException exception)
        {
            return $"the permissions of '{folder}' could not be read ({exception.Message})";
        }
    }

    /// <summary>The first account that is not administrative and has one of the rights, or the object itself.</summary>
    internal static string? SomebodyElse(FileSystemSecurity security, FileSystemRights rights)
    {
        // Whoever owns it can give himself every right.
        if (security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner)
        {
            return "an unknown owner";
        }

        if (!Administrative.Contains(owner))
        {
            return Name(owner);
        }

        foreach (FileSystemAccessRule rule in security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType == AccessControlType.Allow
                && !rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly)
                && (rule.FileSystemRights & (rights | Generic)) != 0
                && rule.IdentityReference is SecurityIdentifier account
                && !Administrative.Contains(account))
            {
                return Name(account);
            }
        }

        return null;
    }

    /// <summary>The rights that count on the installation's own files and folders.</summary>
    internal static FileSystemRights OnTheProgram => Change;

    /// <summary>The rights that count on the folders above it.</summary>
    internal static FileSystemRights OnTheWay => Replace;

    private const AccessControlSections Read = AccessControlSections.Access | AccessControlSections.Owner;

    private static string Name(SecurityIdentifier account)
    {
        try
        {
            return account.Translate(typeof(NTAccount)).Value;
        }
        catch (SystemException)
        {
            return account.Value;
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetFinalPathNameByHandle(SafeFileHandle file, ref char path, uint length, uint flags);
}
