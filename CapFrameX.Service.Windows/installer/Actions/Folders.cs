using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace CapFrameX.Setup.Actions;

/// <summary>The folder CapFrameX goes into, and the ones it was in.</summary>
internal static class Folders
{
    // To put another folder in the place of one: what must not be anybody else's on the way down to the program. As ProgramFolder of the
    // service has it, which refuses its scheduled task otherwise. This one runs on .NET Framework and cannot take that code.
    private const FileSystemRights Replace =
        FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.Delete | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    private const FileSystemRights Generic = (FileSystemRights)0x50000000;

    private static readonly HashSet<SecurityIdentifier> Administrative = new()
    {
        new(WellKnownSidType.LocalSystemSid, null),
        new(WellKnownSidType.BuiltinAdministratorsSid, null),
        // TrustedInstaller, the owner of Windows' own files.
        new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"),
        // Stand for the owner, who is looked at by himself.
        new(WellKnownSidType.CreatorOwnerSid, null),
        new("S-1-3-4"),
    };

    /// <summary>Why CapFrameX cannot be installed into a folder; <c>null</c> where it can.</summary>
    /// <param name="folder">The folder the user chose. It need not be there yet.</param>
    /// <param name="permissions">Those of a folder; for a test, which cannot give anything to an administrator.</param>
    public static string? WhyNot(string folder, Func<DirectoryInfo, FileSystemSecurity>? permissions = null)
    {
        permissions ??= directory => directory.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);

        try
        {
            var full = Path.GetFullPath(folder);
            var root = Path.GetPathRoot(full);

            if (root is not { Length: 3 } || root[1] != ':' || new DriveInfo(root).DriveType != DriveType.Fixed)
            {
                return "CapFrameX has to be on a fixed drive of this PC.";
            }

            if (With(full) == With(root))
            {
                return "CapFrameX needs a folder of its own and cannot be installed into the root of a drive.";
            }

            for (var above = new DirectoryInfo(full).Parent; above is { Parent: not null }; above = above.Parent)
            {
                if (!above.Exists)
                {
                    // The setup makes it, and gives it its permissions.
                    continue;
                }

                if (above.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    return $"'{above.FullName}' is a link to another place. Please choose the folder it leads to.";
                }

                if (SomebodyElse(permissions(above)) is { } account)
                {
                    return $"CapFrameX runs with administrator rights, so nobody else may be able to replace its folder. "
                        + $"In '{above.FullName}', {account} can. Please choose a folder in Program Files, or one directly on the drive, such as {root}CapFrameX.";
                }
            }

            return null;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException or SystemException)
        {
            return $"CapFrameX cannot be installed into '{folder}': {exception.Message}";
        }
    }

    /// <summary>
    /// Makes the folder, or takes one that is there: SYSTEM and administrators may do everything in it, everybody else read and run, and
    /// nothing comes from above.
    /// </summary>
    /// <remarks>
    /// A second drive gives everybody the right to change what is in a new folder, and then the service does not register its task: any
    /// program could take its place and would be administrator. Among the programs Windows' own permissions are right.
    /// </remarks>
    public static void Own(string folder)
    {
        var permissions = new DirectorySecurity();
        permissions.SetSecurityDescriptorSddlForm("O:BAD:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)");

        if (Directory.Exists(folder))
        {
            Directory.SetAccessControl(folder, permissions);
        }
        else
        {
            // Whatever is made on the way gets them too, and is in place with them, not a moment later.
            Directory.CreateDirectory(folder, permissions);
        }
    }

    /// <summary>
    /// Removes the folder of the service in which updates wait (<c>WindowsUpdateInstaller</c>), if it is one that only administrators can write to.
    /// </summary>
    /// <remarks>Everybody may make a folder below ProgramData. One of somebody else's stays: a link in it would lead the system anywhere.</remarks>
    /// <param name="programData">ProgramData.</param>
    /// <param name="log">Hears why it stays.</param>
    public static void RemoveUpdates(string programData, Action<string> log)
    {
        var folder = new DirectoryInfo(Path.Combine(programData, "CapFrameX Updates"));

        if (!folder.Exists)
        {
            return;
        }

        if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint) || SomebodyElse(folder.GetAccessControl()) is not null)
        {
            log($"'{folder.FullName}' is not CapFrameX' own and stays.");

            return;
        }

        folder.Delete(recursive: true);
    }

    /// <summary>Whether a folder lies where Windows itself sees to the permissions.</summary>
    public static bool IsAmongPrograms(string folder) =>
        new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(Environment.GetFolderPath)
            .Any(programs => programs.Length > 0 && IsWithin(folder, programs));

    /// <summary>Where 1.x was installed, as its setup wrote it down.</summary>
    /// <param name="machine">HKEY_LOCAL_MACHINE in the 64-bit and in the 32-bit view.</param>
    public static IReadOnlyList<string> OfEarlierVersions(params RegistryKey[] machine) =>
        machine
            .Select(view =>
            {
                using var key = view.OpenSubKey(@"SOFTWARE\CapFrameX");

                return key?.GetValue("InstallDir") as string;
            })
            .Where(folder => folder is not null && Path.IsPathRooted(folder) && Path.GetPathRoot(folder)!.Length < folder.TrimEnd('\\').Length)
            .Select(folder => Path.GetFullPath(folder!))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Whether something lies in a folder, or is that folder.</summary>
    public static bool IsWithin(string path, string folder) => With(path).StartsWith(With(folder), StringComparison.OrdinalIgnoreCase);

    private static string With(string folder) => folder.TrimEnd('\\', '/') + "\\";

    private static string? SomebodyElse(FileSystemSecurity security)
    {
        if (security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner)
        {
            return "an unknown owner";
        }

        if (!Administrative.Contains(owner))
        {
            return Name(owner);
        }

        return security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Where(rule => rule.AccessControlType == AccessControlType.Allow
                && !rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly)
                && (rule.FileSystemRights & (Replace | Generic)) != 0)
            .Select(rule => (SecurityIdentifier)rule.IdentityReference)
            .Where(account => !Administrative.Contains(account))
            .Select(Name)
            .FirstOrDefault();
    }

    private static string Name(SecurityIdentifier account)
    {
        try
        {
            return account.Translate(typeof(NTAccount)).Value;
        }
        catch (Exception exception) when (exception is IdentityNotMappedException or SystemException)
        {
            return account.Value;
        }
    }
}
