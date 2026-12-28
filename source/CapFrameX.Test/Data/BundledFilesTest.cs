using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Localization;
using CapFrameX.Data;
using CapFrameX.ViewModel;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace CapFrameX.Test.Data
{
    /// <summary>
    /// The help text and the bundled process list are found beside the executable, not in the working
    /// directory: started through explorer.exe from a shell, CapFrameX runs in System32. The chart help was
    /// empty then and the bundled process list was skipped, both without a message.
    /// </summary>
    [TestClass]
    [DoNotParallelize] // changes the working directory of the process
    public class BundledFilesTest
    {
        private string _previousDirectory;
        private DirectoryInfo _foreignDirectory;

        [TestInitialize]
        public void EnterAForeignWorkingDirectory()
        {
            _previousDirectory = Directory.GetCurrentDirectory();
            _foreignDirectory = Directory.CreateDirectory(
                Path.Combine(Path.GetTempPath(), "cfx-bundled-cwd-" + Guid.NewGuid().ToString("N")));
            Directory.SetCurrentDirectory(_foreignDirectory.FullName);
        }

        [TestCleanup]
        public void Leave()
        {
            Directory.SetCurrentDirectory(_previousDirectory);
            _foreignDirectory.Delete(recursive: true);
        }

        [TestMethod]
        [DataRow("en", "Chart controls")]
        [DataRow("de", "Diagrammsteuerung")]
        public void TheChartHelpIsThereWhateverTheWorkingDirectory(string language, string title)
        {
            string previous = CxLang.Instance.UiLanguage;
            try
            {
                CxLang.Instance.SetUiLanguage(language);
                // The help text needs nothing of what the constructor sets up.
                var model = (ColorbarViewModel)RuntimeHelpers.GetUninitializedObject(typeof(ColorbarViewModel));

                StringAssert.Contains(model.HelpText, title);
            }
            finally
            {
                CxLang.Instance.SetUiLanguage(previous);
            }
        }

        [TestMethod]
        public void TheBundledProcessListIsReadWhateverTheWorkingDirectory()
        {
            // The defaults of the mock switch the online update and the sharing of entries off.
            var configuration = new Mock<IAppConfiguration>();
            var folder = Path.Combine(_foreignDirectory.FullName, "Configuration");

            var list = ProcessList.Create("Processes.json", folder, configuration.Object, Mock.Of<ILogger<ProcessList>>());

            // The list is saved once every bundled entry is in it.
            Assert.IsTrue(SpinWait.SpinUntil(() => IsWritten(Path.Combine(folder, "Processes.json")), TimeSpan.FromSeconds(10)),
                "The bundled process list was not taken over.");
            Assert.IsTrue(list.Processes.Any(process => process.IsBlacklisted));
        }

        private static bool IsWritten(string file)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
                return stream.Length > 0;
            }
            catch (IOException)
            {
                return false;
            }
        }
    }
}
