using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CapFrameX.Configuration;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Data;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.Test.Localization;
using CapFrameX.ViewModel;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Prism.Events;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>The sensor statistics of the selected record, which other pages select as well.</summary>
    [STATestClass]
    [DoNotParallelize]
    public class SensorViewModelReportTest
    {
        [TestMethod]
        public void ReturningAfterSelectingAnotherRecordAndTheFirstOneAgain_ShowsItsStatistics()
        {
            using var subscriptions = new CxLangSubscriptions();
            var events = new EventAggregator();
            var model = CreateModel(events);
            var first = Session();
            model.OnNavigatedTo(null);
            Select(events, first);
            Assert.HasCount(1, model.SensorReportItems);

            model.OnNavigatedFrom(null);
            Select(events, Session());
            Select(events, first);
            model.OnNavigatedTo(null);

            Assert.HasCount(1, model.SensorReportItems);
        }

        [TestMethod]
        public void ReturningWithoutANewSelection_KeepsTheShownStatistics()
        {
            using var subscriptions = new CxLangSubscriptions();
            var events = new EventAggregator();
            var model = CreateModel(events);
            model.OnNavigatedTo(null);
            Select(events, Session());
            var shown = model.SensorReportItems[0];

            model.OnNavigatedFrom(null);
            model.OnNavigatedTo(null);

            Assert.AreSame(shown, model.SensorReportItems[0], "The statistics of several records must survive a visit to another page.");
        }

        // The values behind a gap moved up a row, beside the wrong time, and the last cell became 0.
        [TestMethod]
        public void RawSensorTable_LeavesTheCellOfAMissingValueEmpty()
        {
            var run = new SessionSensorData2
            {
                ["MeasureTime"] = Entry("MeasureTime", "Time", 0, 1, 2),
                ["clock"] = Entry("CPU Max", "Clock", double.NaN, 5000, 4900),
                ["load"] = Entry("CPU Total", "Load", 20, 40, 60)
            };

            AssertColumn([run], "CPU Max", "", "5000", "4900");
            AssertColumn([run], "CPU Total", "20", "40", "60");
        }

        [TestMethod]
        public void RawSensorTable_KeepsTheRowsOfTheNextRunBehindARunThatEndsEarly()
        {
            var first = new SessionSensorData2
            {
                ["MeasureTime"] = Entry("MeasureTime", "Time", 0, 1),
                ["clock"] = Entry("CPU Max", "Clock", 4800)
            };
            var second = new SessionSensorData2
            {
                ["MeasureTime"] = Entry("MeasureTime", "Time", 0, 1),
                ["clock"] = Entry("CPU Max", "Clock", 5000, 4900)
            };

            AssertColumn([first, second], "CPU Max", "4800", "", "5000", "4900");
        }

        [TestMethod]
        public void RawSensorTable_WithAGapInTheGpuLoad_KeepsTheShareOfTimeInTheGpuLimit()
        {
            var run = new SessionSensorData2
            {
                ["MeasureTime"] = Entry("MeasureTime", "Time", 0, 1, 2),
                ["gpu"] = Entry("GPU Core", "Load", double.NaN, 99, 50)
            };

            AssertColumn([run], "GPU Core", "", "99", "50");
            AssertColumn([run], "GPU Limit Time", "50", "50", "50");
        }

        [TestMethod]
        public void RawSensorTable_OfARunWithoutSensorLogging_LeavesThatRunOut()
        {
            var run = new SessionSensorData2
            {
                ["MeasureTime"] = Entry("MeasureTime", "Time", 0),
                ["load"] = Entry("CPU Total", "Load", 20)
            };

            Assert.AreEqual(string.Empty, SensorViewModel.BuildRawSensorTable([null]));
            AssertColumn([null, run], "CPU Total", "20");
        }

        private static void AssertColumn(ISessionSensorData2[] runs, string name, params string[] expected)
        {
            var rows = SensorViewModel.BuildRawSensorTable(runs).Trim('\r', '\n').Split(Environment.NewLine).Select(row => row.Split('\t')).ToArray();
            int column = Array.FindIndex(rows[0], header => header.StartsWith(name));
            CollectionAssert.AreEqual(expected, rows.Skip(1).Select(row => row[column]).ToArray());
        }

        private static SensorViewModel CreateModel(IEventAggregator events)
        {
            var sensors = new Mock<ISensorService>();
            sensors.SetupGet(service => service.SensorServiceCompletionSource).Returns(new TaskCompletionSource<bool>());
            return new SensorViewModel(Mock.Of<IAppConfiguration>(), events, sensors.Object, Mock.Of<IPathService>(),
                Mock.Of<ISensorEntryProvider>(), NullLogger<SensorViewModel>.Instance, null, null, new ApplicationState());
        }

        private static void Select(IEventAggregator events, ISession session)
            => events.GetEvent<PubSubEvent<ViewMessages.UpdateSession>>()
                .Publish(new ViewMessages.UpdateSession(session, Mock.Of<IFileRecordInfo>()));

        private static ISession Session()
        {
            var run = RecordFiles.Run();
            run.SensorData2 = new SessionSensorData2
            {
                ["MeasureTime"] = Entry("MeasureTime", "Time", 0, 1),
                ["cpu"] = Entry("CPU Total", "Load", 20, 40)
            };
            return RecordFiles.SessionWith("Game", run);
        }

        private static SessionSensorEntry Entry(string name, string type, params double[] values)
        {
            var entry = new SessionSensorEntry(name, type);
            foreach (double value in values) entry.Values.AddLast(value);
            return entry;
        }
    }
}
