using System;
using System.Diagnostics;
using System.IO;

namespace CapFrameX.ViewModel
{
    /// <summary>
    /// Opens a folder in Explorer. The app runs elevated, so neither the path nor the way it is opened
    /// may be left to the shell: a configured path that names a file would run that file, and the shell
    /// looks the folder handler up in the registry, where HKCU\Software\Classes, writable by any program
    /// of the user, wins (the UAC bypass Microsoft closed in eventvwr.exe by switching to CreateProcess).
    /// Explorer started by its full path hands the window to the user's unelevated Explorer.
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

            string fullPath = Path.GetFullPath(path);
            string argument = string.Equals(Path.GetPathRoot(fullPath), fullPath, StringComparison.OrdinalIgnoreCase)
                ? fullPath
                : $"\"{Path.TrimEndingDirectorySeparator(fullPath)}\"";

            string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            return new ProcessStartInfo(explorer, argument) { UseShellExecute = false };
        }
    }
}
