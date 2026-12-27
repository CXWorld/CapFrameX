using CapFrameX.Capture.Contracts;
using CapFrameX.Data;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Test.ViewModel;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Prism.Events;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;

namespace CapFrameX.Test.Data
{
    /// <summary>
    /// An aggregate is written long after its records, usually with the game closed, so its name cannot
    /// come from the process.
    /// </summary>
    [TestClass]
    public class RecordManagerAggregateNameTest
    {
        private string _folder;

        [TestInitialize]
        public void Initialize()
        {
            _folder = Path.Combine(Path.GetTempPath(), "CapFrameX.AggregateNameTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TestCleanup]
        public void Cleanup()
        {
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, true);
        }

        [TestMethod]
        [DataRow("My Cube", "My Cube")]
        [DataRow(" ", "cx-closed-game")]
        [DataRow(null, "cx-closed-game")]
        public async Task AggregateOfAClosedGame_TakesTheNameItIsGiven(string gameName, string expected)
        {
            var records = Enumerable.Range(0, 2).Select(_ => RecordFiles.SessionWith("Vulkan Cube", RecordFiles.Run())).ToArray();

            Assert.IsTrue(await Manager().SaveSessionRunsToFile(records.SelectMany(record => record.Runs).ToArray(),
                "cx-closed-game.exe", string.Empty, _folder, records.Select(record => record.Info).ToList(), gameName));

            var aggregate = Manager().LoadData(Directory.GetFiles(_folder, "*.json").Single());
            Assert.AreEqual(expected, aggregate.Info.GameName);
            Assert.AreEqual("cx-closed-game.exe", aggregate.Info.ProcessName);
            Assert.HasCount(2, aggregate.Runs);
        }

        private RecordManager Manager()
        {
            var observer = new Mock<IRecordDirectoryObserver>();
            observer.SetupGet(o => o.ObservingDirectoryStream).Returns(Observable.Return(new DirectoryInfo(_folder)));
            return new RecordManager(new Mock<ILogger<RecordManager>>().Object,
                null, observer.Object, null, null, null, null, null, new EventAggregator(), null, null);
        }
    }
}
