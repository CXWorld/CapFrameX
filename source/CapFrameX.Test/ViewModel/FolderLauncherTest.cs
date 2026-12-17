using System;
using System.IO;
using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>
    /// "Open folder" handed the configured path to the shell, so a setting that named a program ran it,
    /// elevated. Only an existing folder is opened now, and always by Explorer.
    /// </summary>
    [TestClass]
    public class FolderLauncherTest
    {
        [TestMethod]
        public void AFolderIsOpenedByExplorerItselfWithoutTheShell()
        {
            // The shell looks the folder handler up in the registry, where HKCU\Software\Classes
            // (writable by any program of the user) wins over HKLM: an elevated ShellExecute runs what it
            // names. Explorer started by its full path through CreateProcess consults nothing.
            string folder = Path.GetTempPath();

            var startInfo = FolderLauncher.CreateStartInfo(folder);

            Assert.AreEqual(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), startInfo.FileName);
            Assert.IsFalse(startInfo.UseShellExecute);
            Assert.AreEqual($"\"{Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))}\"", startInfo.Arguments,
                "A separator before the closing quote would escape it.");
        }

        [TestMethod]
        public void ADriveRootIsPassedWithoutQuotes()
        {
            string root = Path.GetPathRoot(Path.GetTempPath());

            Assert.AreEqual(root, FolderLauncher.CreateStartInfo(root).Arguments);
        }

        [TestMethod]
        public void AFileOrAMissingFolderIsNotOpened()
        {
            string file = Path.Combine(Path.GetTempPath(), "CfxFolderLauncherTest_" + Guid.NewGuid().ToString("N") + ".exe");
            File.WriteAllText(file, string.Empty);
            try
            {
                Assert.IsNull(FolderLauncher.CreateStartInfo(file));
                Assert.IsNull(FolderLauncher.CreateStartInfo(file + "_missing"));
                Assert.IsNull(FolderLauncher.CreateStartInfo(null));
            }
            finally
            {
                File.Delete(file);
            }
        }
    }
}
