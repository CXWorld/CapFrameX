using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Logging
{
    [TestClass]
    public class SessionMarkerTest
    {
        private string _directory;

        [TestInitialize]
        public void Initialize()
        {
            _directory = Path.Combine(Path.GetTempPath(), "CapFrameX.SessionMarkerTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        [TestCleanup]
        public void Cleanup()
        {
            Directory.Delete(_directory, true);
        }

        [TestMethod]
        public void ThereIsNoMarkerBeforeASessionWroteOne()
        {
            Assert.IsNull(new SessionMarkerFile(_directory).Read());
        }

        [TestMethod]
        public void AMarkerReadsBackAsItWasWritten()
        {
            var file = new SessionMarkerFile(_directory);
            var marker = new SessionMarker(4424, new DateTime(2026, 11, 26, 18, 36, 0, DateTimeKind.Utc), "1.9.3.0", SessionPhase.Running);

            file.Write(marker);
            SessionMarker read = new SessionMarkerFile(_directory).Read();

            Assert.AreEqual(marker, read);
            Assert.AreEqual(DateTimeKind.Utc, read.StartedUtc.Kind);
            StringAssert.Contains(File.ReadAllText(file.FilePath), "\"Running\"",
                "The phase is stored by name, so a reader can tell it at a glance.");
        }

        [TestMethod]
        public void ANewPhaseReplacesTheMarkerWithoutLeavingATemporaryFile()
        {
            var file = new SessionMarkerFile(_directory);
            var marker = new SessionMarker(4424, new DateTime(2026, 11, 26, 18, 36, 0, DateTimeKind.Utc), "1.9.3.0", SessionPhase.Running);

            file.Write(marker);
            file.Write(marker with { Phase = SessionPhase.ShuttingDown });

            Assert.AreEqual(SessionPhase.ShuttingDown, file.Read().Phase);
            CollectionAssert.AreEqual(new[] { SessionMarkerFile.FileName },
                Directory.GetFiles(_directory).Select(Path.GetFileName).ToArray());
        }

        [TestMethod]
        public void AFinishedShutdownDeletesTheMarker()
        {
            var file = new SessionMarkerFile(_directory);
            file.Write(new SessionMarker(4424, DateTime.UtcNow, "1.9.3.0", SessionPhase.ShuttingDown));

            file.Delete();

            Assert.IsNull(file.Read());
            file.Delete();
        }

        [TestMethod]
        public void TheLogRollerDoesNotTakeTheMarkerForALogFile()
        {
            // Serilog deletes the oldest files named like the log beyond the retained count.
            new SessionMarkerFile(_directory).Write(new SessionMarker(4424, DateTime.UtcNow, "1.9.3.0", SessionPhase.Running));

            Assert.AreEqual(0, Directory.GetFiles(_directory, "CapFrameX*.log").Length);
        }
    }
}
