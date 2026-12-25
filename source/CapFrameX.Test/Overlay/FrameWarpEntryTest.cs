using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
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
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Subjects;
using System.Threading.Tasks;

namespace CapFrameX.Test.Overlay
{
    /// <summary>
    /// The Frame Warp entry shows whether PresentMon sees warp markers of NVIDIA Reflex Frame Warp in
    /// the target's frames, for every renderer. PresentMon reports them only with PC latency tracking.
    /// </summary>
    [TestClass]
    public class FrameWarpEntryTest
    {
        private const string FrameWarp = "OnlineFrameWarp";
        private const string PcLatency = "OnlinePcLatency";

        private string _testConfigFolder;
        private MockSensorService _mockSensorService;
        private OverlayEntryCore _overlayEntryCore;
        private Mock<IAppConfiguration> _appConfigMock;
        private Mock<IOnlineMetricService> _onlineMetricServiceMock;
        private Subject<(string key, object value)> _configurationChanges;

        [TestInitialize]
        public void Setup()
        {
            // Empty folder: no saved configuration, so the provider builds the defaults.
            _testConfigFolder = Path.Combine(Path.GetTempPath(), "CxTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_testConfigFolder);

            _mockSensorService = new MockSensorService(seed: 42);
            _overlayEntryCore = new OverlayEntryCore();
            _overlayEntryCore.OverlayEntryCoreCompletionSource.SetResult(true);

            _appConfigMock = new Mock<IAppConfiguration>();
            _appConfigMock.Setup(x => x.OverlayEntryConfigurationFile).Returns(0);
            _appConfigMock.Setup(x => x.HardwareInfoSource).Returns("Auto");
            _appConfigMock.Setup(x => x.UsePcLatency).Returns(true);
            _configurationChanges = new Subject<(string key, object value)>();
            _appConfigMock.Setup(x => x.OnValueChanged).Returns(_configurationChanges);

            _onlineMetricServiceMock = new Mock<IOnlineMetricService>();
        }

        [TestCleanup]
        public void Cleanup()
        {
            _mockSensorService?.Dispose();
            _configurationChanges?.Dispose();

            try
            {
                if (Directory.Exists(_testConfigFolder))
                    Directory.Delete(_testConfigFolder, true);
            }
            catch { }
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void Default_IsAHiddenTextEntryThatFollowsPcLatencyTracking(bool usePcLatency)
        {
            _appConfigMock.Setup(x => x.UsePcLatency).Returns(usePcLatency);

            var defaults = OverlayUtils.GetOverlayEntryDefaults(_appConfigMock.Object);
            var identifiers = defaults.Select(entry => entry.Identifier).ToList();
            var frameWarp = defaults.Single(entry => entry.Identifier == FrameWarp);

            Assert.AreEqual(identifiers.IndexOf("OnlinePresentMode") + 1, identifiers.IndexOf(FrameWarp));
            Assert.AreEqual(EOverlayEntryType.OnlineMetric, frameWarp.OverlayEntryType);
            Assert.AreEqual(usePcLatency, frameWarp.IsEntryEnabled);
            Assert.AreEqual(usePcLatency, frameWarp.ShowOnOverlayIsEnabled);
            Assert.IsFalse(frameWarp.ShowOnOverlay);
            Assert.IsFalse(frameWarp.ShowGraphIsEnabled, "A text value has no graph.");
            Assert.AreEqual("Reflex Frame Warp", frameWarp.Description);
            Assert.AreEqual("Frame Warp", frameWarp.GroupName);
            Assert.AreEqual("N/A", frameWarp.Value);
        }

        [TestMethod]
        [DataRow(true, "Detected")]
        [DataRow(false, "Not detected")]
        [DataRow(null, "N/A")]
        public async Task ShownEntry_ShowsTheStatusOfTheTargetAsText(bool? detected, string expected)
        {
            _onlineMetricServiceMock.Setup(m => m.GetOnlineFrameWarpDetected()).Returns(detected);
            var provider = CreateProvider();
            await provider.GetOverlayEntries();
            provider.GetOverlayEntry(FrameWarp).ShowOnOverlay = true;

            var frameWarp = (await provider.GetOverlayEntries()).Single(entry => entry.Identifier == FrameWarp);

            Assert.AreEqual(expected, frameWarp.Value);
            Assert.IsFalse(frameWarp.IsNumeric);
            Assert.AreSame(frameWarp, _overlayEntryCore.GetRealtimeMetricEntry(FrameWarp),
                "The online metric service only evaluates the target's rows for an entry it knows.");
        }

        [TestMethod]
        public async Task HiddenEntry_DoesNotReadTheStatus()
        {
            var provider = CreateProvider();

            await provider.GetOverlayEntries();

            _onlineMetricServiceMock.Verify(m => m.GetOnlineFrameWarpDetected(), Times.Never);
        }

        // Switching PC latency tracking changes what the entries can show, not the profile.
        [TestMethod]
        [DataRow(FrameWarp, true)]
        [DataRow(FrameWarp, false)]
        [DataRow(PcLatency, true)]
        [DataRow(PcLatency, false)]
        public async Task SwitchingPcLatencyTracking_KeepsTheUsersChoiceAndTheProfile(string identifier, bool shown)
        {
            var provider = CreateProvider();
            await provider.GetOverlayEntries();
            var entry = provider.GetOverlayEntry(identifier);
            entry.ShowOnOverlay = shown;
            int profileEdits = 0;
            entry.PropertyChangedAction = () => profileEdits++;

            _configurationChanges.OnNext((nameof(IAppConfiguration.UsePcLatency), false));
            Assert.IsFalse(entry.IsEntryEnabled, "No renderer may show a value that is not measured.");
            Assert.IsFalse(entry.ShowOnOverlayIsEnabled);
            Assert.AreEqual(shown, entry.ShowOnOverlay);

            _configurationChanges.OnNext((nameof(IAppConfiguration.UsePcLatency), true));
            Assert.IsTrue(entry.IsEntryEnabled);
            Assert.IsTrue(entry.ShowOnOverlayIsEnabled);
            Assert.AreEqual(shown, entry.ShowOnOverlay);
            Assert.AreEqual(0, profileEdits, "The user edited nothing.");
        }

        [TestMethod]
        [DataRow(FrameWarp)]
        [DataRow(PcLatency)]
        public async Task ProfileLoadedWhilePcLatencyTrackingIsOff_KeepsTheUsersChoice(string identifier)
        {
            var savedEntries = OverlayUtils.GetOverlayEntryDefaults(_appConfigMock.Object).ToList();
            savedEntries.Single(entry => entry.Identifier == identifier).ShowOnOverlay = true;
            File.WriteAllText(
                Path.Combine(_testConfigFolder, "OverlayEntryConfiguration_0.json"),
                JsonConvert.SerializeObject(new OverlayEntryPersistence { OverlayEntries = savedEntries }));
            _appConfigMock.Setup(x => x.UsePcLatency).Returns(false);

            var provider = CreateProvider();
            var loaded = (await provider.GetOverlayEntries(updateFormats: false)).Single(entry => entry.Identifier == identifier);

            Assert.IsFalse(loaded.IsEntryEnabled);
            Assert.IsTrue(loaded.ShowOnOverlay, "Starting with tracking off took the value out of the profile.");
        }

        [TestMethod]
        public async Task EntriesWithoutPcLatencyTracking_AreNotRead()
        {
            var provider = CreateProvider();
            await provider.GetOverlayEntries();
            provider.GetOverlayEntry(FrameWarp).ShowOnOverlay = true;
            provider.GetOverlayEntry(PcLatency).ShowOnOverlay = true;
            _configurationChanges.OnNext((nameof(IAppConfiguration.UsePcLatency), false));
            _onlineMetricServiceMock.Invocations.Clear();

            await provider.GetOverlayEntries();

            _onlineMetricServiceMock.Verify(m => m.GetOnlineFrameWarpDetected(), Times.Never);
            _onlineMetricServiceMock.Verify(m => m.GetOnlinePcLatencyAverageValue(), Times.Never);
        }

        [TestMethod]
        public async Task TelemetryValue_IsTheStatusWhenRequested()
        {
            var provider = CreateProvider();
            await provider.GetTelemetrySourcesAsync();
            var requested = new HashSet<string> { FrameWarp };

            _onlineMetricServiceMock.Setup(m => m.GetOnlineFrameWarpDetected()).Returns(true);
            Assert.AreEqual("Detected", provider.GetTelemetryValues(requested)[FrameWarp]);
            _onlineMetricServiceMock.Setup(m => m.GetOnlineFrameWarpDetected()).Returns((bool?)null);
            Assert.IsNull(provider.GetTelemetryValues(requested)[FrameWarp]);

            _onlineMetricServiceMock.Invocations.Clear();
            Assert.IsFalse(provider.GetTelemetryValues(new HashSet<string> { "CaptureTimer" }).ContainsKey(FrameWarp));
            _onlineMetricServiceMock.Verify(m => m.GetOnlineFrameWarpDetected(), Times.Never);
        }

        [TestMethod]
        public async Task SavedProfileWithoutTheEntry_GetsItHiddenBehindThePresentMode()
        {
            var savedEntries = OverlayUtils.GetOverlayEntryDefaults(_appConfigMock.Object)
                .Where(entry => entry.Identifier != FrameWarp)
                .ToList();
            File.WriteAllText(
                Path.Combine(_testConfigFolder, "OverlayEntryConfiguration_0.json"),
                JsonConvert.SerializeObject(new OverlayEntryPersistence { OverlayEntries = savedEntries }));

            var provider = CreateProvider();
            var entries = (await provider.GetOverlayEntries(updateFormats: false)).ToList();
            var identifiers = entries.Select(entry => entry.Identifier).ToList();

            Assert.AreEqual(identifiers.IndexOf("OnlinePresentMode") + 1, identifiers.IndexOf(FrameWarp));
            Assert.IsFalse(entries.Single(entry => entry.Identifier == FrameWarp).ShowOnOverlay);
        }

        // The values are words, not sensor names: without an entry of their own the sensor phrases
        // of a language would translate them word by word.
        [TestMethod]
        public void EveryLanguageTranslatesTheValues()
        {
            string folder = Path.Combine(RepositoryRoot(), "source", "CapFrameX.Contracts", "Localization");
            foreach (string file in Directory.GetFiles(folder, "*.json"))
            {
                var overlay = (Newtonsoft.Json.Linq.JObject)Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(file))["overlay"];
                string detected = (string)overlay[FrameWarpLabel.ForState(true)];
                string notDetected = (string)overlay[FrameWarpLabel.ForState(false)];
                Assert.IsFalse(string.IsNullOrWhiteSpace(detected), file);
                Assert.IsFalse(string.IsNullOrWhiteSpace(notDetected), file);
                Assert.AreNotEqual(detected, notDetected, file);
            }
        }

        private static string RepositoryRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName, "CapFrameX.sln")))
                directory = directory.Parent;
            Assert.IsNotNull(directory, "The repository root was not found.");
            return directory.FullName;
        }

        private OverlayEntryProvider CreateProvider()
        {
            var eventAggregator = new Mock<IEventAggregator>();
            eventAggregator
                .Setup(x => x.GetEvent<PubSubEvent<ViewMessages.OptionPopupClosed>>())
                .Returns(new PubSubEvent<ViewMessages.OptionPopupClosed>());

            var rtssService = new Mock<IRTSSService>();
            rtssService.Setup(x => x.ProcessIdStream).Returns(new BehaviorSubject<int>(0));
            rtssService.Setup(x => x.GetCurrentFramerate(It.IsAny<int>())).Returns(Tuple.Create(0.0, 0.0));

            var pathService = new Mock<IPathService>();
            pathService.Setup(x => x.ConfigFolder).Returns(_testConfigFolder);

            var hookOverlayStatus = new Mock<IHookOverlayStatusService>();
            hookOverlayStatus.Setup(x => x.Current).Returns(new HookOverlayStatus(EHookOverlayStatus.Disabled));
            hookOverlayStatus.Setup(x => x.StatusStream).Returns(new Subject<HookOverlayStatus>());

            return new OverlayEntryProvider(
                _mockSensorService,
                _appConfigMock.Object,
                eventAggregator.Object,
                _onlineMetricServiceMock.Object,
                new Mock<ISystemInfo>().Object,
                rtssService.Object,
                new Mock<ISensorConfig>().Object,
                _overlayEntryCore,
                new Mock<IThreadAffinityController>().Object,
                pathService.Object,
                hookOverlayStatus.Object,
                new Mock<ILogger<OverlayEntryProvider>>().Object,
                () => Array.Empty<DetectedDisplay>());
        }
    }
}
