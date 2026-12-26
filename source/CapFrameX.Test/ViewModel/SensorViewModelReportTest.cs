using System.Collections.Generic;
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
