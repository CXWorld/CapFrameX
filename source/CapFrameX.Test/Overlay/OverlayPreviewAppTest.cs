using CapFrameX.Capture.Contracts;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Logging;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Data;
using CapFrameX.Monitoring.Contracts;
using CapFrameX.Overlay;
using CapFrameX.Test.Mocks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Reflection;
using System.Threading;

namespace CapFrameX.Test.Overlay
{
    /// <summary>
    /// The preview of the Overlay page has to show the overlay of every renderer in its window.
    /// </summary>
    [TestClass]
    public class OverlayPreviewAppTest
    {
        private static readonly Rectangle Primary = new Rectangle(0, 0, 2560, 1440);
        private static readonly Rectangle LeftOfPrimary = new Rectangle(-1920, 200, 1920, 1080);
        private static readonly Size Window = new Size(520, 820);

        private readonly Mock<IRTSSService> _processService = new Mock<IRTSSService>();
        private readonly Mock<IAppConfiguration> _configuration = new Mock<IAppConfiguration>();
        private readonly Mock<ICaptureService> _captureService = new Mock<ICaptureService>();
        // The arguments of every PresentMon start.
        private readonly List<string> _presentMonStarts = new List<string>();
        private readonly string _listFile = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-processes.json");
        private ProcessList _processList;
        private CaptureManager _captureManager;
        private OverlayPreviewApp _preview;

