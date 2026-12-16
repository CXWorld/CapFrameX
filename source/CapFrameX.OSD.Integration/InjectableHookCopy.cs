using System;
using System.IO;
using System.Security.Cryptography;

namespace CapFrameX.OSD.Integration
{
    /// <summary>
    /// The copy of the hook DLL that is injected. It lies in the user's LocalAppData, where any process
    /// of the user can write, and the elevated CapFrameX injects it into games. So the copy is used only
    /// while it holds exactly the bytes of the staged DLL, and it stays open without write or delete
    /// sharing until the injection is done, so nothing can swap it in between.
    /// </summary>
    internal sealed class InjectableHookCopy : IDisposable
    {
        private readonly FileStream _lock;

        private InjectableHookCopy(string path, FileStream fileLock)
        {
            Path = path;
            _lock = fileLock;
        }

        public string Path { get; }

        public void Dispose() => _lock.Dispose();

        /// <summary>
        /// Returns the verified copy of <paramref name="sourceDll"/> named <paramref name="fileName"/> in
        /// <paramref name="directory"/>, replacing a file of that name with other contents, or null. No
        /// folder between <paramref name="root"/> and the file may be a junction or a link: the copy and the
        /// cleanup of old copies would follow it with administrator rights.
        /// </summary>
        public static InjectableHookCopy Open(string sourceDll, string root, string directory, string fileName)
        {
            if (HasReparsePointBelow(root, directory))
                return null;

            Directory.CreateDirectory(directory);
            if (HasReparsePointBelow(root, directory))
                return null;

            byte[] expected;
            using (var source = new FileStream(sourceDll, FileMode.Open, FileAccess.Read, FileShare.Read))
                expected = SHA256.HashData(source);

            string target = System.IO.Path.Combine(directory, fileName);

            var copy = TryOpenVerified(target, expected);
            if (copy != null)
                return copy;

            if (File.Exists(target))
            {
                try { File.Delete(target); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
            }

            try { File.Copy(sourceDll, target, overwrite: false); }
            catch (IOException) { }

            return TryOpenVerified(target, expected);
        }

        private static InjectableHookCopy TryOpenVerified(string path, byte[] expected)
        {
            FileStream stream;
            try
            {
                stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }

            if (IsReparsePoint(path) || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(stream), expected))
            {
                stream.Dispose();
                return null;
            }

            return new InjectableHookCopy(path, stream);
        }

        private static bool HasReparsePointBelow(string root, string directory)
        {
            string fullRoot = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(root));
            for (var folder = new DirectoryInfo(directory); folder != null; folder = folder.Parent)
            {
                if (folder.FullName.Length <= fullRoot.Length)
                    return !string.Equals(folder.FullName, fullRoot, StringComparison.OrdinalIgnoreCase);

                if (folder.Exists && (folder.Attributes & FileAttributes.ReparsePoint) != 0)
                    return true;
            }

            return true;
        }

        private static bool IsReparsePoint(string path)
            => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    }
}
