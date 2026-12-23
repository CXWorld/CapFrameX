using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace CapFrameX.Overlay
{
    /// <summary>
    /// The copy of the portable version's Vulkan layers that gets registered. A registered layer is loaded by
    /// every Vulkan process, elevated ones and those of other users included, and the registration script runs
    /// elevated, so neither may lie where a process without administrator rights can change it. The portable
    /// version may run from any folder (Downloads, Desktop), so its <c>vulkan</c> folder is copied below
    /// <c>%ProgramData%\CapFrameX\VulkanLayer</c>, which only administrators and SYSTEM may change, and the
    /// script of the copy registers the copy.
    /// </summary>
    public static class PortableVulkanLayerCopy
    {
        private const FileSystemRights ReadAndExecute = FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize;

        public static string GetRoot()
            => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CapFrameX", "VulkanLayer");

        /// <summary>
        /// Copies <paramref name="layerFolder"/> into a folder of its own below <see cref="GetRoot"/> and returns
        /// that folder, or null with the reason in <paramref name="problem"/>. The other copies stay: games load
        /// one of them until this one is registered.
        /// </summary>
        public static string Prepare(string layerFolder, out string problem)
        {
            try
            {
                string root = GetRoot();
                string appData = Path.GetDirectoryName(root);
                if (!SecureFolder(appData, out problem) || !SecureFolder(root, out problem))
                    return null;

                string target = Path.Combine(root, ComputeTag(layerFolder));
                if (Directory.Exists(target) && FindExposedPath(target) != null)
                    Directory.Delete(target, recursive: true);

                if (!CopyVerified(layerFolder, target, out problem))
                    return null;

                string exposed = FindExposedPath(target);
                if (exposed != null)
                {
                    problem = $"{exposed} can be changed without administrator rights";
                    return null;
                }

                return target;
            }
            catch (SystemException ex)
            {
                problem = ex.Message;
                return null;
            }
        }

        /// <summary>
        /// A name that changes with the contents of the layer folder, so a newer build never overwrites the layer a
        /// running game still holds.
        /// </summary>
        internal static string ComputeTag(string layerFolder)
        {
            using var sha = SHA256.Create();
            foreach (string file in Directory.EnumerateFiles(layerFolder, "*", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                byte[] name = Encoding.UTF8.GetBytes(Path.GetRelativePath(layerFolder, file).ToLowerInvariant());
                byte[] content = File.ReadAllBytes(file);
                sha.TransformBlock(name, 0, name.Length, null, 0);
                sha.TransformBlock(content, 0, content.Length, null, 0);
            }

            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Convert.ToHexString(sha.Hash).Substring(0, 12).ToLowerInvariant();
        }

        /// <summary>
        /// Makes <paramref name="target"/> an exact copy of <paramref name="source"/>: a folder that holds anything
        /// else is deleted first, and every file is compared with its source afterwards.
        /// </summary>
        internal static bool CopyVerified(string source, string target, out string problem)
        {
            if (Directory.Exists(target) && !IsExactCopy(source, target))
                Directory.Delete(target, recursive: true);

            if (!Directory.Exists(target))
            {
                foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                {
                    string destination = Path.Combine(target, Path.GetRelativePath(source, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    File.Copy(file, destination, overwrite: false);
                }
            }

            if (IsExactCopy(source, target))
            {
                problem = null;
                return true;
            }

            problem = $"the copy in {target} does not match {source}";
            return false;
        }

        private static bool IsExactCopy(string source, string target)
        {
            if (IsReparsePoint(new DirectoryInfo(target)))
                return false;

            var sourceFiles = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(source, file))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var targetEntries = Directory.EnumerateFileSystemEntries(target, "*", SearchOption.AllDirectories).ToList();
            var targetFiles = targetEntries.Where(File.Exists)
                .Select(file => Path.GetRelativePath(target, file))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (!sourceFiles.SequenceEqual(targetFiles, StringComparer.OrdinalIgnoreCase)
                || targetEntries.Any(entry => (File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0))
                return false;

            return sourceFiles.All(file => HashFile(Path.Combine(source, file)).SequenceEqual(HashFile(Path.Combine(target, file))));
        }

        private static string FindExposedPath(string folder)
            => Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
                .Prepend(folder)
                .FirstOrDefault(path => !AdministratorOnlyPath.IsAdministratorOnly(path));

        private static byte[] HashFile(string path)
        {
            using var stream = File.OpenRead(path);
            return SHA256.HashData(stream);
        }

        /// <summary>
        /// Creates <paramref name="folder"/> or takes it over: owned by the administrators, changed only by them and
        /// SYSTEM, read by users and app containers (games that load the layer). Every user may create folders in
        /// %ProgramData%, so another one may have created it first.
        /// </summary>
        private static bool SecureFolder(string folder, out string problem)
        {
            var info = new DirectoryInfo(folder);
            if (IsReparsePoint(info))
            {
                problem = $"{folder} is a link";
                return false;
            }

            info.Create();
            info.Refresh();
            if (IsReparsePoint(info))
            {
                problem = $"{folder} is a link";
                return false;
            }

            var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            const InheritanceFlags inheritance = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

            var security = new DirectorySecurity();
            security.SetOwner(administrators);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(administrators, FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), ReadAndExecute, inheritance, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier("S-1-15-2-1"), ReadAndExecute, inheritance, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier("S-1-15-2-2"), ReadAndExecute, inheritance, PropagationFlags.None, AccessControlType.Allow));
            info.SetAccessControl(security);

            problem = null;
            return true;
        }

        /// <summary>
        /// Deletes every copy except <paramref name="keep"/>, or all of them when it is null. A copy that a game
        /// still holds stays.
        /// </summary>
        public static void RemoveCopies(string keep) => RemoveCopies(GetRoot(), keep);

        internal static void RemoveCopies(string root, string keep)
        {
            var info = new DirectoryInfo(root);
            if (!info.Exists || IsReparsePoint(info) || IsReparsePoint(info.Parent))
                return;

            foreach (string folder in Directory.EnumerateDirectories(root))
            {
                if (string.Equals(folder, keep, StringComparison.OrdinalIgnoreCase))
                    continue;

                try { Directory.Delete(folder, recursive: true); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
        }

        private static bool IsReparsePoint(DirectoryInfo folder)
            => folder.Exists && (folder.Attributes & FileAttributes.ReparsePoint) != 0;
    }
}
