using CapFrameX.Capture.Contracts;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.PMD;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.Mcp;
using CapFrameX.Mcp.Tools;
using CapFrameX.PMD.Benchlab;
using CapFrameX.PMD.Powenetics;
using CapFrameX.PresentMonInterface;
using CapFrameX.Statistics.NetStandard.Contracts;
using CapFrameX.Test.ViewModel;
using DryIoc;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Newtonsoft.Json.Linq;
using Prism.Events;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading.Tasks;

namespace CapFrameX.Test.Mcp
{
    /// <summary>
    /// MCP clients read the Frame Warp flag live (cfx_get_frame_warp_status), also while the overlay
    /// does not evaluate it, and from saved captures (cfx_get_record).
    /// </summary>
    [TestClass]
    public class FrameWarpToolsTest
    {
        private static readonly TimeSpan ShortSample = TimeSpan.FromMilliseconds(120);

        private Mock<IOnlineMetricService> _metrics;
        private Mock<ICaptureService> _capture;
        private Mock<IAppConfiguration> _configuration;
        private int _leases;

        [TestInitialize]
        public void Initialize()
        {
            _leases = 0;
            _metrics = new Mock<IOnlineMetricService>();
            _metrics.Setup(m => m.AcquireTelemetry()).Returns(() =>
            {
                _leases++;
                return Disposable.Create(() => _leases--);
            });
            _capture = new Mock<ICaptureService>();
            _capture.SetupGet(c => c.FrameWarpDetected_Index).Returns(32);
            _configuration = new Mock<IAppConfiguration>();
            _configuration.SetupGet(c => c.UsePcLatency).Returns(true);
        }

        [TestMethod]
        [DataRow(false, 32)] // the option is off
        [DataRow(true, -1)]  // switched on, but PresentMon still runs without the column
        public async Task WithoutPcLatencyTracking_TheStatusIsUnknown(bool usePcLatency, int columnIndex)
        {
            _configuration.SetupGet(c => c.UsePcLatency).Returns(usePcLatency);
            _capture.SetupGet(c => c.FrameWarpDetected_Index).Returns(columnIndex);

            var result = await Tool().GetFrameWarpStatus(ShortSample);

            Assert.AreEqual("tracking-off", result.Verdict);
            Assert.IsNull(result.Detected);
            Assert.IsFalse(result.PcLatencyTracking);
            _metrics.Verify(m => m.AcquireTelemetry(), Times.Never);
        }

        [TestMethod]
        public async Task AWarpMarkerEndsTheMeasurement_AndTheRowsWereRequestedForIt()
        {
            // As in the app while the entry is hidden: nothing is known until the tool asks for the rows.
            int reads = 0;
            _metrics.Setup(m => m.GetOnlineFrameWarpDetected())
                .Returns(() => _leases == 0 ? null : ++reads < 3 ? false : true);
            _metrics.Setup(m => m.GetFrameTelemetrySnapshot()).Returns(new OnlineFrameTelemetrySnapshot { ProcessName = "game" });

            var result = await Tool().GetFrameWarpStatus(TimeSpan.FromMinutes(1));

            Assert.AreEqual("detected", result.Verdict);
            Assert.AreEqual(true, result.Detected);
            Assert.AreEqual("game", result.ProcessName);
            Assert.AreEqual(3, reads);
            Assert.AreEqual(0, _leases, "The evaluation has to stop with the tool.");
        }

        [TestMethod]
        [DataRow(false, "game", "not-detected")]
        [DataRow(null, "game", "no-markers")]
        [DataRow(null, null, "no-target")]
        public async Task WithoutAWarpMarker_TheVerdictSaysWhy(bool? detected, string processName, string verdict)
        {
            _metrics.Setup(m => m.GetOnlineFrameWarpDetected()).Returns(detected);
            _metrics.Setup(m => m.GetFrameTelemetrySnapshot())
                .Returns(processName == null ? null : new OnlineFrameTelemetrySnapshot { ProcessName = processName });

            var result = await Tool().GetFrameWarpStatus(ShortSample);

            Assert.AreEqual(verdict, result.Verdict);
            Assert.AreEqual(detected, result.Detected);
            Assert.IsTrue(result.PcLatencyTracking);
            Assert.IsFalse(string.IsNullOrWhiteSpace(result.Reasoning));
            Assert.AreEqual(0, _leases);
            Assert.IsTrue(JObject.FromObject(result).ContainsKey("detected"), "An unknown status is null, not missing.");
        }

