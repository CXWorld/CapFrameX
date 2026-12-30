using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Logging;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Capture.Contracts;
using CapFrameX.Data;
using CapFrameX.Data.CaptureTarget;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.Monitoring.Contracts;
using CapFrameX.Overlay;
using CapFrameX.PresentMonInterface;
using CapFrameX.Statistics.NetStandard.Contracts;
using CapFrameX.Test.Mocks;
using CapFrameX.View;
using CapFrameX.ViewModel;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Prism.Events;
using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Subjects;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace CapFrameX.Test.ViewModel
{
    [TestClass]
    public class CaptureViewModelTest
    {
        private const string VkcubeProcess = "vkcube.exe";
        private const int VkcubeProcessId = 1337;

        private MockCaptureService _mockCaptureService;
        private MockSensorService _mockSensorService;
        private MockRecordManager _mockRecordManager;
        private MockPoweneticsService _mockPoweneticsService;
        private MockBenchlabService _mockBenchlabService;

        private Mock<IAppConfiguration> _appConfigurationMock;
        private Mock<IOverlayService> _overlayServiceMock;
        private Mock<IOverlayEntryProvider> _overlayEntryProviderMock;
        private Mock<IRTSSService> _rtssServiceMock;
        private Mock<IOnlineMetricService> _onlineMetricServiceMock;
        private Mock<IStatisticProvider> _statisticProviderMock;
        private Mock<ILogEntryManager> _logEntryManagerMock;
        private Mock<ISensorConfig> _sensorConfigMock;
        private Mock<ILogger<CaptureViewModel>> _captureVmLoggerMock;
        private Mock<ILogger<CaptureManager>> _captureManagerLoggerMock;
        private Mock<ILogger<SoundManager>> _soundManagerLoggerMock;
        private Mock<ILogger<ProcessList>> _processListLoggerMock;
        private Mock<IOverlayEntry> _runHistoryOverlayEntryMock;

        private Subject<int> _processIdStream;
        private Subject<int> _processCountStream;
        private EventAggregator _eventAggregator;
        private ProcessList _processList;
        private SoundManager _soundManager;
        private CaptureManager _captureManager;
        private readonly HistoricalScheduler _frameDeliveryClock = new HistoricalScheduler();
        private FrameDeliveryMonitor _frameDeliveryMonitor;
        private bool _isSessionOrphaned;
        private uint _lostEvents;
        // The installed foreground hook (null without one); tests call it for a foreground change.
        private Action<int> _foregroundHook;

        [TestInitialize]
        public void Setup()
        {
            _ = Dispatcher.CurrentDispatcher;

            _mockCaptureService = new MockCaptureService(seed: 42) { EmissionIntervalMs = 0 };
            _mockSensorService = new MockSensorService(seed: 42);
            _mockRecordManager = new MockRecordManager();
            _mockPoweneticsService = new MockPoweneticsService(seed: 42);
            _mockBenchlabService = new MockBenchlabService(seed: 42);

            _appConfigurationMock = new Mock<IAppConfiguration>();
            _overlayServiceMock = new Mock<IOverlayService>();
            _overlayEntryProviderMock = new Mock<IOverlayEntryProvider>();
            _rtssServiceMock = new Mock<IRTSSService>();
            _onlineMetricServiceMock = new Mock<IOnlineMetricService>();
            _statisticProviderMock = new Mock<IStatisticProvider>();
            _logEntryManagerMock = new Mock<ILogEntryManager>();
            _sensorConfigMock = new Mock<ISensorConfig>();
            _captureVmLoggerMock = new Mock<ILogger<CaptureViewModel>>();
            _captureManagerLoggerMock = new Mock<ILogger<CaptureManager>>();
            _soundManagerLoggerMock = new Mock<ILogger<SoundManager>>();
            _processListLoggerMock = new Mock<ILogger<ProcessList>>();
            _runHistoryOverlayEntryMock = new Mock<IOverlayEntry>();

            _eventAggregator = new EventAggregator();
            _processIdStream = new Subject<int>();
            _processCountStream = new Subject<int>();

            SetupAppConfiguration();
            SetupServices();

            _processList = CreateProcessListForTests();
            _soundManager = new SoundManager(_appConfigurationMock.Object, _soundManagerLoggerMock.Object);

            _captureManager = new CaptureManager(
                _mockCaptureService,
                _mockSensorService,
                _overlayServiceMock.Object,
                _soundManager,
                _mockRecordManager,
                _captureManagerLoggerMock.Object,
                _appConfigurationMock.Object,
                _rtssServiceMock.Object,
                _sensorConfigMock.Object,
                _processList,
                _mockPoweneticsService,
                _mockBenchlabService,
                _logEntryManagerMock.Object);

            _mockCaptureService.AddProcess(VkcubeProcess, VkcubeProcessId);
            _processList.AddEntry(VkcubeProcess, null, false, 30d);
            _frameDeliveryMonitor = new FrameDeliveryMonitor(() => _lostEvents += _isSessionOrphaned ? 5000u : 0u, () => _isSessionOrphaned,
                () => !(_isSessionOrphaned = false), _frameDeliveryClock);
        }

        [TestCleanup]
        public void Cleanup()
        {
            _frameDeliveryMonitor?.Dispose();
            _mockCaptureService?.Dispose();
            _mockSensorService?.Dispose();
            _mockPoweneticsService?.Dispose();
            _captureManager?.StopFillArchive();
        }

        // With a decimal comma in Windows, "1,5" was stored as 15 seconds and ".5" not at all.
        [TestMethod]
        [DataRow("en-US", "1.5", 1.5)]
        [DataRow("en-US", "1,5", 1.5)]
        [DataRow("es-AR", "1.5", 1.5)]
        [DataRow("es-AR", "1,5", 1.5)]
        [DataRow("de-DE", ".5", 0.5)]
        [DataRow("ru-RU", "0.5", 0.5)]
        [DataRow("de-DE", "1..5", 3d)]
        [DataRow("de-DE", "-1", 3d)]
        public void CaptureDelay_IsReadTheSameWithEveryRegion(string region, string text, double expected)
        {
            var before = CultureInfo.CurrentCulture;
            var sut = CreateSut();
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo(region);
                sut.CaptureDelayString = "3";

                sut.CaptureDelayString = text;

                Assert.AreEqual(expected, _appConfigurationMock.Object.CaptureDelay);
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
                DisposeHeartbeat(sut);
            }
        }

        // A click empties the box; without input the delay stays, whichever way the box is left.
        [STATestMethod]
        public void CaptureDelay_StaysWhenTheMouseLeavesTheEmptyBox()
        {
            var sut = CreateSut();
            try
            {
                sut.CaptureDelayString = "3";
                var box = new TextBox { DataContext = sut };
                box.SetBinding(TextBox.TextProperty, new Binding(nameof(sut.CaptureDelayString)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
                var page = RuntimeHelpers.GetUninitializedObject(typeof(CaptureView));

                foreach (string handler in new[] { "TextBox_PreviewMouseDown", "TextBox_MouseLeave" })
                    typeof(CaptureView).GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(page, new object[] { box, null });

                Assert.AreEqual(3d, _appConfigurationMock.Object.CaptureDelay);
            }
            finally
            {
                DisposeHeartbeat(sut);
            }
        }

        [TestMethod]
        [DataRow("1,5", "1.5")]
        [DataRow("1,,5", "3")]
        [DataRow("", "3")]
        public void CaptureDelay_ShowsWhatIsStoredOnceTheBoxIsLeft(string text, string expected)
        {
            var sut = CreateSut();
            try
            {
                sut.CaptureDelayString = "3";
                sut.CaptureDelayString = text;

                sut.RestoreCaptureDelay();

                Assert.AreEqual(expected, sut.CaptureDelayString);
            }
            finally
            {
                DisposeHeartbeat(sut);
            }
        }

        [TestMethod]
        public void Constructor_InitializesFrametimeModelAndReadyState()
        {
            var sut = CreateSut();

            Assert.IsNotNull(sut.FrametimeModel);
            Assert.IsTrue(sut.CaptureStateInfo.IndexOf("Service ready", StringComparison.Ordinal) >= 0);
            Assert.IsTrue(sut.CaptureStateInfo.IndexOf(_appConfigurationMock.Object.CaptureHotKey, StringComparison.Ordinal) >= 0);
            Assert.AreEqual(_appConfigurationMock.Object.CaptureTime.ToString(CultureInfo.InvariantCulture), sut.CaptureTimeString);

            DisposeHeartbeat(sut);
        }

        [TestMethod]
        public void ClearingHotkeys_PersistsDisabledValuesAndUpdatesCaptureInstructions()
        {
            var sut = CreateSut();
            try
            {
                sut.CaptureHotkeyString = string.Empty;
                sut.ResetHistoryHotkeyString = string.Empty;

                Assert.AreEqual(string.Empty, _appConfigurationMock.Object.CaptureHotKey);
                Assert.AreEqual(string.Empty, _appConfigurationMock.Object.ResetHistoryHotkey);
                StringAssert.Contains(sut.CaptureStateInfo, "Capture hotkey disabled.");

                InvokePrivate(sut, "UpdateProcessToCaptureList");
                StringAssert.Contains(sut.CaptureStateInfo, "Capture hotkey disabled.");
                Assert.IsFalse(sut.CaptureStateInfo.Contains("Press"));

                sut.CaptureHotkeyString = "Alt+NotAKey";
                Assert.AreEqual(string.Empty, _appConfigurationMock.Object.CaptureHotKey);

                sut.CaptureHotkeyString = "Control+F9";
                sut.ResetHistoryHotkeyString = "Alt+R";
                Assert.AreEqual("Control+F9", _appConfigurationMock.Object.CaptureHotKey);
                Assert.AreEqual("Alt+R", _appConfigurationMock.Object.ResetHistoryHotkey);
                StringAssert.Contains(sut.CaptureStateInfo, "Control+F9");
                Assert.IsFalse(sut.CaptureStateInfo.Contains("disabled"));
            }
            finally
            {
                DisposeHeartbeat(sut);
            }
        }

        [TestMethod]
        public void Constructor_WithDisabledCaptureHotkey_ShowsDisabledInstruction()
        {
            _appConfigurationMock.Object.CaptureHotKey = string.Empty;
            _appConfigurationMock.Object.ResetHistoryHotkey = string.Empty;
            var sut = CreateSut();
            try
            {
                StringAssert.Contains(sut.CaptureStateInfo, "Capture hotkey disabled.");
                Assert.IsFalse(sut.CaptureStateInfo.Contains("Press"));
            }
            finally
            {
                DisposeHeartbeat(sut);
            }
        }

        [TestMethod]
        public void UpdateProcessToCaptureList_WithVkcube_AutoDetectsAndPublishesProcessId()
        {
            var sut = CreateSut();
            ViewMessages.CurrentProcessToCapture published = null;
            int? lastProcessId = null;

            _eventAggregator.GetEvent<PubSubEvent<ViewMessages.CurrentProcessToCapture>>()
                .Subscribe(msg => published = msg);
            _processIdStream.Subscribe(id => lastProcessId = id);

            InvokePrivate(sut, "UpdateProcessToCaptureList");

            Assert.IsTrue(sut.ProcessesToCapture.Any(p => p == VkcubeProcess));
            Assert.IsTrue(sut.CaptureStateInfo.IndexOf("\"vkcube\" auto-detected", StringComparison.Ordinal) >= 0);
            Assert.IsNotNull(published);
            Assert.AreEqual(VkcubeProcess, published.Process);
            Assert.AreEqual(VkcubeProcessId, published.ProcessId);
            Assert.AreEqual(VkcubeProcessId, lastProcessId);

            DisposeHeartbeat(sut);
        }

        [TestMethod]
        public void UpdateProcessToCaptureList_WithMultipleProcesses_ShowsMultipleProcessesDetected()
        {
            var sut = CreateSut();
            _mockCaptureService.AddProcess("second.exe", 4242);
            int? lastProcessId = null;
            int? lastProcessCount = null;
            _processIdStream.Subscribe(id => lastProcessId = id);
            _processCountStream.Subscribe(count => lastProcessCount = count);

            InvokePrivate(sut, "UpdateProcessToCaptureList");

            // No target PID without a selection, yet the hook-free overlay must stay visible.
            Assert.AreEqual(0, lastProcessId);
            Assert.AreEqual(2, lastProcessCount);
            Assert.IsTrue(sut.CaptureStateInfo.IndexOf("Multiple processes detected", StringComparison.Ordinal) >= 0);
            _overlayServiceMock.Verify(x => x.SetCaptureServiceStatus("Multiple processes detected"), Times.AtLeastOnce);

            DisposeHeartbeat(sut);
        }

        [TestMethod]
        public void UpdateProcessToCaptureList_SecondProcess_KeepsThePreviousTarget()
        {
            // Before the automatic selection a browser that started to present beside the game
            // took the target away and hid the in-game overlay.
            var sut = CreateDurationSut();
            int? lastProcessId = null;
            _processIdStream.Subscribe(id => lastProcessId = id);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            Assert.AreEqual(VkcubeProcessId, lastProcessId);

            _mockCaptureService.AddProcess("msedge.exe", 4242);
            InvokePrivate(sut, "UpdateProcessToCaptureList");

            Assert.AreEqual(VkcubeProcessId, lastProcessId);
            StringAssert.Contains(sut.CaptureStateInfo, "\"vkcube\" auto-selected from 2 processes.");
            Assert.IsTrue(sut.RememberGameCaptureTimeCommand.CanExecute(null));
        }

        [TestMethod]
        public void UpdateProcessToCaptureList_GpuDominantProcess_BecomesTheTarget()
        {
            var sut = CreateDurationSut();
            _mockCaptureService.AddProcess("game.exe", 4242);
            SetActivity(VkcubeProcess, VkcubeProcessId, gpuBusyShare: 0.03);
            SetActivity("game.exe", 4242, gpuBusyShare: 0.55);
            ViewMessages.CurrentProcessToCapture published = null;
            _eventAggregator.GetEvent<PubSubEvent<ViewMessages.CurrentProcessToCapture>>()
                .Subscribe(msg => published = msg);

            InvokePrivate(sut, "UpdateProcessToCaptureList");

            Assert.AreEqual("game.exe", published.Process);
            Assert.AreEqual(4242, published.ProcessId);
            Assert.IsNull(sut.SelectedProcessToCapture, "The automatic target is no selection.");
            StringAssert.Contains(sut.CaptureStateInfo, "auto-selected from 2 processes");
            _captureVmLoggerMock.Verify(logger => logger.Log(LogLevel.Information, It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString().Contains("GpuDominant")),
                It.IsAny<Exception>(), It.IsAny<Func<It.IsAnyType, Exception, string>>()), Times.Once);
        }

        [TestMethod]
        public void UpdateProcessToCaptureList_OverlayPreview_BecomesTheTargetBesideAnotherProcess()
        {
            _rtssServiceMock.SetupProperty(x => x.PreviewProcessId);
            _mockCaptureService.RemoveProcess(VkcubeProcessId);
            _mockCaptureService.AddProcess("other.exe", 4242);
            var sut = CreateDurationSut();
            int? lastProcessId = null;
            _processIdStream.Subscribe(id => lastProcessId = id);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            Assert.AreEqual(4242, lastProcessId);

            _rtssServiceMock.Object.PreviewProcessId = VkcubeProcessId;
            _mockCaptureService.AddProcess(VkcubeProcess, VkcubeProcessId);
            SetActivity("other.exe", 4242, gpuBusyShare: 0.02);
            SetActivity(VkcubeProcess, VkcubeProcessId, gpuBusyShare: 0.01);
            InvokePrivate(sut, "UpdateProcessToCaptureList");

            Assert.AreEqual(VkcubeProcessId, lastProcessId, "The overlays follow the preview.");

            _rtssServiceMock.Object.PreviewProcessId = 0;
            _mockCaptureService.RemoveProcess(VkcubeProcessId);
            InvokePrivate(sut, "UpdateProcessToCaptureList");

            Assert.AreEqual(4242, lastProcessId, "The closed preview gives the target back.");
        }

        [TestMethod]
        public void UpdateProcessToCaptureList_SelectionWinsOverTheAutomaticTarget()
        {
            var sut = CreateDurationSut();
            _mockCaptureService.AddProcess("game.exe", 4242);
            SetActivity(VkcubeProcess, VkcubeProcessId, gpuBusyShare: 0.03);
            SetActivity("game.exe", 4242, gpuBusyShare: 0.55);
            int? lastProcessId = null;
            _processIdStream.Subscribe(id => lastProcessId = id);
            InvokePrivate(sut, "UpdateProcessToCaptureList");

            sut.SelectedProcessToCapture = VkcubeProcess;
            InvokePrivate(sut, "UpdateProcessToCaptureList");

            Assert.AreEqual(VkcubeProcessId, lastProcessId);
            StringAssert.Contains(sut.CaptureStateInfo, "\"vkcube\" selected.");
        }

        [TestMethod]
        public void CaptureRequest_TakesTheProcessInTheForegroundAndTheOverlaysFollow()
        {
            var sut = CreateDurationSut();
            _mockCaptureService.AddProcess("game.exe", 4242);
            int? lastProcessId = null;
            _processIdStream.Subscribe(id => lastProcessId = id);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            Assert.AreEqual(0, lastProcessId, "Nothing tells the processes apart yet.");

            _foregroundHook(4242);
            var target = ((string, int))typeof(CaptureViewModel)
                .GetMethod("GetCaptureRequestTarget", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(sut, null);

            Assert.AreEqual(("game.exe", 4242), target);
            Assert.AreEqual(4242, lastProcessId);

            // The heartbeat keeps the target although the game left the foreground.
            _foregroundHook(999);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            Assert.AreEqual(4242, lastProcessId);
        }

        [TestMethod]
        public void ForegroundHook_ExistsOnlyWhileProcessesAreListed()
        {
            var sut = CreateDurationSut();
            _mockCaptureService.RemoveProcess(VkcubeProcessId);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            Assert.IsNull(_foregroundHook, "Nothing is listed.");

            _mockCaptureService.AddProcess(VkcubeProcess, VkcubeProcessId);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            Assert.IsNotNull(_foregroundHook);

            _mockCaptureService.RemoveProcess(VkcubeProcessId);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            Assert.IsNull(_foregroundHook);
        }

        [TestMethod]
        public void SingleProcess_NeedsNoRules()
        {
            var sut = CreateDurationSut();
            int? lastProcessId = null;
            _processIdStream.Subscribe(id => lastProcessId = id);

            InvokePrivate(sut, "UpdateProcessToCaptureList");
            InvokePrivate(sut, "UpdateProcessToCaptureList");

            Assert.AreEqual(VkcubeProcessId, lastProcessId);
            Assert.AreEqual(0, _mockCaptureService.ProcessActivityRequests);
        }

        [TestMethod]
        public void Selection_SuspendsTheRulesUntilItIsCleared()
        {
            var sut = CreateDurationSut();
            _mockCaptureService.AddProcess("game.exe", 4242);
            SetActivity(VkcubeProcess, VkcubeProcessId, gpuBusyShare: 0.03);
            SetActivity("game.exe", 4242, gpuBusyShare: 0.55);
            int? lastProcessId = null;
            _processIdStream.Subscribe(id => lastProcessId = id);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            Assert.AreEqual(4242, lastProcessId);
            int requests = _mockCaptureService.ProcessActivityRequests;

            sut.SelectedProcessToCapture = VkcubeProcess;
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            Assert.AreEqual(requests, _mockCaptureService.ProcessActivityRequests);
            Assert.AreEqual(VkcubeProcessId, lastProcessId);

            // Cleared, the rules run at once; the GPU load decides over the previous target.
            sut.SelectedProcessToCapture = null;
            Assert.AreEqual(requests + 1, _mockCaptureService.ProcessActivityRequests);
            Assert.AreEqual(4242, lastProcessId);
        }

        [TestMethod]
        public void UpdateProcessToCaptureList_IgnoredProcess_LeavesTheListAfterTheChange()
        {
            // The ignore filter is cached between list updates; a change of the process list
            // must reach the next update.
            var sut = CreateDurationSut();
            _mockCaptureService.AddProcess("second", 4242);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            Assert.AreEqual(2, sut.ProcessesToCapture.Count);

            _processList.AddEntry("second", null, blacklist: true);
            InvokePrivate(sut, "UpdateProcessToCaptureList");

            CollectionAssert.AreEqual(new[] { VkcubeProcess }, sut.ProcessesToCapture.ToArray());
        }

        [TestMethod]
        public void UpdateProcessToCaptureList_ReplacesProcessesInfo()
        {
            var sut = CreateDurationSut();
            _mockCaptureService.AddProcess("second", 4242);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            var listed = sut.ProcessesInfo;

            _processList.AddEntry("second", null, blacklist: true);
            InvokePrivate(sut, "UpdateProcessToCaptureList");

            Assert.AreEqual((VkcubeProcess, VkcubeProcessId), sut.ProcessesInfo.Single());
            Assert.HasCount(2, listed);
        }

        [TestMethod]
        public void UpdateProcessToCaptureList_NewGameEntry_DecidesAfterTheChange()
        {
            // "Known game" is cached per process name between list updates.
            var sut = CreateDurationSut();
            _mockCaptureService.AddProcess("game", 4242);
            int? lastProcessId = null;
            _processIdStream.Subscribe(id => lastProcessId = id);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            Assert.AreEqual(0, lastProcessId, "Nothing tells the processes apart yet.");

            _processList.AddEntry("game", "Some Game");
            InvokePrivate(sut, "UpdateProcessToCaptureList");

            Assert.AreEqual(4242, lastProcessId);
        }

        [TestMethod]
        public void CaptureRequest_WithoutADecision_ReturnsNoTarget()
        {
            var sut = CreateDurationSut();
            _mockCaptureService.AddProcess("second.exe", 4242);
            InvokePrivate(sut, "UpdateProcessToCaptureList");

            var target = ((string, int))typeof(CaptureViewModel)
                .GetMethod("GetCaptureRequestTarget", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(sut, null);

            Assert.IsNull(target.Item1);
        }

        [TestMethod]
        public void SelectedNumberOfRuns_SetToOne_DisablesAggregationAndUpdatesOverlay()
        {
            var sut = CreateSut();
            sut.UseAggregation = true;

            sut.SelectedNumberOfRuns = 1;

            Assert.IsFalse(sut.UseAggregation);
            _overlayServiceMock.Verify(x => x.UpdateNumberOfRuns(1), Times.Once);

            DisposeHeartbeat(sut);
        }

        [TestMethod]
        public void UseRunHistory_SetFalse_DisablesAggregationAndEnablesRunHistoryEntry()
        {
            var sut = CreateSut();
            sut.UseAggregation = true;

            sut.UseRunHistory = false;

            Assert.IsFalse(sut.UseAggregation);
            Assert.IsTrue(_runHistoryOverlayEntryMock.Object.ShowOnOverlayIsEnabled);
            _rtssServiceMock.Verify(x => x.SetShowRunHistory(false), Times.AtLeastOnce);

            DisposeHeartbeat(sut);
        }

        [TestMethod]
        public void SelectedRelatedMetric_Set_UpdatesConfigAndResetsHistory()
        {
            var sut = CreateSut();

            sut.SelectedRelatedMetric = "Third";

            Assert.AreEqual("Third", _appConfigurationMock.Object.RelatedMetricOverlay);
            _overlayServiceMock.Verify(x => x.ResetHistory(), Times.Once);

            DisposeHeartbeat(sut);
        }

        [TestMethod]
        public void CaptureDuration_AutoDetectionLoadsSavedTimeWithoutChangingGlobalTime()
        {
            var sut = CreateDurationSut();
            InvokePrivate(sut, "UpdateProcessToCaptureList");

            Assert.AreEqual("30", sut.CaptureTimeString);
            Assert.AreEqual("This game", sut.CaptureTimeScopeLabel);
            Assert.IsTrue(sut.HasGameCaptureTime);
            Assert.AreEqual(60d, _appConfigurationMock.Object.CaptureTime);
            StringAssert.Contains(sut.CaptureTimeScopeToolTip, VkcubeProcess);
        }

        [TestMethod]
        public void CaptureDuration_SwitchingToUnknownGameFallsBackToGlobalTime()
        {
            var sut = CreateDurationSut();
            _mockCaptureService.AddProcess("second.exe", 4242);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            sut.SelectedProcessToCapture = VkcubeProcess;
            Assert.AreEqual("30", sut.CaptureTimeString);

            sut.SelectedProcessToCapture = "second.exe";
            Assert.AreEqual("60", sut.CaptureTimeString);
            Assert.AreEqual("Global", sut.CaptureTimeScopeLabel);

            sut.SelectedProcessToCapture = VkcubeProcess;
            Assert.AreEqual("30", sut.CaptureTimeString);
            Assert.AreEqual(60d, _appConfigurationMock.Object.CaptureTime);
        }

        [TestMethod]
        public async Task CaptureDuration_RememberEditAndReloadPersistsOnlySelectedGame()
        {
            var sut = CreateDurationSut();
            _mockCaptureService.AddProcess("second.exe", 4242);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            sut.SelectedProcessToCapture = "second.exe";
            sut.RememberGameCaptureTimeCommand.Execute(null);

            Assert.AreEqual(60d, _processList.FindProcessByName("second").LastCaptureTime);
            sut.CaptureTimeString = "120";
            Assert.AreEqual(60d, _processList.FindProcessByName("second").LastCaptureTime);
            Assert.IsTrue(sut.CommitCaptureTime());

            // Wait for queued saves, then read the persisted file as a new session would.
            await _processList.Save();
            _processList.ReadFromFile();
            sut.SelectedProcessToCapture = VkcubeProcess;
            Assert.AreEqual("30", sut.CaptureTimeString);
            sut.SelectedProcessToCapture = "second.exe";
            Assert.AreEqual("120", sut.CaptureTimeString);
            Assert.AreEqual(60d, _appConfigurationMock.Object.CaptureTime);
            Assert.AreEqual(1, _processList.Processes.Count(process => process.Name == "second"));
        }

        [TestMethod]
        public async Task CaptureDuration_UseGlobalClearsOnlyCurrentGameAndPersistsReset()
        {
            var sut = CreateDurationSut();
            _processList.AddEntry("second.exe", "Second game", false, 45d);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            sut.UseGlobalCaptureTimeCommand.Execute(null);
            await _processList.Save();
            _processList.ReadFromFile();

            Assert.IsNull(_processList.FindProcessByName(VkcubeProcess).LastCaptureTime);
            Assert.AreEqual(45d, _processList.FindProcessByName("second.exe").LastCaptureTime);
            Assert.AreEqual("Second game", _processList.FindProcessByName("second.exe").DisplayName);
            Assert.IsTrue(sut.UseGlobalCaptureTime);
            Assert.AreEqual("60", sut.CaptureTimeString);
        }

        [TestMethod]
        public void CaptureDuration_GlobalEditIsSavedOnCommitAndPreservesGameTimes()
        {
            var sut = CreateDurationSut();
            sut.CaptureTimeString = "90";
            Assert.AreEqual(60d, _appConfigurationMock.Object.CaptureTime);

            Assert.IsTrue(sut.CommitCaptureTime());
            Assert.AreEqual(90d, _appConfigurationMock.Object.CaptureTime);
            Assert.AreEqual(30d, _processList.FindProcessByName(VkcubeProcess).LastCaptureTime);
        }

        [TestMethod]
        public void CaptureDuration_NoUniqueTargetDisablesRememberAndUsesGlobalTime()
        {
            var sut = CreateDurationSut();
            Assert.IsFalse(sut.RememberGameCaptureTimeCommand.CanExecute(null));

            // Listed together from the start, so no previous target decides.
            _mockCaptureService.AddProcess("second.exe", 4242);
            InvokePrivate(sut, "UpdateProcessToCaptureList");

            Assert.IsFalse(sut.RememberGameCaptureTimeCommand.CanExecute(null));
            sut.RememberGameCaptureTimeCommand.Execute(null);
            Assert.AreEqual("Global", sut.CaptureTimeScopeLabel);
            Assert.AreEqual("60", sut.CaptureTimeString);
        }

        [TestMethod]
        [DataRow("en-US", "120.5", 120.5d)]
        [DataRow("de-DE", "120.5", 120.5d)]
        [DataRow("de-DE", "120,5", 120.5d)]
        [DataRow("en-US", "0", 0d)]
        public void CaptureDuration_DecimalsAndUnlimitedAreSavedIndependentlyOfCulture(string culture, string input, double expected)
        {
            var previousCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                var sut = CreateDurationSut();
                InvokePrivate(sut, "UpdateProcessToCaptureList");
                sut.CaptureTimeString = input;

                Assert.IsTrue(sut.CommitCaptureTime());
                Assert.AreEqual(expected, _processList.FindProcessByName(VkcubeProcess).LastCaptureTime);
                Assert.IsTrue(sut.HasGameCaptureTime);
                Assert.AreEqual(60d, _appConfigurationMock.Object.CaptureTime);
                sut.RestoreCaptureTime();
                Assert.AreEqual(expected.ToString(CultureInfo.InvariantCulture), sut.CaptureTimeString);
            }
            finally
            {
                CultureInfo.CurrentCulture = previousCulture;
            }
        }

        [TestMethod]
        [DataRow("")]
        [DataRow(".")]
        [DataRow("-1")]
        [DataRow("NaN")]
        [DataRow("Infinity")]
        [DataRow("1e309")]
        [DataRow("1,2.3")]
        [DataRow("invalid")]
        public void CaptureDuration_InvalidInputDoesNotReplaceSavedDuration(string input)
        {
            var sut = CreateDurationSut();
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            sut.CaptureTimeString = input;

            Assert.IsFalse(sut.CommitCaptureTime());
            Assert.AreEqual(30d, _processList.FindProcessByName(VkcubeProcess).LastCaptureTime);
            Assert.AreEqual(60d, _appConfigurationMock.Object.CaptureTime);
            sut.RestoreCaptureTime();
            Assert.AreEqual("30", sut.CaptureTimeString);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void CaptureDuration_ProcessRefreshKeepsPendingEditAndScope(bool newProcessDetected)
        {
            var sut = CreateDurationSut();
            _mockCaptureService.AddProcess("second.exe", 4242);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            sut.SelectedProcessToCapture = VkcubeProcess;
            sut.CaptureTimeString = "123.";
            if (newProcessDetected)
                _mockCaptureService.AddProcess("third.exe", 5678);
            // Simulate the ListView clearing its selection during ItemsSource changes.
            sut.ProcessesToCapture.CollectionChanged += (_, args) =>
            {
                if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                    sut.SelectedProcessToCapture = null;
            };

            InvokePrivate(sut, "UpdateProcessToCaptureList");

            Assert.AreEqual("123.", sut.CaptureTimeString);
            Assert.AreEqual(VkcubeProcess, sut.SelectedProcessToCapture);
            Assert.IsTrue(sut.HasGameCaptureTime);
            Assert.AreEqual(30d, _processList.FindProcessByName(VkcubeProcess).LastCaptureTime);
            Assert.AreEqual(60d, _appConfigurationMock.Object.CaptureTime);
        }

        [TestMethod]
        public void CaptureDuration_ProcessSwitchCommitsEditForPreviousGame()
        {
            var sut = CreateDurationSut();
            _mockCaptureService.AddProcess("second.exe", 4242);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            sut.SelectedProcessToCapture = VkcubeProcess;
            sut.CaptureTimeString = "120";
            sut.SelectedProcessToCapture = "second.exe";

            Assert.AreEqual(120d, _processList.FindProcessByName(VkcubeProcess).LastCaptureTime);
            Assert.AreEqual("60", sut.CaptureTimeString);
            Assert.IsNull(_processList.FindProcessByName("second.exe"));
        }

        [TestMethod]
        public void CaptureDuration_DisabledControlsCannotChangeSavedSettings()
        {
            var sut = CreateDurationSut();
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            sut.AreButtonsActive = false;
            sut.CaptureTimeString = "120";

            Assert.IsFalse(sut.RememberGameCaptureTimeCommand.CanExecute(null));
            Assert.IsFalse(sut.UseGlobalCaptureTimeCommand.CanExecute(null));
            Assert.IsFalse(sut.CommitCaptureTime());
            sut.UseGlobalCaptureTimeCommand.Execute(null);
            sut.RememberGameCaptureTimeCommand.Execute(null);
            Assert.AreEqual(30d, _processList.FindProcessByName(VkcubeProcess).LastCaptureTime);
            Assert.AreEqual(60d, _appConfigurationMock.Object.CaptureTime);
        }

        [TestMethod]
        [DataRow(ECaptureStatus.StartedDelay, false)]
        [DataRow(ECaptureStatus.StartedTimer, false)]
        [DataRow(ECaptureStatus.Processing, false)]
        [DataRow(ECaptureStatus.Stopped, true)]
        public void CaptureDuration_CaptureLifecycleDisablesSettingsUntilStopped(ECaptureStatus status, bool enabled)
        {
            var sut = CreateDurationSut();
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            var statusStream = (ISubject<CaptureStatus>)typeof(CaptureManager)
                .GetField("_captureStatusChange", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(_captureManager);
            statusStream.OnNext(new CaptureStatus { Status = status });

            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);

            Assert.AreEqual(enabled, sut.AreButtonsActive);
            Assert.AreEqual(enabled, sut.RememberGameCaptureTimeCommand.CanExecute(null));
            Assert.AreEqual(enabled, sut.UseGlobalCaptureTimeCommand.CanExecute(null));
        }

        private CaptureViewModel CreateDurationSut()
        {
            var sut = CreateSut();
            DisposeHeartbeat(sut);
            return sut;
        }

        // The page said "vkcube.exe" ready to capture, as a game stays in the list while its frames stay away.
        [TestMethod]
        public void AnOrphanedSession_IsNamedInsteadOfTheGame_UntilItIsEnded()
        {
            var sut = CreateSut();
            DisposeHeartbeat(sut);
            InvokePrivate(sut, "UpdateProcessToCaptureList");
            Assert.IsFalse(sut.IsFrameDeliveryBlocked);

            _isSessionOrphaned = true;
            UpdateAfterChecks(sut, 3);

            Assert.IsTrue(sut.IsFrameDeliveryBlocked);
            StringAssert.Contains(sut.CaptureStateInfo, "Energy Server Service queencreek");
            _logEntryManagerMock.Verify(log => log.AddLogEntry(CaptureViewModel.FramesBlockedLogText, ELogMessageType.Error, true), Times.Once);

            _frameDeliveryMonitor.EndBlockingSession();
            UpdateAfterChecks(sut, 1);

            Assert.IsFalse(sut.IsFrameDeliveryBlocked);
            Assert.DoesNotContain("queencreek", sut.CaptureStateInfo);
        }

        // The capture waited for a first frame that never came and wrote no file.
        [TestMethod]
        public void ACapture_DoesNotStartWhileNoFramesArrive()
        {
            var sut = CreateSut();
            DisposeHeartbeat(sut);
            _isSessionOrphaned = true;
            UpdateAfterChecks(sut, 3);

            InvokePrivate(sut, "SetCaptureMode");

            _logEntryManagerMock.Verify(log => log.AddLogEntry("Capture triggered, but " + CaptureViewModel.FramesBlockedLogText, ELogMessageType.Error, true), Times.Once);
            Assert.IsFalse(_captureManager.IsCapturing);
            Assert.IsFalse(_captureManager.LockCaptureService);
        }

        private void UpdateAfterChecks(CaptureViewModel sut, int checks)
        {
            for (int i = 0; i < checks; i++)
            {
                _frameDeliveryClock.AdvanceBy(FrameDeliveryMonitor.CheckInterval);
                InvokePrivate(sut, "UpdateFrameDelivery");
                InvokePrivate(sut, "UpdateProcessToCaptureList");
            }
        }

        // Without a selection a click on them did nothing.
        [TestMethod]
        public void IgnoreListButtons_NeedASelection()
        {
            var sut = CreateSut();
            sut.SelectedProcessToCapture = null;
            sut.SelectedProcessToIgnore = null;
            Assert.IsFalse(sut.AddToIgonreListCommand.CanExecute(null));
            Assert.IsFalse(sut.AddToProcessListCommand.CanExecute(null));

            int changes = 0;
            sut.AddToIgonreListCommand.CanExecuteChanged += (_, _) => changes++;
            sut.AddToProcessListCommand.CanExecuteChanged += (_, _) => changes++;
            sut.SelectedProcessToCapture = "Game";
            sut.SelectedProcessToIgnore = "Launcher";

            Assert.IsTrue(sut.AddToIgonreListCommand.CanExecute(null));
            Assert.IsTrue(sut.AddToProcessListCommand.CanExecute(null));
            Assert.IsGreaterThanOrEqualTo(2, changes);
        }

        private CaptureViewModel CreateSut()
        {
            var vm = new CaptureViewModel(
                _appConfigurationMock.Object,
                _eventAggregator,
                _mockRecordManager,
                _overlayServiceMock.Object,
                _overlayEntryProviderMock.Object,
                _mockSensorService,
                _onlineMetricServiceMock.Object,
                _statisticProviderMock.Object,
                _captureVmLoggerMock.Object,
                _processList,
                _soundManager,
                _captureManager,
                _sensorConfigMock.Object,
                _rtssServiceMock.Object,
                _logEntryManagerMock.Object,
                _frameDeliveryMonitor);

            // Neither the test runner's foreground window nor a real process behind a test PID
            // may take part in the automatic target selection.
            vm.ForegroundTracker = new ForegroundProcessTracker(() => 0, onForegroundChanged =>
            {
                _foregroundHook = onForegroundChanged;
                return Disposable.Create(() => _foregroundHook = null);
            }, () => 0);
            vm.ImagePathProvider = _ => null;

            return vm;
        }

        private void SetupAppConfiguration()
        {
            _appConfigurationMock.SetupAllProperties();
            _appConfigurationMock.Object.CaptureHotKey = "F11";
            _appConfigurationMock.Object.OverlayHotKey = "Alt+O";
            _appConfigurationMock.Object.OverlayConfigHotKey = "Alt+C";
            _appConfigurationMock.Object.OverlayPositionHotkey = "Alt+P";
            _appConfigurationMock.Object.ResetHistoryHotkey = "F10";
            _appConfigurationMock.Object.ThreadAffinityHotkey = "Control+A";
            _appConfigurationMock.Object.ResetMetricsHotkey = "Alt+M";
            _appConfigurationMock.Object.HotkeySoundMode = "None";
            _appConfigurationMock.Object.CaptureTime = 60d;
            _appConfigurationMock.Object.CaptureDelay = 0d;
            _appConfigurationMock.Object.UseGlobalCaptureTime = true;
            _appConfigurationMock.Object.RunHistorySecondMetric = EMetric.P1.ToString();
            _appConfigurationMock.Object.RunHistoryThirdMetric = EMetric.Average.ToString();
            _appConfigurationMock.Object.UseRunHistory = true;
            _appConfigurationMock.Object.UseAggregation = true;
            _appConfigurationMock.Object.SelectedHistoryRuns = 3;
            _appConfigurationMock.Object.OutlierPercentageOverlay = 2;
            _appConfigurationMock.Object.OutlierHandling = EOutlierHandling.Ignore.ToString();
            _appConfigurationMock.Object.RelatedMetricOverlay = "Average";
            _appConfigurationMock.Object.CaptureFileMode = "Json";
            _appConfigurationMock.Object.ShareProcessListEntries = false;
            _appConfigurationMock.Object.AutoUpdateProcessList = false;
        }

        private void SetupServices()
        {
            _overlayServiceMock.Setup(x => x.IsOverlayActiveStream).Returns(new Subject<bool>());
            _overlayServiceMock.Setup(x => x.OnDictionaryUpdated).Returns(new Subject<IOverlayEntry[]>());
            _overlayServiceMock.SetupProperty(x => x.SecondMetric);
            _overlayServiceMock.SetupProperty(x => x.ThirdMetric);
            _overlayServiceMock.Setup(x => x.SetCaptureServiceStatus(It.IsAny<string>()));
            _overlayServiceMock.Setup(x => x.UpdateNumberOfRuns(It.IsAny<int>()));
            _overlayServiceMock.Setup(x => x.ResetHistory());

            _rtssServiceMock.Setup(x => x.ProcessIdStream).Returns(_processIdStream);
            _rtssServiceMock.Setup(x => x.ProcessCountStream).Returns(_processCountStream);
            _rtssServiceMock.Setup(x => x.GetFrameTimesInterval(It.IsAny<int>(), It.IsAny<int>()))
                .Returns(new[] { 16.67f, 16.67f, 16.67f });

            _logEntryManagerMock.SetupProperty(x => x.ShowBasicInfo, true);
            _logEntryManagerMock.SetupProperty(x => x.ShowAdvancedInfo, true);
            _logEntryManagerMock.SetupProperty(x => x.ShowErrors, true);
            _logEntryManagerMock.Setup(x => x.LogEntryOutput).Returns(new ObservableCollection<ILogEntry>());

            _sensorConfigMock.SetupProperty(x => x.IsCapturing, false);

            _runHistoryOverlayEntryMock.SetupProperty(x => x.ShowOnOverlayIsEnabled, false);
            _overlayEntryProviderMock.Setup(x => x.GetOverlayEntry("RunHistory")).Returns(_runHistoryOverlayEntryMock.Object);
        }

        private ProcessList CreateProcessListForTests()
        {
            string tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"{Guid.NewGuid():N}-processes.json");
            var constructor = typeof(ProcessList).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null,
                types: new[] { typeof(string), typeof(IAppConfiguration), typeof(ILogger<ProcessList>) },
                modifiers: null);

            return (ProcessList)constructor.Invoke(new object[]
            {
                tempFile,
                _appConfigurationMock.Object,
                _processListLoggerMock.Object
            });
        }

        private void SetActivity(string name, int processId, double gpuBusyShare)
            => _mockCaptureService.ProcessActivity.Add(new CaptureProcessActivity(name, processId,
                idleSeconds: 0, presentsPerSecond: 60, gpuBusyShare, "Composed: Flip", hasGeneratedFrames: false));

        private static void InvokePrivate(object instance, string methodName)
        {
            var method = instance.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(method, $"Private method '{methodName}' was not found.");
            method.Invoke(instance, null);
        }

        private static void DisposeHeartbeat(CaptureViewModel viewModel)
        {
            var field = typeof(CaptureViewModel).GetField("_disposableHeartBeat", BindingFlags.Instance | BindingFlags.NonPublic);
            var disposable = field?.GetValue(viewModel) as IDisposable;
            disposable?.Dispose();
        }
    }
}
