using System.IO;
using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>
    /// A downloaded collection names its files after the process names its uploader sent. Until
    /// 2026-12-16 a name with "..\" made the elevated app write the file outside the download folder.
    /// </summary>
    [TestClass]
    public class CloudDownloadFileNameTest
    {
        private const string DownloadFolder = @"C:\Users\Player\Documents\CapFrameX\Captures\Cloud";

        [TestMethod]
        public void AProcessNameNamesTheFileInTheDownloadFolder()
        {
            Assert.AreEqual(Path.Combine(DownloadFolder, "CapFrameX-game.exe-2026-12-16T120000.json"),
                CloudViewModel.GetDownloadFilePath(DownloadFolder, "game.exe", "2026-12-16T120000"));
        }

        [TestMethod]
        public void PathsInAProcessNameStayInTheDownloadFolder()
        {
            foreach (var processName in new[] { @"..\..\..\Windows\System32\x", "../../x", @"C:\Windows\x", "x:stream" })
            {
                var path = Path.GetFullPath(CloudViewModel.GetDownloadFilePath(DownloadFolder, processName, "2026-12-16T120000"));

                Assert.AreEqual(DownloadFolder, Path.GetDirectoryName(path), processName);
            }
        }
    }
}
