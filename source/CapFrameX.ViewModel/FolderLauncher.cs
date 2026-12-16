using System.Diagnostics;
using System.IO;

namespace CapFrameX.ViewModel
{
    /// <summary>
    /// Opens a configured folder in Explorer. The path comes from the settings, which any process of
    /// the user can edit, and the app runs elevated: handed to the shell as it is, a path that names a
    /// file would run that file.
    /// </summary>
    internal static class FolderLauncher
    {
        public static bool Open(string path)
        {
            var startInfo = CreateStartInfo(path);
            if (startInfo == null)
                return false;

            Process.Start(startInfo);
            return true;
        }

        internal static ProcessStartInfo CreateStartInfo(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                return null;

            return new ProcessStartInfo("explorer.exe", $"\"{Path.GetFullPath(path)}\"") { UseShellExecute = true };
        }
    }
}
