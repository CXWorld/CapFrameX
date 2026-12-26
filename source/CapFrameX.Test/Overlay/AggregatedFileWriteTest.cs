using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Logging;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Monitoring.Contracts;
using CapFrameX.OSD.Integration;
using CapFrameX.Overlay;
using CapFrameX.Statistics.NetStandard.Contracts;
using CapFrameX.Test.Mocks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Reactive.Linq;
using System.Threading.Tasks;

namespace CapFrameX.Test.Overlay
{
    /// <summary>
    /// The combined file of an aggregation is written a second after the last run. Closing CapFrameX right
    /// after that run lost it.
    /// </summary>
    [TestClass]
    public class AggregatedFileWriteTest
    {
        [TestMethod]
        public async Task TheAggregatedFile_IsPendingUntilItIsWritten()
        {
            var written = new TaskCompletionSource();
            var records = new MockRecordManager { BeforeSave = () => written.Task };
            var service = CreateService(records);
            var run = new SessionRun
            {
                CaptureData = new SessionCaptureData(2) { MsBetweenPresents = [10, 10], MsBetweenDisplayChange = [10, 10] }
            };

            service.AddRunToHistory(run, "game.exe", null);
            Assert.IsTrue(service.AggregatedFileWrite.IsCompleted);

            service.AddRunToHistory(run, "game.exe", null);
            var write = service.AggregatedFileWrite;
            Assert.IsFalse(write.IsCompleted);
            written.SetResult();
            await write.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual(1, records.FileCount);
        }

        private static OverlayService CreateService(MockRecordManager records)
        {
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupAllProperties();
            configuration.WireOverlayRenderer(EOverlayRenderer.HookFree);
            configuration.SetupGet(config => config.OnValueChanged).Returns(Observable.Never<(string, object)>());
            configuration.Object.SelectedHistoryRuns = 2;
            configuration.Object.UseRunHistory = true;
            configuration.Object.UseAggregation = true;
            configuration.Object.OutlierHandling = "Ignore";

            var sensors = new Mock<ISensorService>();
            sensors.Setup(service => service.GetSensorEntries()).ReturnsAsync(Array.Empty<ISensorEntry>());
            sensors.SetupGet(service => service.OsdUpdateStream).Returns(Observable.Never<TimeSpan>());
            sensors.SetupGet(service => service.SensorSnapshotStream).Returns(Observable.Never<(DateTime, Dictionary<ISensorEntry, float>)>());

            var service = new OverlayService(new Mock<IStatisticProvider> { DefaultValue = DefaultValue.Mock }.Object, sensors.Object,
                Mock.Of<IOverlayEntryProvider>(), configuration.Object, NullLogger<OverlayService>.Instance, records, Mock.Of<IRTSSService>(),
                new OverlayEntryCore(), Mock.Of<ILogEntryManager>(), Mock.Of<IRemoteOverlayDemand>(), Mock.Of<IOverlayFrameMetrics>());
            service.ResetHistory();
            return service;
        }
    }
}
