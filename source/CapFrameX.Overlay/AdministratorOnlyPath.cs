using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace CapFrameX.Overlay
{
    /// <summary>
    /// Tells whether only administrators, SYSTEM and TrustedInstaller can change a file or folder.
    /// What the elevated app registers machine-wide or runs has to lie in such a place, or any process
    /// of the user could replace it.
    /// </summary>
    public static class AdministratorOnlyPath
    {
        private const FileSystemRights ChangingRights = FileSystemRights.WriteData | FileSystemRights.AppendData
            | FileSystemRights.WriteExtendedAttributes | FileSystemRights.WriteAttributes | FileSystemRights.Delete
            | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

        private const int GenericWriteOrAll = 0x40000000 | 0x10000000;

        private static readonly SecurityIdentifier TrustedInstaller =
            new SecurityIdentifier("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");

        public static bool IsAdministratorOnly(string path)
        {
            FileSystemSecurity security = Directory.Exists(path)
                ? new DirectoryInfo(path).GetAccessControl()
                : new FileInfo(path).GetAccessControl();

            return IsAdministratorOnly(security);
        }

        internal static bool IsAdministratorOnly(FileSystemSecurity security)
        {
            if (!IsTrusted(security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier))
                return false;

            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                if (rule.AccessControlType != AccessControlType.Allow
                    || (rule.PropagationFlags & PropagationFlags.InheritOnly) != 0
                    || ((rule.FileSystemRights & ChangingRights) == 0 && ((int)rule.FileSystemRights & GenericWriteOrAll) == 0))
                    continue;

                if (!IsTrusted(rule.IdentityReference as SecurityIdentifier))
                    return false;
            }

            return true;
        }

        private static bool IsTrusted(SecurityIdentifier sid)
        {
            return sid != null
                && (sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)
                    || sid.IsWellKnown(WellKnownSidType.LocalSystemSid)
                    || sid.Equals(TrustedInstaller));
        }
    }
}
