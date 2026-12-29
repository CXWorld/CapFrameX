using CapFrameX.Capture.Contracts;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Mcp;
using CapFrameX.Mcp.Tools;
using CapFrameX.Remote;
using EmbedIO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Reactive.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CapFrameX.Test.Mcp
{
    [TestClass]
    public class McpRemoteApiHardeningTest
    {
        [TestMethod]
        public async Task GetEtwStatus_ReportsMissingEtwColumnsInsteadOfFailing()
        {
            var row = new[] { "vkcube.exe", "1234", "0x1" };
            var capture = new Mock<ICaptureService>();
            capture.SetupGet(c => c.FrameDataStream).Returns(Observable.Return(row));
            capture.SetupGet(c => c.ValidLineLength).Returns(row.Length);
            capture.SetupGet(c => c.EtwBufferFillPct_Index).Returns(-1);
            capture.SetupGet(c => c.EtwBuffersInUse_Index).Returns(-1);
            capture.SetupGet(c => c.EtwTotalBuffers_Index).Returns(-1);
            capture.SetupGet(c => c.EtwEventsLost_Index).Returns(-1);
            capture.SetupGet(c => c.EtwBuffersLost_Index).Returns(-1);

            var result = await new EtwStatusTools(capture.Object).GetEtwStatus(sampleSec: 0.2);

            Assert.AreEqual(1, result.FrameCount);
            Assert.AreEqual("tracking-off", result.Verdict);
            Assert.IsNull(result.EventsLostTotal);
        }


        [TestMethod]
        [DataRow(-1)]
        [DataRow(3)]
        public void OverlayConfig_OnlyKnowsItsThreeSlots(int slot)
        {
            string folder = Directory.CreateTempSubdirectory("CfxMcpSlotTest_").FullName;
            try
            {
                var paths = new Mock<IPathService>();
                paths.SetupGet(p => p.ConfigFolder).Returns(folder);
                var tool = new ConfigWriteTools(null, null, null, null, null, paths.Object, null);

                Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => tool.SetOverlayConfig(slot, "{}"));
                Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => tool.GetOverlayConfig(slot));
                Assert.AreEqual(0, Directory.GetFiles(folder).Length);

                tool.SetOverlayConfig(2, "{}");
                Assert.IsTrue(tool.GetOverlayConfig(2).Exists);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [TestMethod]
        public void GetConfig_ListsTheMcpAccessTokenWithoutItsValue()
        {
            const string token = "secret-token-0123456789";
            var config = new Mock<IAppConfiguration>();
            config.SetupGet(c => c.McpAccessToken).Returns(token);
            var tool = new ConfigWriteTools(config.Object, null, null, null, null, null, null);

            var all = tool.GetConfig();
            var entry = all.Properties.Single(p => p.Name == nameof(IAppConfiguration.McpAccessToken));

            Assert.IsFalse(all.Properties.Any(p => p.Value != null && p.Value.Contains(token)));
            Assert.IsFalse(entry.Settable);
            Assert.IsFalse(tool.GetConfig("token").Properties.Any(p => p.Value != null && p.Value.Contains(token)));
        }


        [TestMethod]
        public async Task TheMcpBodyLimitCountsBytes()
        {
            var body = new string('\u00e9', 4);
            byte[] utf8 = Encoding.UTF8.GetBytes(body);

            Assert.IsNull(await McpModule.ReadLimitedAsync(new MemoryStream(utf8), Encoding.UTF8, body.Length));
            Assert.AreEqual(body, await McpModule.ReadLimitedAsync(new MemoryStream(utf8), Encoding.UTF8, utf8.Length));

            byte[] withBom = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("{}")).ToArray();
            Assert.AreEqual("{}", await McpModule.ReadLimitedAsync(new MemoryStream(withBom), Encoding.UTF8, withBom.Length));
        }


        [TestMethod]
        public void TheRestApiAnswersARequestItCannotServeWithAClientError()
        {
            Assert.AreEqual(HttpStatusCode.BadRequest, CaptureController.StatusFor(HttpException.BadRequest("Incorrect request data format.")));
            Assert.AreEqual(HttpStatusCode.BadRequest, CaptureController.StatusFor(new ArgumentException("Process 'x' is not running.")));
            Assert.AreEqual(HttpStatusCode.Conflict, CaptureController.StatusFor(new InvalidOperationException("No capture running.")));
            Assert.AreEqual(HttpStatusCode.InternalServerError, CaptureController.StatusFor(new IOException("disk")));
        }


        [TestMethod]
        public void TheRestApiNamesAProcessThatIsNotRunning()
        {
            var error = Assert.ThrowsExactly<ArgumentException>(() => CaptureController.FindProcessId("NoSuchGame_" + Guid.NewGuid().ToString("N")));
            StringAssert.Contains(error.Message, "is not running");
            Assert.ThrowsExactly<ArgumentException>(() => CaptureController.FindProcessId(null));
            Assert.AreEqual(Environment.ProcessId, CaptureController.FindProcessId(System.Diagnostics.Process.GetCurrentProcess().ProcessName));
        }
    }
}