        [TestMethod]
        [DataRow("1", "detected")]
        [DataRow("0", "not-detected")]
        [DataRow("NA", "no-markers")]
        public async Task TheToolReadsTheRowsPresentMonDelivers_WhileNoOverlayEntryAsksForThem(string column, string verdict)
        {
            using var rows = new Subject<string[]>();
            _capture.SetupGet(c => c.FrameDataStream).Returns(rows);
            _capture.SetupGet(c => c.CPUStartQPCTimeInMs_Index).Returns(18);
            _capture.SetupGet(c => c.CpuBusy_Index).Returns(20);
            _capture.SetupGet(c => c.GpuBusy_Index).Returns(24);
            _capture.SetupGet(c => c.ValidLineLength).Returns(33);
            var powenetics = new Mock<IPoweneticsService>();
            powenetics.SetupGet(p => p.PmdStatusStream).Returns(Observable.Never<EPmdDriverStatus>());
            var benchlab = new Mock<IBenchlabService>();
            benchlab.SetupGet(p => p.PmdServiceStatusStream).Returns(Observable.Never<EPmdServiceStatus>());
            var events = new EventAggregator();
            using var metrics = new OnlineMetricService(Mock.Of<IStatisticProvider>(), _capture.Object, events,
                Mock.Of<IOverlayEntryCore>(), powenetics.Object, benchlab.Object, _configuration.Object);
            events.GetEvent<PubSubEvent<ViewMessages.CurrentProcessToCapture>>()
                .Publish(new ViewMessages.CurrentProcessToCapture("game", 42));

            using var container = new Container();
            container.RegisterInstance<IOnlineMetricService>(metrics);
            container.RegisterInstance(_capture.Object);
            container.RegisterInstance(_configuration.Object);
            container.Register<FrameWarpTools>(Reuse.Singleton);
            var registry = new McpToolRegistry(container, new[] { typeof(McpModule).Assembly });
            Assert.IsTrue(registry.TryGet("cfx_get_frame_warp_status", out var descriptor));

            double time = 1000;
            using var game = Observable.Interval(TimeSpan.FromMilliseconds(16)).Subscribe(_ =>
            {
                var row = Enumerable.Repeat("0", 33).ToArray();
                row[0] = "game.exe"; row[1] = "42"; row[32] = column;
                row[18] = (time += 16).ToString(CultureInfo.InvariantCulture);
                row[PresentMonCaptureService.MsBetweenPresents_INDEX] = "16";
                rows.OnNext(row);
            });
            var result = (FrameWarpStatusResult)await registry.InvokeAsync(descriptor, null);

            Assert.AreEqual(verdict, result.Verdict, result.Reasoning);
            Assert.AreEqual("game", result.ProcessName);
        }

        [TestMethod]
        [DataRow("Mixed")]
        [DataRow(null)]
        public void GetRecord_ReportsTheStatusOfTheCapture(string status)
        {
            string path = Path.Combine(Path.GetTempPath(), "CfxFrameWarpRecord_" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(path, "{}");
            try
            {
                var session = RecordFiles.SessionWith("Game", RecordFiles.Run());
                session.Info.FrameWarpStatus = status;
                var records = new Mock<IRecordManager>();
                records.Setup(r => r.LoadData(path)).Returns(session);

                var json = JObject.FromObject(new RecordTools(null, records.Object, null).GetRecord(path));

                Assert.AreEqual(status, (string)json["frameWarpStatus"]);
                Assert.AreEqual(status != null, json.ContainsKey("frameWarpStatus"));
            }
            finally
            {
                File.Delete(path);
            }
        }

        private FrameWarpTools Tool() => new FrameWarpTools(_metrics.Object, _capture.Object, _configuration.Object);
    }
}
