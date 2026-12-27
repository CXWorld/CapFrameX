using System.Reactive.Linq;
using System.Threading.Tasks;
using CapFrameX.Capture.Contracts;
using CapFrameX.Mcp.Tools;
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

        private static Task<EtwStatusResult> StatusWithoutFrames(bool presentMonRuns)
        {
            var captureService = new Mock<ICaptureService>();
            captureService.SetupGet(service => service.IsCaptureServiceRunning).Returns(presentMonRuns);
            captureService.SetupGet(service => service.FrameDataStream).Returns(Observable.Never<string[]>());
            return new EtwStatusTools(captureService.Object).GetEtwStatus(sampleSec: 0.1);
        }
    }
}