        [TestInitialize]
        public void Setup()
        {
            _configuration.SetupAllProperties();
            _configuration.SetupGet(x => x.OnValueChanged).Returns(Observable.Never<(string key, object value)>());
            _captureService.SetupGet(x => x.FrameDataStream).Returns(Observable.Never<string[]>());
            _captureService.SetupGet(x => x.IsCaptureModeActiveStream).Returns(new Subject<bool>());
            _captureService.Setup(x => x.StartCaptureService(It.IsAny<IServiceStartInfo>()))
                .Callback<IServiceStartInfo>(info => _presentMonStarts.Add(info.Arguments)).Returns(true);
            var overlay = new Mock<IOverlayService>();
            overlay.SetupGet(x => x.IsOverlayActiveStream).Returns(new Subject<bool>());

            // The constructor alone: ProcessList.Create would read the lists of the application.
            _processList = (ProcessList)typeof(ProcessList).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(string), typeof(IAppConfiguration), typeof(ILogger<ProcessList>) }, null)
                .Invoke(new object[] { _listFile, _configuration.Object, NullLogger<ProcessList>.Instance });
            _captureManager = new CaptureManager(_captureService.Object, new MockSensorService(seed: 42), overlay.Object,
                new SoundManager(_configuration.Object, NullLogger<SoundManager>.Instance), new MockRecordManager(),
                NullLogger<CaptureManager>.Instance, _configuration.Object, _processService.Object, Mock.Of<ISensorConfig>(),
                _processList, new MockPoweneticsService(seed: 42), new MockBenchlabService(seed: 42), Mock.Of<ILogEntryManager>());
            _preview = new OverlayPreviewApp(_processService.Object, _configuration.Object, _processList, _captureManager,
                NullLogger<OverlayPreviewApp>.Instance);
        }

        [TestCleanup]
        public void Cleanup()
        {
            _captureManager.IsCapturing = false;
            _captureManager.StopFillArchive();
            File.Delete(_listFile);
        }

        [TestMethod]
        public void AnIgnoredPreviewLeavesTheIgnoreListForGood()
        {
            // PresentMon never reports an excluded process: no target for the in-game overlay, and an
            // empty process list hides the hook-free one.
            _processList.AddEntry("vkcube", null, blacklist: true);
            _processList.AddEntry("explorer", null, blacklist: true);

            _preview.StopIgnoring();

            CollectionAssert.AreEqual(new[] { "explorer" }, _processList.GetIgnoredProcessNames());
            string arguments = _presentMonStarts.Single();
            StringAssert.Contains(arguments, "--exclude explorer.exe");
            Assert.IsFalse(arguments.Contains("vkcube"), arguments);
            Assert.IsTrue(SpinWait.SpinUntil(SavedWithoutTheIgnoredPreview, 10_000), "The change has to survive a restart.");

            _preview.StopIgnoring();
            Assert.AreEqual(1, _presentMonStarts.Count, "The next preview needs no other PresentMon.");
        }

        [TestMethod]
        [DataRow(false, DisplayName = "unknown")]
        [DataRow(true, DisplayName = "listed, not ignored")]
        public void APreviewThatIsNotIgnoredRestartsNothing(bool listed)
        {
            if (listed) _processList.AddEntry("vkcube", null, blacklist: false);

            _preview.StopIgnoring();

            Assert.AreEqual(0, _presentMonStarts.Count);
        }

        [TestMethod]
        [DataRow(false, DisplayName = "running capture")]
        [DataRow(true, DisplayName = "capture delay")]
        public void ACaptureIsNotDisturbed(bool delay)
        {
            _processList.AddEntry("vkcube", null, blacklist: true);
            if (delay) _captureManager.DelayCountdownRunning = true;
            else _captureManager.IsCapturing = true;

            _preview.StopIgnoring();

            Assert.AreEqual(0, _presentMonStarts.Count, "A restart of PresentMon would cut the capture.");
            CollectionAssert.AreEqual(new[] { "vkcube" }, _processList.GetIgnoredProcessNames(),
                "Off the list without the restart, the next preview would not know that PresentMon still excludes it.");
        }

        // The save runs in the background and may still hold the file.
        private bool SavedWithoutTheIgnoredPreview()
        {
            try
            {
                var saved = Newtonsoft.Json.Linq.JArray.Parse(File.ReadAllText(_listFile));
                return !(bool)saved.Single(entry => (string)entry["Name"] == "vkcube")["IsBlacklisted"];
            }
            catch (Exception ex) when (ex is IOException || ex is Newtonsoft.Json.JsonException)
            {
                return false;
            }
        }

        [TestMethod]
        [DataRow(0, 0, 0, DisplayName = "top left")]
        [DataRow(1, 2040, 0, DisplayName = "top right")]
        [DataRow(2, 0, 620, DisplayName = "bottom left")]
        [DataRow(3, 2040, 620, DisplayName = "bottom right")]
        [DataRow(4, 1020, 0, DisplayName = "top center")]
        public void TheWindowLiesInTheCornerOfTheHookFreeOverlay(int anchor, int x, int y)
        {
            Assert.AreEqual(OsdAnchorPositionCycle.PositionCount, 5, "A new anchor needs a place for the window.");
            Assert.AreEqual(new Point(x, y), OverlayPreviewApp.GetWindowPosition(Primary, Window, anchor));
        }

        [TestMethod]
        public void TheWindowFollowsTheOverlayToAnotherDisplay()
        {
            Assert.AreEqual(new Point(-1920, 200), OverlayPreviewApp.GetWindowPosition(LeftOfPrimary, Window, 0));
            Assert.AreEqual(new Point(-520, 460), OverlayPreviewApp.GetWindowPosition(LeftOfPrimary, Window, 3));
        }

        [TestMethod]
        public void ATallWindowKeepsItsTitleBarOnTheDisplay()
        {
            // 820 at 150 % is taller than a display with 1080 lines.
            var scaled = new Size(780, 1230);

            Assert.AreEqual(new Point(-780, 200), OverlayPreviewApp.GetWindowPosition(LeftOfPrimary, scaled, 3));
        }

        [TestMethod]
        public void ThePreviewIsKnownUntilItEnds()
        {
            using var cleared = new ManualResetEventSlim();
            int previewProcessId = 0;
            _processService.SetupGet(x => x.PreviewProcessId).Returns(() => Volatile.Read(ref previewProcessId));
            _processService.SetupSet(x => x.PreviewProcessId = It.IsAny<int>()).Callback<int>(processId =>
            {
                Volatile.Write(ref previewProcessId, processId);
                if (processId == 0) cleared.Set();
            });

            // Waits for its standard input.
            using var process = Process.Start(new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true
            });
            _preview.Follow(process);
            Assert.AreEqual(process.Id, previewProcessId);

            process.Kill();

            Assert.IsTrue(cleared.Wait(10_000), "Windows reuses process IDs, so a closed preview must not keep its own.");
        }
    }
}
