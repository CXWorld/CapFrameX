using System.Linq;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Data;
using CapFrameX.Data.Session.Classes;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.Statistics.NetStandard.Contracts;
using CapFrameX.ViewModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Prism.Events;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>
    /// A metadata edit no longer loads the record again, so the pages that show its metadata
    /// take it from the record update instead.
    /// </summary>
    [STATestClass]
    public class RecordMetadataDisplayTest
    {
        [TestMethod]
        public void AnalysisPage_ShowsTheEditedMetadataOfItsRecord()
        {
            var events = new EventAggregator();
            var model = new DataViewModel(Mock.Of<IStatisticProvider>(), Mock.Of<IFrametimeAnalyzer>(), events,
                Configuration(), CreateRecordManager(), null, NullLogger<DataViewModel>.Instance, new ApplicationState());
            var record = Record("record");
            Show(events, record);

            record.GameName = "Renamed";
            record.Comment = "edited";
            events.GetEvent<PubSubEvent<ViewMessages.UpdateRecordInfos>>().Publish(new ViewMessages.UpdateRecordInfos(record));

            Assert.AreEqual("Renamed", model.CurrentGameName);
            Assert.AreEqual("edited", model.SystemInfos.Single(info => info.Key == "Comment").Value);
            Assert.AreSame(record, model.RecordInfo);
        }

        // The hint on the page without a record follows it.
        [TestMethod]
        public void AnalysisPage_TellsWhenItsRecordChanges()
        {
            var events = new EventAggregator();
            var model = new DataViewModel(Mock.Of<IStatisticProvider>(), Mock.Of<IFrametimeAnalyzer>(), events,
                Configuration(), CreateRecordManager(), null, NullLogger<DataViewModel>.Instance, new ApplicationState());
            int changes = 0;
            model.PropertyChanged += (_, args) => changes += args.PropertyName == nameof(model.RecordInfo) ? 1 : 0;

            Show(events, Record("record"));
            Assert.AreEqual(1, changes);

            events.GetEvent<PubSubEvent<ViewMessages.UpdateSession>>().Publish(new ViewMessages.UpdateSession(null, null));
            Assert.AreEqual(2, changes);
            Assert.IsNull(model.RecordInfo);
        }

        // The page is created after the record list, so it also asks for what the list said before.
        [TestMethod]
        public void AnalysisPage_KnowsWhetherThereAreRecords()
        {
            var state = new ApplicationState();
            state.RecordListIsEmptyStream.OnNext(true);
            var model = new DataViewModel(Mock.Of<IStatisticProvider>(), Mock.Of<IFrametimeAnalyzer>(), new EventAggregator(),
                Configuration(), CreateRecordManager(), null, NullLogger<DataViewModel>.Instance, state);
            Assert.IsTrue(model.RecordListIsEmpty);

            state.RecordListIsEmptyStream.OnNext(false);
            Assert.IsFalse(model.RecordListIsEmpty);
        }

        [TestMethod]
        public void AnalysisPage_ForgetsTheSystemInfoOfADeletedRecord()
        {
            var events = new EventAggregator();
            var model = new DataViewModel(Mock.Of<IStatisticProvider>(), Mock.Of<IFrametimeAnalyzer>(), events,
                Configuration(), CreateRecordManager(), null, NullLogger<DataViewModel>.Instance, new ApplicationState());
            var record = Record("record");
            Show(events, record);
            events.GetEvent<PubSubEvent<ViewMessages.UpdateRecordInfos>>().Publish(new ViewMessages.UpdateRecordInfos(record));
            Assert.IsNotNull(model.SystemInfos);

            events.GetEvent<PubSubEvent<ViewMessages.UpdateSession>>().Publish(new ViewMessages.UpdateSession(null, null));
            Assert.IsNull(model.SystemInfos);
        }

        // Copying or moving a record publishes "no record" while another page is open.
        [TestMethod]
        public void AnalysisPage_ShowsTheSystemInfoOfARecordChosenAgain()
        {
            var events = new EventAggregator();
            var model = new DataViewModel(Mock.Of<IStatisticProvider>(), Mock.Of<IFrametimeAnalyzer>(), events,
                Configuration(), CreateRecordManager(), null, NullLogger<DataViewModel>.Instance, new ApplicationState());
            var record = Record("record");
            var session = new Session { Hash = "record" };
            void Publish(Session shown, IFileRecordInfo info)
                => events.GetEvent<PubSubEvent<ViewMessages.UpdateSession>>().Publish(new ViewMessages.UpdateSession(shown, info));
            Publish(session, record);
            model.OnNavigatedTo(null);
            Assert.IsNotNull(model.SystemInfos);

            model.OnNavigatedFrom(null);
            Publish(null, null);
            Publish(session, record);
            model.OnNavigatedTo(null);

            Assert.IsNotNull(model.SystemInfos);
        }

        [TestMethod]
        public void AnalysisPage_IgnoresTheEditOfAnotherRecord()
        {
            var events = new EventAggregator();
            var model = new DataViewModel(Mock.Of<IStatisticProvider>(), Mock.Of<IFrametimeAnalyzer>(), events,
                Configuration(), CreateRecordManager(), null, NullLogger<DataViewModel>.Instance, new ApplicationState());
            var record = Record("record");
            Show(events, record);
            var other = Record("other");

            other.GameName = "Renamed";
            events.GetEvent<PubSubEvent<ViewMessages.UpdateRecordInfos>>().Publish(new ViewMessages.UpdateRecordInfos(other));

            Assert.AreSame(record, model.RecordInfo);
            Assert.AreNotEqual("Renamed", model.CurrentGameName);
            Assert.IsNull(model.SystemInfos);
        }

        [TestMethod]
        public void SynchronizationPage_ShowsTheEditedGameNameOfItsRecord()
        {
            var events = new EventAggregator();
            var model = new SynchronizationViewModel(Mock.Of<IStatisticProvider>(), events, Configuration(),
                NullLogger<SynchronizationViewModel>.Instance);
            var record = Record("record");
            Show(events, record);
            var other = Record("other");

            other.GameName = "Other";
            events.GetEvent<PubSubEvent<ViewMessages.UpdateRecordInfos>>().Publish(new ViewMessages.UpdateRecordInfos(other));
            Assert.AreNotEqual("Other", model.CurrentGameName);

            record.GameName = "Renamed";
            events.GetEvent<PubSubEvent<ViewMessages.UpdateRecordInfos>>().Publish(new ViewMessages.UpdateRecordInfos(record));
            Assert.AreEqual("Renamed", model.CurrentGameName);
        }

        private static void Show(IEventAggregator events, IFileRecordInfo record)
            => events.GetEvent<PubSubEvent<ViewMessages.UpdateSession>>()
                .Publish(new ViewMessages.UpdateSession(new Session(), record));

        private static IFileRecordInfo Record(string id)
        {
            var record = new Mock<IFileRecordInfo>();
            record.SetupAllProperties();
            record.SetupGet(info => info.Id).Returns(id);
            record.Object.GameName = "Game";
            record.Object.Comment = "comment";
            return record.Object;
        }

        private static IAppConfiguration Configuration()
        {
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupAllProperties();
            return configuration.Object;
        }

        private static RecordManager CreateRecordManager()
            => new RecordManager(new Mock<ILogger<RecordManager>>().Object,
                null, null, null, null, null, null, null, new EventAggregator(), null, null);
    }
}
