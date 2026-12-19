using System;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Data;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.Hardware.Controller;
using CapFrameX.Monitoring.Contracts;
using CapFrameX.Overlay;
using CapFrameX.PresentMonInterface;
using CapFrameX.Test.Mocks;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Newtonsoft.Json;
using Prism.Events;

namespace CapFrameX.Test.Overlay
{
    /// <summary>
    /// The per-entry unit style (raised like RTSS's superscript, or at the value's size on its
    /// baseline): its default, persistence, copies and the RTSS format it produces.
    /// </summary>
    [TestClass]
    public class OverlayUnitSuperscriptTest
    {
        private string _configFolder;
        private MockSensorService _sensorService;
        private string _rtssVariables;

        [TestInitialize]
        public void Setup()
        {
            _configFolder = Path.Combine(Path.GetTempPath(), "CxUnitSuperscript_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_configFolder);
            _sensorService = new MockSensorService(seed: 42);
        }

        [TestCleanup]
        public void Cleanup()
        {
            _sensorService.Dispose();
            Directory.Delete(_configFolder, recursive: true);
        }

        [TestMethod]
        public void ANewEntryRaisesItsUnit()
        {
            Assert.IsTrue(new OverlayEntryWrapper("OnlineAverage").UnitSuperscript);
        }

        [TestMethod]
        public void AProfileSavedWithoutTheFieldRaisesTheUnit()
        {
            var persistence = JsonConvert.DeserializeObject<OverlayEntryPersistence>(
                "{\"OverlayEntries\":[{\"Identifier\":\"OnlineAverage\",\"ValueFontSize\":120}]}");

            Assert.IsTrue(persistence.OverlayEntries.Single().UnitSuperscript);
        }

        [TestMethod]
        public void AnUnraisedUnitSurvivesSavingAndLoading()
        {
            var json = JsonConvert.SerializeObject(new OverlayEntryPersistence
            {
                OverlayEntries = new() { new OverlayEntryWrapper("OnlineAverage") { UnitSuperscript = false } }
            });

            var loaded = JsonConvert.DeserializeObject<OverlayEntryPersistence>(json);

            Assert.IsFalse(loaded.OverlayEntries.Single().UnitSuperscript);
        }

        [TestMethod]
        public void ChangingTheUnitStyleMarksTheFormatChanged()
        {
            var entry = new OverlayEntryWrapper("OnlineAverage") { FormatChanged = false };

            entry.UnitSuperscript = true;
            Assert.IsFalse(entry.FormatChanged, "The same value changes nothing.");

            entry.UnitSuperscript = false;
            Assert.IsTrue(entry.FormatChanged);
        }

        [TestMethod]
        public void CloneAndCopyFormattingCopyTheUnitStyle()
        {
            var source = new OverlayEntryWrapper("OnlineAverage") { UnitSuperscript = false };

            Assert.IsFalse(source.Clone().UnitSuperscript);

            var target = new OverlayEntryWrapper("OnlineP1");
            OverlayEntryProvider.CopyFormatting(source, target);
            Assert.IsFalse(target.UnitSuperscript);
        }

        [TestMethod]
        [DataRow(ApplyScope.GroupName)]
        [DataRow(ApplyScope.SensorType)]
        [DataRow(ApplyScope.AllValues)]
        public async Task ApplyingFormatToSeveralEntriesCopiesTheUnitStyle(ApplyScope scope)
        {
            var provider = CreateProvider();
            var entries = await provider.GetOverlayEntries(false);
            var selected = entries.Single(e => e.Identifier == "OnlineAverage");
            var target = entries.Single(e => e.Identifier == "OnlineP1");
            target.GroupName = selected.GroupName;
            selected.UnitSuperscript = false;

            var checkboxes = new OverlayEntryFormatChange { Colors = true, Limits = true, Format = false };
            Apply(provider, scope, selected, checkboxes);
            Assert.IsTrue(target.UnitSuperscript, "Without Format the unit style stays.");

            checkboxes.Format = true;
            Apply(provider, scope, selected, checkboxes);
            Assert.IsFalse(target.UnitSuperscript);
        }

        [TestMethod]
        [DataRow(true, 60)]
        [DataRow(false, 120)]
        public async Task RtssDrawsARaisedUnitAtHalfTheValueSizeAndAnotherAtTheValueSize(bool superscript, int unitSize)
        {
            var provider = CreateProvider();
            var entry = (await provider.GetOverlayEntries(false)).Single(e => e.Identifier == "OnlineAverage");
            entry.ValueFontSize = 120;
            entry.UnitSuperscript = superscript;
            entry.FormatChanged = true;

            await provider.GetOverlayEntries(true);

            var sizes = Regex.Matches(_rtssVariables, @"<S(\d+)=(-?\d+)>")
                .ToDictionary(m => m.Groups[1].Value, m => int.Parse(m.Groups[2].Value));
            var tags = Regex.Matches(entry.ValueFormat, @"<S(\d+)").Select(m => sizes[m.Groups[1].Value]).ToArray();
            CollectionAssert.AreEqual(new[] { 120, unitSize }, tags, entry.ValueFormat);
        }

        public enum ApplyScope { GroupName, SensorType, AllValues }

        private void Apply(OverlayEntryProvider provider, ApplyScope scope, IOverlayEntry selected,
            IOverlayEntryFormatChange checkboxes)
        {
            switch (scope)
            {
                case ApplyScope.GroupName:
                    provider.SetFormatForGroupName(selected.GroupName, selected, checkboxes);
                    break;
                case ApplyScope.SensorType:
                    provider.SetFormatForSensorType(
                        _sensorService.GetSensorTypeString(selected.OverlayEntryType, selected.StableIdentifier),
                        selected, checkboxes);
                    break;
                default:
                    provider.SetFormatForAllValues(selected, checkboxes);
                    break;
            }
        }

        private OverlayEntryProvider CreateProvider()
        {
            var core = new OverlayEntryCore();
            core.OverlayEntryCoreCompletionSource.SetResult(true);

            var appConfiguration = new Mock<IAppConfiguration>();
            appConfiguration.Setup(x => x.OverlayEntryConfigurationFile).Returns(0);
            appConfiguration.Setup(x => x.HardwareInfoSource).Returns("Auto");
            appConfiguration.Setup(x => x.OnValueChanged).Returns(Observable.Never<(string key, object value)>());

            var eventAggregator = new Mock<IEventAggregator>();
            eventAggregator.Setup(x => x.GetEvent<PubSubEvent<ViewMessages.OptionPopupClosed>>())
                .Returns(new PubSubEvent<ViewMessages.OptionPopupClosed>());

            var rtssService = new Mock<IRTSSService>();
            rtssService.Setup(x => x.ProcessIdStream).Returns(new BehaviorSubject<int>(0));
            rtssService.Setup(x => x.GetCurrentFramerate(It.IsAny<int>())).Returns(Tuple.Create(0.0, 0.0));
            rtssService.Setup(x => x.SetFormatVariables(It.IsAny<string>())).Callback<string>(v => _rtssVariables = v);

            var pathService = new Mock<IPathService>();
            pathService.Setup(x => x.ConfigFolder).Returns(_configFolder);

            var hookStatus = new Mock<IHookOverlayStatusService>();
            hookStatus.Setup(x => x.Current).Returns(new HookOverlayStatus(EHookOverlayStatus.Disabled));
            hookStatus.Setup(x => x.StatusStream).Returns(Observable.Never<HookOverlayStatus>());

            return new OverlayEntryProvider(_sensorService, appConfiguration.Object, eventAggregator.Object,
                Mock.Of<IOnlineMetricService>(), Mock.Of<ISystemInfo>(), rtssService.Object,
                Mock.Of<ISensorConfig>(), core, Mock.Of<IThreadAffinityController>(), pathService.Object,
                hookStatus.Object, Mock.Of<ILogger<OverlayEntryProvider>>(), () => Array.Empty<DetectedDisplay>());
        }
    }
}
