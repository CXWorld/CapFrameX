using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using CapFrameX.Service.Windows.Platform.Files;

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
internal static class ProgramFolder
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
        var real = RealPath.Of(folder);

        // Else a share.
        return real is { Length: > 2 } && real[1] == ':' && new DriveInfo(real[..3]).DriveType == DriveType.Fixed ? real : null;
    }

    /// <summary>
    /// Who else can put a link into a folder or in its place, so that what an administrator writes there lands elsewhere.
    /// </summary>
    /// <remarks>
    /// Less than <see cref="WhoElseCanChange(string)"/> asks: the files in it do not count. The service itself makes one that is the
    /// user's, <c>service.token</c>, and nobody can make a folder or a link out of a file.
    /// </remarks>
    /// <param name="folder">The folder.</param>
    /// <returns>The first finding, or that it is on no fixed drive; <c>null</c> where only administrators can.</returns>
    public static string? WhoElseCanPutALink(string folder) => WhoElseCanPutALink(folder, directory => directory.GetAccessControl(Read));

    /// <summary>The same with permissions from somewhere else, for a test: it cannot give anything to an administrator.</summary>
    internal static string? WhoElseCanPutALink(string folder, Func<DirectoryInfo, FileSystemSecurity> permissions)
    {
        if (Locate(folder) is not { } real || !string.Equals(real, Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase))
        {
            return $"'{folder}' is a link to another place, or on no fixed drive";
        }

        return WhoElseCanChange(
            real,
            entry => permissions((DirectoryInfo)entry),
            directory => directory.EnumerateDirectories("*", Everything));
    }

    /// <summary>Who else can change the program.</summary>
    /// <param name="folder">Its folder, from <see cref="Locate"/>.</param>
    /// <returns>The first finding, phrased as "x can change y"; <c>null</c> where only administrators can.</returns>
    public static string? WhoElseCanChange(string folder) =>
        WhoElseCanChange(folder, entry => entry is DirectoryInfo directory ? directory.GetAccessControl(Read) : ((FileInfo)entry).GetAccessControl(Read));

    /// <summary>The same with permissions from somewhere else, for a test: it cannot give anything to an administrator.</summary>
    internal static string? WhoElseCanChange(string folder, Func<FileSystemInfo, FileSystemSecurity> permissions) =>
        WhoElseCanChange(folder, permissions, directory => directory.EnumerateFileSystemInfos("*", Everything));

    private static readonly EnumerationOptions Everything = new() { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };

    private static string? WhoElseCanChange(
        string folder, Func<FileSystemInfo, FileSystemSecurity> permissions, Func<DirectoryInfo, IEnumerable<FileSystemInfo>> below)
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

            foreach (var entry in below(directory))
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
}
