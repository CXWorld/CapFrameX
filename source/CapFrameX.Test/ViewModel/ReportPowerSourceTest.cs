using System;
using System.Linq;
using CapFrameX.Contracts.Data;
using CapFrameX.Data;
using CapFrameX.Data.Session.Classes;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.Test.Localization;
using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Prism.Events;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>
    /// "Use PMD values" of the Report page changes where the power values of the rows come from. The rows
    /// stay, and a record without PMD values keeps its sensor readings, as the tooltip promises.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class ReportPowerSourceTest
    {
        // 100 FPS; the sensors read 50 W and 200 W, the PMD 40 W and 250 W.
        private static readonly (double, double, double, double) Sensors = (50, 200, 20, 5);
        private static readonly (double, double, double, double) Pmd = (40, 250, 25, 4);

        private RecordFiles _files;

        [TestInitialize]
        public void Initialize() => _files = new RecordFiles();

        [TestCleanup]
        public void Cleanup() => _files.Dispose();

        [TestMethod]
        public void Switching_KeepsTheRowsAndChangesTheirPowerValues()
        {
            using var subscriptions = new CxLangSubscriptions();
            var report = Report(out var select);
            select(_files.Save("A", Run(cpuPmd: true, gpuPmd: true)));
            select(_files.Save("B", Run(cpuPmd: true, gpuPmd: true)));
            Assert.AreEqual(Sensors, Power(report.ReportInfoCollection[0]));

            report.ReportUsePMDValues = true;

            CollectionAssert.AreEqual(new[] { "A", "B" }, report.ReportInfoCollection.Select(row => row.Game).ToArray());
            Assert.IsTrue(report.ReportInfoCollection.All(row => Power(row) == Pmd));
            Assert.AreEqual(100, report.ReportInfoCollection[0].AverageFps);
            Assert.IsFalse(report.HasNoReportItems);

            report.ReportUsePMDValues = false;

            Assert.IsTrue(report.ReportInfoCollection.All(row => Power(row) == Sensors));
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void RemoveAll_NeedsARow(bool averageRow)
        {
            using var subscriptions = new CxLangSubscriptions();
            var report = Report(out var select);
            report.ReportShowAverageRow = averageRow;
            Assert.IsFalse(report.RemoveAllReportEntriesCommand.CanExecute(null));

            int changes = 0;
            report.RemoveAllReportEntriesCommand.CanExecuteChanged += (_, _) => changes++;
            select(_files.Save("A", Run(cpuPmd: true, gpuPmd: true)));
            select(_files.Save("B", Run(cpuPmd: true, gpuPmd: true)));
            Assert.IsTrue(report.RemoveAllReportEntriesCommand.CanExecute(null));
            Assert.IsGreaterThan(0, changes);

            report.RemoveAllReportEntriesCommand.Execute(null);
            Assert.IsFalse(report.RemoveAllReportEntriesCommand.CanExecute(null));
        }

        [TestMethod]
        [DataRow(false, false)]
        [DataRow(true, false)]
        [DataRow(false, true)]
        public void WithoutPmdValues_TheSensorReadingsAreUsed(bool cpuPmd, bool gpuPmd)
        {
            using var subscriptions = new CxLangSubscriptions();
            var report = Report(out var select);
            var expected = (cpuPmd ? Pmd.Item1 : Sensors.Item1, gpuPmd ? Pmd.Item2 : Sensors.Item2,
                cpuPmd ? Pmd.Item3 : Sensors.Item3, gpuPmd ? Pmd.Item4 : Sensors.Item4);

            select(_files.Save("added before", Run(cpuPmd, gpuPmd)));
            report.ReportUsePMDValues = true;
            select(_files.Save("added after", Run(cpuPmd, gpuPmd)));

            Assert.AreEqual(expected, Power(report.ReportInfoCollection[0]));
            Assert.AreEqual(expected, Power(report.ReportInfoCollection[1]));
        }

        [TestMethod]
        public void PmdChannelThatMeasuredNothing_CountsAsMissing()
        {
            using var subscriptions = new CxLangSubscriptions();
            var report = Report(out var select);
            var run = Run(cpuPmd: false, gpuPmd: true);
            run.PmdCpuPower = [0, 0];
            select(_files.Save("A", run));

            report.ReportUsePMDValues = true;

            Assert.AreEqual((Sensors.Item1, Pmd.Item2, Sensors.Item3, Pmd.Item4), Power(report.ReportInfoCollection[0]));
        }

        [TestMethod]
        public void HidingTheAverageRow_KeepsASingleRecord()
        {
            using var subscriptions = new CxLangSubscriptions();
            var report = Report(out var select, showAverageRow: true);
            select(_files.Save("A", Run(cpuPmd: false, gpuPmd: false)));

            report.ReportShowAverageRow = false;

            Assert.AreEqual("A", report.ReportInfoCollection.Single().Game);
        }

        [TestMethod]
        public void Switching_RecomputesTheAverageRow()
        {
            using var subscriptions = new CxLangSubscriptions();
            var report = Report(out var select, showAverageRow: true);
            select(_files.Save("A", Run(cpuPmd: true, gpuPmd: true)));
            select(_files.Save("B", Run(cpuPmd: false, gpuPmd: false)));

            report.ReportUsePMDValues = true;

            Assert.HasCount(3, report.ReportInfoCollection);
            var average = report.ReportInfoCollection[2];
            Assert.IsTrue(average.IsAverageRow);
            Assert.AreEqual((45d, 225d, 22.5d, 4.5d), Power(average));
        }

        [TestMethod]
        public void AverageRow_ShowsTheAverageNumberOfSamples()
        {
            using var subscriptions = new CxLangSubscriptions();
            var report = Report(out var select, showAverageRow: true);
            select(_files.Save("A", RecordFiles.Run([.. Enumerable.Repeat(10d, 100)])));
            select(_files.Save("B", RecordFiles.Run([.. Enumerable.Repeat(10d, 201)])));

            Assert.AreEqual(151, report.ReportInfoCollection.Single(row => row.IsAverageRow).NumberOfSamples);
        }

        private ReportViewModel Report(out Action<IFileRecordInfo> select, bool showAverageRow = false)
        {
            var events = new EventAggregator();
            var report = _files.CreateReport(events, showAverageRow);
            select = record => events.GetEvent<PubSubEvent<ViewMessages.SelectSession>>()
                .Publish(new ViewMessages.SelectSession(null, record));
            return report;
        }

        private static (double, double, double, double) Power(ReportInfo row)
            => (row.CpuPower, row.GpuPower, row.CpuFpsPerWatt, row.GpuFpsPerWatt);

        private static SessionRun Run(bool cpuPmd, bool gpuPmd)
        {
            var run = RecordFiles.MeteredRun(10, gpuActive: 5, cpuActive: 5, cpuWatts: 50, gpuWatts: 200);
            if (cpuPmd) run.PmdCpuPower = [40, 40];
            if (gpuPmd) run.PmdGpuPower = [250, 250];
            return run;
        }
    }
}
