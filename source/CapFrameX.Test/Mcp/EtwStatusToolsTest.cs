using System.Reactive.Linq;
using System.Reflection;
using System.Threading.Tasks;
using CapFrameX.Capture.Contracts;
using CapFrameX.Mcp.Tools;
using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.Mcp
{
    [TestClass]
    public class EtwStatusToolsTest
    {
        // PresentMon streams while CapFrameX runs, with or without a capture.
        [TestMethod]
        public async Task WithoutFrames_TheAnswerAsksForAGameAndNotForACapture()
        {
            var status = await StatusWithoutFrames(presentMonRuns: true);

            Assert.AreEqual("stream-idle", status.Verdict);
            StringAssert.Contains(status.Reasoning, "Start a game");
            Assert.DoesNotContain("cfx_start_capture", status.Reasoning);
        }

        [TestMethod]
        public async Task WithoutPresentMon_TheAnswerDoesNotBlameTheMissingGame()
        {
            var status = await StatusWithoutFrames(presentMonRuns: false);

            Assert.AreEqual("stream-idle", status.Verdict);
            StringAssert.Contains(status.Reasoning, "PresentMon is not running");
            Assert.DoesNotContain("Start a game", status.Reasoning);
        }

        [TestMethod]
        public async Task BesideAnOrphanedSession_TheAnswerNamesItAndNotTheMissingGame()
        {
            var status = await StatusWithoutFrames(presentMonRuns: true, isIntelSessionOrphaned: true);

            Assert.AreEqual("stream-blocked", status.Verdict);
            Assert.IsTrue(status.IntelSessionOrphaned);
            StringAssert.Contains(status.Reasoning, "DCA_PMON");
            Assert.DoesNotContain("Start a game", status.Reasoning);
        }

        // On 2026-12-29 about ten frames got through every few seconds.
        [TestMethod]
        [DataRow(true, "stream-blocked")]
        [DataRow(false, "tracking-off")]
        public async Task AFewFrames_DoNotHideTheBlockade(bool areEventsLost, string verdict)
        {
            uint lostEvents = 0;
            var captureService = new Mock<ICaptureService>();
            captureService.SetupGet(service => service.IsCaptureServiceRunning).Returns(true);
            captureService.SetupGet(service => service.FrameDataStream).Returns(Observable.Return(new[] { "game.exe" }));
            captureService.SetupGet(service => service.EtwEventsLost_Index).Returns(-1);

            var status = await new EtwStatusTools(captureService.Object, () => true, () => lostEvents += areEventsLost ? 5000u : 0u)
                .GetEtwStatus(sampleSec: 0.1);

            Assert.AreEqual(1, status.FrameCount);
            Assert.AreEqual(verdict, status.Verdict);
        }

        // cfx_diagnose_from_logs explains the line the Capture page writes, not as some failure of PresentMon.
        [TestMethod]
        public void TheLogLineOfTheCapturePage_IsExplained()
        {
            const BindingFlags anyStatic = BindingFlags.Static | BindingFlags.NonPublic;
            var patterns = typeof(DiagnosticsTools).GetField("Patterns", anyStatic).GetValue(null);
            var match = typeof(DiagnosticsTools).GetMethod("MatchPattern", anyStatic).Invoke(null, new[] { patterns, CaptureViewModel.FramesBlockedLogText });

            Assert.AreEqual("etw-session-orphaned", match.GetType().GetField("Category").GetValue(match));
        }

        private static Task<EtwStatusResult> StatusWithoutFrames(bool presentMonRuns, bool isIntelSessionOrphaned = false)
        {
            var captureService = new Mock<ICaptureService>();
            captureService.SetupGet(service => service.IsCaptureServiceRunning).Returns(presentMonRuns);
            captureService.SetupGet(service => service.FrameDataStream).Returns(Observable.Never<string[]>());
            return new EtwStatusTools(captureService.Object, () => isIntelSessionOrphaned, () => 0).GetEtwStatus(sampleSec: 0.1);
        }
    }
}
