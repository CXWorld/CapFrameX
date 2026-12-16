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
        public void AFolderIsOpenedByExplorer()
        {
            string folder = Path.GetTempPath();

            var startInfo = FolderLauncher.CreateStartInfo(folder);

            Assert.AreEqual("explorer.exe", startInfo.FileName);
            Assert.AreEqual($"\"{Path.GetFullPath(folder)}\"", startInfo.Arguments);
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
