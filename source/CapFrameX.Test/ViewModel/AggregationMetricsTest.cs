using System;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Data.Session.Classes;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.Statistics.NetStandard.Contracts;
using CapFrameX.ViewModel;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Prism.Events;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>
    /// The numbers of the Aggregation page, computed by the real statistics: every metric takes its
    /// own samples, and the result line always belongs to the table above it.
    /// </summary>
    [STATestClass]
    public class AggregationMetricsTest
    {
        // Two records at 50 and 100 FPS whose GPU and CPU are busy for a part of the frame only.
        private const double SlowFrame = 20, FastFrame = 10;

        [TestMethod]
        [DataRow(EMetric.GpuActiveAverage, 250, 500)]
        [DataRow(EMetric.GpuActiveP1, 250, 500)]
        [DataRow(EMetric.GpuActiveOnePercentLowAverage, 250, 500)]
        [DataRow(EMetric.CpuActiveAverage, 125, 200)]
        [DataRow(EMetric.CpuFpsPerWatt, 10, 20)]
        [DataRow(EMetric.GpuFpsPerWatt, 2.5, 5)]
        [DataRow(EMetric.P1, 50, 100)]
        public void EveryMetric_IsComputedFromItsOwnSamples(EMetric metric, double slow, double fast)
        {
            var context = new Context();
            context.Model.SelectedSecondMetric = metric;
            context.Model.SelectedThirdMetric = metric;
            context.AddBoth();

            var entries = context.Model.AggregationEntries;
            Assert.AreEqual(slow, entries[0].SecondMetricValue, 0.01, "second metric, slow record");
            Assert.AreEqual(fast, entries[1].SecondMetricValue, 0.01, "second metric, fast record");
            Assert.AreEqual(slow, entries[0].ThirdMetricValue, 0.01, "third metric, slow record");
            Assert.AreEqual(fast, entries[1].ThirdMetricValue, 0.01, "third metric, fast record");
        }

        [TestMethod]
        public void MetricSelectedLater_IsComputedFromItsOwnSamplesToo()
        {
            var context = new Context();
            context.AddBoth();

            context.Model.SelectedThirdMetric = EMetric.GpuActiveP1;

            Assert.AreEqual(250, context.Model.AggregationEntries[0].ThirdMetricValue, 0.01);
        }

        [TestMethod]
        public void RecordWithoutGpuActiveTimes_ShowsNoValueInsteadOfTheFrameRate()
        {
            var context = new Context();
            context.Model.SelectedSecondMetric = EMetric.GpuActiveP1;

            context.Add(SlowFrame, run => run.CaptureData.GpuActive = []);

            Assert.AreEqual(double.NaN, context.Model.AggregationEntries[0].SecondMetricValue);
        }

        [TestMethod]
        public void Result_UsesTheGpuActiveTimesOfAllRecords()
        {
            var context = new Context();
            context.Model.SelectedSecondMetric = EMetric.GpuActiveAverage;
            context.AddBoth();

            context.Model.AggregateIncludeCommand.Execute(null);

            // 100 frames of 4 ms and 100 frames of 2 ms.
            StringAssert.Contains(context.Model.AggregationResultString, "GPU Avg=333.33 FPS");
        }

        // Averaged over the records that have the samples, the result belonged to none of them.
        [TestMethod]
        [DataRow(EMetric.GpuActiveAverage, "GPU Avg=NaN")]
        [DataRow(EMetric.CpuActiveAverage, "CPU Avg=NaN")]
        [DataRow(EMetric.CpuFpsPerWatt, "CPU FPS/10W=NaN")]
        [DataRow(EMetric.GpuFpsPerWatt, "GPU FPS/10W=NaN")]
        public void Result_HasNoValueWhenARecordLacksTheSamples(EMetric metric, string expected)
        {
            var context = new Context();
            context.Model.SelectedSecondMetric = metric;
            context.Add(SlowFrame);
            context.Add(FastFrame, run =>
            {
                // What a capture without these columns is loaded with.
                run.CaptureData.GpuActive = new double[100];
                run.CaptureData.CpuActive = new double[100];
                run.SensorData2 = null;
            });

            context.Model.AggregateIncludeCommand.Execute(null);

            StringAssert.Contains(context.Model.AggregationResultString, expected);
        }

        [TestMethod]
        public void Result_FollowsAMetricSelectedLater()
        {
            var context = new Context();
            context.Model.SelectedSecondMetric = EMetric.P1;
            context.AddBoth();
            context.Model.AggregateIncludeCommand.Execute(null);
            StringAssert.Contains(context.Model.AggregationResultString, "P1=");

            context.Model.SelectedSecondMetric = EMetric.Max;

            Assert.IsFalse(context.Model.AggregationResultString.Contains("P1="), context.Model.AggregationResultString);
            StringAssert.Contains(context.Model.AggregationResultString, "Max=100.00 FPS");
            Assert.IsTrue(context.Model.ShowResultString);
        }

        [TestMethod]
        public void ResultWithoutOutliers_StaysWithoutThemWhenTheMetricChanges()
        {
            var context = new Context();
            context.Model.SelectedSecondMetric = EMetric.P1;
            context.Add(SlowFrame);
            context.Add(SlowFrame);
            context.Add(FastFrame);
            context.Model.AggregateExcludeCommand.Execute(null);
            StringAssert.Contains(context.Model.AggregationResultString, "P1=50.00 FPS");

            context.Model.SelectedSecondMetric = EMetric.Max;

            StringAssert.Contains(context.Model.AggregationResultString, "Max=50.00 FPS",
                "The aggregated file does not contain the outlier either.");
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void Result_IsRemovedWhenTheTableHasOtherRecords(bool add)
        {
            var context = new Context();
            context.AddBoth();
            context.Model.AggregateIncludeCommand.Execute(null);
            Assert.IsTrue(context.Model.ShowResultString);

            if (add)
                context.Add(SlowFrame);
            else
                context.Model.RemoveAggregationEntry(context.Model.AggregationEntries[0]);

            Assert.IsFalse(context.Model.ShowResultString, "The result belongs to other records than the table.");
        }

        private sealed class Context
        {
            private readonly IEventAggregator _eventAggregator = new EventAggregator();
            private int _records;

            public Context()
            {
                var configuration = new Mock<IAppConfiguration>();
                configuration.SetupAllProperties();
                configuration.Object.SecondMetricAggregation = nameof(EMetric.P1);
                configuration.Object.ThirdMetricAggregation = nameof(EMetric.P0dot2);
                configuration.Object.RelatedMetricAggregation = "Average";
                configuration.Object.OutlierPercentageAggregation = 9;

                var recordManager = new Mock<IRecordManager>();
                recordManager.Setup(manager => manager.LoadData(It.IsAny<string>())).Returns(RecordFiles.SessionWith("Game", Run(SlowFrame)));
                Model = new AggregationViewModel(RecordFiles.StatisticProvider(), _eventAggregator, configuration.Object,
                    recordManager.Object, NullLogger<AggregationViewModel>.Instance);
                Model.OnNavigatedTo(null);
            }

            public AggregationViewModel Model { get; }

            public void AddBoth()
            {
                Add(SlowFrame);
                Add(FastFrame);
            }

            public void Add(double frametime, Action<SessionRun> change = null)
            {
                var run = Run(frametime);
                change?.Invoke(run);
                string path = $"record-{_records++}.json";
                var record = Mock.Of<IFileRecordInfo>(info => info.ProcessName == "game.exe" && info.GameName == "Game"
                    && info.FullPath == path);
                _eventAggregator.GetEvent<PubSubEvent<ViewMessages.SelectSession>>()
                    .Publish(new ViewMessages.SelectSession(RecordFiles.SessionWith("Game", run), record));
            }

            private static SessionRun Run(double frametime) => RecordFiles.MeteredRun(frametime,
                gpuActive: frametime / 5, cpuActive: frametime == SlowFrame ? 8 : 5, cpuWatts: 50, gpuWatts: 200);
        }
    }
}
