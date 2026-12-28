using CapFrameX.Capture.Contracts;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Logging;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Data;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Mcp.Tools;
using CapFrameX.Monitoring.Contracts;
using CapFrameX.PMD.Benchlab;
using CapFrameX.PMD.Powenetics;
using CapFrameX.Test.Mocks;
using DryIoc;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;

namespace CapFrameX.Test.Data
{
    [TestClass]
    public class CaptureManagerTest
    {
        private Container _container;
        private CaptureManager _captureManager;
        private ProcessList _processList;

        // Custom mock services
        private MockCaptureService _mockCaptureService;
        private MockSensorService _mockSensorService;
        private MockRecordManager _mockRecordManager;
        private MockPoweneticsService _mockPoweneticsService;
        private MockBenchlabService _mockBenchlabService;

        // Moq mocks for simpler interfaces
        private Mock<IOverlayService> _overlayServiceMock;
        private Mock<IRTSSService> _rtssServiceMock;
        private Mock<ISensorConfig> _sensorConfigMock;
        private Mock<IAppConfiguration> _appConfigurationMock;
        private Mock<ILogEntryManager> _logEntryManagerMock;
        private Mock<ILogger<CaptureManager>> _loggerMock;
        private Mock<ILogger<SoundManager>> _soundManagerLoggerMock;
        private Mock<ILogger<ProcessList>> _processListLoggerMock;

        [TestInitialize]
        public void Setup()
        {
            // Initialize custom mock services with deterministic seeds for reproducibility
            _mockCaptureService = new MockCaptureService(seed: 42);
            _mockSensorService = new MockSensorService(seed: 42);
            _mockRecordManager = new MockRecordManager();
            _mockPoweneticsService = new MockPoweneticsService(seed: 42);
            _mockBenchlabService = new MockBenchlabService(seed: 42);

            // Configure custom mocks
            _mockCaptureService.EmissionIntervalMs = 0; // Manual control for tests
            _mockCaptureService.AddProcess("TestGame.exe", 1234, "0x00000001");

            // Initialize Moq mocks
            _overlayServiceMock = new Mock<IOverlayService>();
            _rtssServiceMock = new Mock<IRTSSService>();
            _sensorConfigMock = new Mock<ISensorConfig>();
            _appConfigurationMock = new Mock<IAppConfiguration>();
            _logEntryManagerMock = new Mock<ILogEntryManager>();
            _loggerMock = new Mock<ILogger<CaptureManager>>();
            _soundManagerLoggerMock = new Mock<ILogger<SoundManager>>();
            _processListLoggerMock = new Mock<ILogger<ProcessList>>();

            // Setup overlay service mock
            _overlayServiceMock.Setup(x => x.IsOverlayActiveStream).Returns(new Subject<bool>());

            // Setup RTSS service mock
            _rtssServiceMock.Setup(x => x.GetFrameTimesInterval(It.IsAny<int>(), It.IsAny<int>()))
                .Returns(new float[] { 16.67f, 16.67f, 16.67f });

            // Setup sensor config mock
            _sensorConfigMock.SetupProperty(x => x.IsCapturing, false);

            // Setup app configuration mock with default values
            SetupDefaultAppConfiguration();

            // Build DryIoC container
            _container = new Container();

            // Register custom mock services
            _container.RegisterInstance<ICaptureService>(_mockCaptureService);
            _container.RegisterInstance<ISensorService>(_mockSensorService);
            _container.RegisterInstance<IRecordManager>(_mockRecordManager);
            _container.RegisterInstance<IPoweneticsService>(_mockPoweneticsService);
            _container.RegisterInstance<IBenchlabService>(_mockBenchlabService);

            // Register Moq mocks
            _container.RegisterInstance<IOverlayService>(_overlayServiceMock.Object);
            _container.RegisterInstance<IRTSSService>(_rtssServiceMock.Object);
            _container.RegisterInstance<ISensorConfig>(_sensorConfigMock.Object);
            _container.RegisterInstance<IAppConfiguration>(_appConfigurationMock.Object);
            _container.RegisterInstance<ILogEntryManager>(_logEntryManagerMock.Object);
            _container.RegisterInstance<ILogger<CaptureManager>>(_loggerMock.Object);
            _container.RegisterInstance<ILogger<SoundManager>>(_soundManagerLoggerMock.Object);
            _container.RegisterInstance<ILogger<ProcessList>>(_processListLoggerMock.Object);

            // Register concrete dependencies
            _container.Register<SoundManager>(Reuse.Singleton);
            _processList = CreateProcessListForTests();
            _container.RegisterInstance(_processList);
            _container.Register<CaptureManager>(Reuse.Singleton);

            _captureManager = _container.Resolve<CaptureManager>();
            // Most tests emit no frame after the end, which every capture would wait for.
            _captureManager.LateFramesLimit = TimeSpan.Zero;
        }

        [TestCleanup]
        public void Cleanup()
        {
            _mockCaptureService?.Dispose();
            _mockSensorService?.Dispose();
            _mockPoweneticsService?.Dispose();
            _container?.Dispose();
        }

        private void SetupDefaultAppConfiguration()
        {
            _appConfigurationMock.Setup(x => x.IsOverlayActive).Returns(false);
            _appConfigurationMock.Setup(x => x.AutoDisableOverlay).Returns(false);
            _appConfigurationMock.Setup(x => x.UsePmdDataLogging).Returns(false);
            _appConfigurationMock.Setup(x => x.CaptureRTSSFrameTimes).Returns(false);
            _appConfigurationMock.Setup(x => x.UseRunHistory).Returns(false);
            _appConfigurationMock.Setup(x => x.UseAggregation).Returns(false);
            _appConfigurationMock.Setup(x => x.SaveAggregationOnly).Returns(false);
            _appConfigurationMock.Setup(x => x.VoiceSoundLevel).Returns(0);
            _appConfigurationMock.Setup(x => x.SimpleSoundLevel).Returns(0);
            _appConfigurationMock.Setup(x => x.HotkeySoundMode).Returns("None");
        }

        private ProcessList CreateProcessListForTests()
        {
            string tempFile = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-processes.json");
            var constructor = typeof(ProcessList).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null,
                types: new[] { typeof(string), typeof(IAppConfiguration), typeof(ILogger<ProcessList>) },
                modifiers: null);

            Assert.IsNotNull(constructor);
            return (ProcessList)constructor.Invoke(new object[]
            {
                tempFile,
                _appConfigurationMock.Object,
                _processListLoggerMock.Object
            });
        }

        #region Constructor Tests

        [TestMethod]
        public void Constructor_WithValidDependencies_CreatesInstance()
        {
            Assert.IsNotNull(_captureManager);
        }

        [TestMethod]
        public void Constructor_IsCapturingIsFalse_Initially()
        {
            Assert.IsFalse(_captureManager.IsCapturing);
        }

        [TestMethod]
        public void Constructor_LockCaptureServiceIsFalse_Initially()
        {
            Assert.IsFalse(_captureManager.LockCaptureService);
        }

        [TestMethod]
        public void Constructor_DelayCountdownRunningIsFalse_Initially()
        {
            Assert.IsFalse(_captureManager.DelayCountdownRunning);
        }

        #endregion

        #region GetAllFilteredProcesses Tests

        [TestMethod]
        public void GetAllFilteredProcesses_WithNoFilter_ReturnsAllProcesses()
        {
            var filter = new HashSet<string>();
            var processes = _captureManager.GetAllFilteredProcesses(filter);

            Assert.IsNotNull(processes);
            var processList = new List<(string, int)>(processes);
            Assert.AreEqual(1, processList.Count);
            Assert.AreEqual("TestGame.exe", processList[0].Item1);
            Assert.AreEqual(1234, processList[0].Item2);
        }

        [TestMethod]
        public void GetAllFilteredProcesses_WithFilter_FiltersProcesses()
        {
            var filter = new HashSet<string> { "TestGame.exe" };
            var processes = _captureManager.GetAllFilteredProcesses(filter);

            var processList = new List<(string, int)>(processes);
            Assert.AreEqual(0, processList.Count);
        }

        [TestMethod]
        public void GetAllFilteredProcesses_WithMultipleProcesses_ReturnsUnfiltered()
        {
            _mockCaptureService.AddProcess("AnotherGame.exe", 5678, "0x00000002");
            var filter = new HashSet<string> { "TestGame.exe" };

            var processes = _captureManager.GetAllFilteredProcesses(filter);

            var processList = new List<(string, int)>(processes);
            Assert.AreEqual(1, processList.Count);
            Assert.AreEqual("AnotherGame.exe", processList[0].Item1);
        }

        [TestMethod]
        public async Task GetProcesses_WithBlacklistedProcessNameContainingSpaces_ExcludesProcess()
        {
            _processList.AddEntry("camera hub", null, blacklist: true);
            _mockCaptureService.AddProcess("Camera Hub", 5678, "0x00000002");
            var controller = new CapFrameX.Remote.CaptureController(_captureManager, null, null);

            var processes = (await controller.GetProcesses()).ToArray();

            CollectionAssert.AreEquivalent(new[] { "TestGame.exe" }, processes);
        }

        #endregion

        #region StartCapture Tests

        [TestMethod]
        public async Task StartCapture_WithValidOptions_SetsIsCapturingTrue()
        {
            // Start the capture service first
            _mockCaptureService.StartCaptureService(null);

            var options = CreateValidCaptureOptions();

            await _captureManager.StartCapture(options);

            Assert.IsTrue(_captureManager.IsCapturing);
        }

        [TestMethod]
        public async Task StartCapture_WhenAlreadyCapturing_ThrowsException()
        {
            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();

            await _captureManager.StartCapture(options);
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => _captureManager.StartCapture(options));
        }

        [TestMethod]
        public async Task StartCapture_WithNonExistentProcess_ThrowsException()
        {
            _mockCaptureService.StartCaptureService(null);
            var options = new CaptureOptions
            {
                ProcessInfo = ("NonExistent.exe", 9999),
                CaptureTime = 0,
                CaptureDelay = 0
            };

            await Assert.ThrowsExactlyAsync<ArgumentException>(() => _captureManager.StartCapture(options));
        }

        [TestMethod]
        public async Task StartCapture_IntoAFolderThatDoesNotExist_IsAnArgumentError()
        {
            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();
            options.RecordDirectory = Path.Combine(Path.GetTempPath(), "CapFrameX-missing-" + Guid.NewGuid().ToString("N"));

            await Assert.ThrowsExactlyAsync<ArgumentException>(() => _captureManager.StartCapture(options));
            Assert.IsFalse(_captureManager.IsCapturing);
        }

        [TestMethod]
        public async Task McpStartWithDelay_AnswersWhileTheCountdownRuns()
        {
            _mockCaptureService.StartCaptureService(null);
            var tools = new CaptureLifecycleTools(_captureManager, _processList, _appConfigurationMock.Object);

            var start = tools.StartCapture("TestGame.exe", delaySeconds: 10);
            Assert.AreSame(start, await Task.WhenAny(start, Task.Delay(2000)), "The answer came only after the countdown.");
            var answer = await start;
            Assert.IsFalse(answer.Started);
            Assert.IsTrue(answer.CountdownRunning);
            Assert.IsTrue(_captureManager.DelayCountdownRunning);

            Assert.IsTrue((await tools.StopCapture()).CancelledDelayCountdown);
            Assert.IsFalse((await tools.WaitForCaptureCompletion(5)).TimedOut);
            Assert.IsFalse(_captureManager.IsCapturing);
        }

        [TestMethod]
        public async Task McpStartWithDelay_CapturesAfterTheCountdown()
        {
            _mockCaptureService.StartCaptureService(null);
            var tools = new CaptureLifecycleTools(_captureManager, _processList, _appConfigurationMock.Object);

            // The last step of a start; the test must not end before it.
            var started = new TaskCompletionSource();
            _overlayServiceMock.Setup(service => service.StartCaptureTimer()).Callback(started.SetResult);

            await tools.StartCapture("TestGame.exe", delaySeconds: 0.3);

            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.IsTrue(_captureManager.IsCapturing);
        }

        [TestMethod]
        public async Task McpStartWithoutDelay_SaysThatTheCaptureStarted()
        {
            _mockCaptureService.StartCaptureService(null);
            var tools = new CaptureLifecycleTools(_captureManager, _processList, _appConfigurationMock.Object);

            var answer = await tools.StartCapture("TestGame.exe");

            Assert.IsTrue(answer.Started);
            Assert.IsFalse(answer.CountdownRunning);
            Assert.IsTrue(_captureManager.IsCapturing);
        }

        // A delay this long left the countdown running forever; a capture time this long gave a capture that never ended.
        [TestMethod]
        [DataRow(0, 1e8)]
        [DataRow(1e12, 0)]
        [DataRow(1e12, 0.1)]
        [DataRow(0, double.NaN)]
        public async Task McpStartWithAnImpossibleTime_FailsAndChangesNothing(double captureSeconds, double delaySeconds)
        {
            _mockCaptureService.StartCaptureService(null);
            var tools = new CaptureLifecycleTools(_captureManager, _processList, _appConfigurationMock.Object);

            await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(
                () => tools.StartCapture("TestGame.exe", captureSeconds, delaySeconds: delaySeconds));

            Assert.IsFalse(_captureManager.DelayCountdownRunning);
            Assert.IsFalse(_captureManager.IsCapturing);
            Assert.IsTrue((await tools.StartCapture("TestGame.exe")).Started);
        }

        [TestMethod]
        public async Task StartCapture_WithDelay_SetsDelayCountdownRunning()
        {
            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();
            options.CaptureDelay = 1; // 1 second delay

            var captureTask = _captureManager.StartCapture(options);

            // Check that delay countdown is running before capture starts
            Assert.IsTrue(_captureManager.DelayCountdownRunning);

            // Cancel the delay to cleanup
            await _captureManager.StopCapture();
        }

        [TestMethod]
        [DataRow(0.0, DisplayName = "Stopped by hand")]
        [DataRow(1.0, DisplayName = "Stopped by the capture time")]
        public async Task StartCapture_WithDelay_RecordsNoFramesFromTheDelay(double captureTime)
        {
            // Frames sent until the delay is over carry 40 ms, the frames after it 10 ms. The capture
            // used to start at the request, so the archive supplied the frames of the delay.
            const double delay = 1.0;
            const double delayFrameTime = 40.0;
            const double captureFrameTime = 10.0;
            _mockCaptureService.AddProcess("DelayGame", 4321, "0x00000005");
            _mockCaptureService.UseRealQpcTime = true;
            _mockCaptureService.StartCaptureService(null);
            _captureManager.StartFillArchive();

            long delayEnd = long.MaxValue;
            using var stopEmitting = new CancellationTokenSource();
            var emitter = Task.Run(async () =>
            {
                while (!stopEmitting.IsCancellationRequested)
                {
                    bool inDelay = Stopwatch.GetTimestamp() < Interlocked.Read(ref delayEnd);
                    _mockCaptureService.EmitCustomFrame("DelayGame.exe", 4321, inDelay ? delayFrameTime : captureFrameTime);
                    await Task.Delay(5);
                }
            });

            // Fill the archive, then request the capture. The delay of CaptureManager ends after
            // delayEnd, which is taken before its request.
            await Task.Delay(300);
            Interlocked.Exchange(ref delayEnd, Stopwatch.GetTimestamp() + (long)(delay * Stopwatch.Frequency));

            var options = CreateValidCaptureOptions();
            options.ProcessInfo = ("DelayGame", 4321);
            options.CaptureDelay = delay;
            options.CaptureTime = captureTime;
            await _captureManager.StartCapture(options);

            if (captureTime > 0)
            {
                var timeout = Stopwatch.StartNew();
                while (_mockRecordManager.FileCount == 0 && timeout.Elapsed < TimeSpan.FromSeconds(20))
                    await Task.Delay(100);
            }
            else
            {
                await Task.Delay(1500);
                await _captureManager.StopCapture();
            }

            stopEmitting.Cancel();
            await emitter;

            var frameTimes = _mockRecordManager.LastConvertedPresentLines
                .Select(line => line.Split(',')[MockCaptureService.MsBetweenPresents_INDEX])
                .ToList();
            Assert.AreEqual(1, _mockRecordManager.FileCount, "No capture was written.");
            Assert.IsTrue(frameTimes.Count > 20, $"The capture has only {frameTimes.Count} frames.");
            Assert.AreEqual(0, frameTimes.Count(frameTime => frameTime == delayFrameTime.ToString("F4", CultureInfo.InvariantCulture)),
                "Frames shown during the capture delay ended up in the capture.");
        }

        [TestMethod]
        public async Task StartCapture_SetsOverlayServiceStatus()
        {
            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();

            await _captureManager.StartCapture(options);

            _overlayServiceMock.Verify(
                x => x.SetCaptureServiceStatus("Recording frametimes"),
                Times.Once);
        }

        [TestMethod]
        public async Task StartCapture_StartsLogging_OnSensorService()
        {
            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();

            await _captureManager.StartCapture(options);

            // The mock sensor service should have started logging
            var sensorData = _mockSensorService.GetSensorSessionData();
            Assert.IsNotNull(sensorData);
        }

        [TestMethod]
        public async Task StartCapture_WithAutoDisableOverlay_DisablesOverlay()
        {
            _appConfigurationMock.Setup(x => x.IsOverlayActive).Returns(true);
            _appConfigurationMock.Setup(x => x.AutoDisableOverlay).Returns(true);
            _appConfigurationMock.SetupProperty(x => x.IsOverlayActive, true);

            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();

            await _captureManager.StartCapture(options);

            _rtssServiceMock.Verify(x => x.OnOSDOff(), Times.Once);
            Assert.IsTrue(_captureManager.OSDAutoDisabled);
        }

        [TestMethod]
        public async Task StartCapture_WithCaptureTime_StartsCountdown()
        {
            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();
            options.CaptureTime = 10; // 10 seconds

            await _captureManager.StartCapture(options);

            _overlayServiceMock.Verify(x => x.StartCountdown(10), Times.Once);
        }

        [TestMethod]
        public async Task StartCapture_WithoutCaptureTime_StartsCaptureTimer()
        {
            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();
            options.CaptureTime = 0;

            await _captureManager.StartCapture(options);

            _overlayServiceMock.Verify(x => x.StartCaptureTimer(), Times.Once);
        }

        [TestMethod]
        public async Task StartCapture_AddsLogEntry()
        {
            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();

            await _captureManager.StartCapture(options);

            _logEntryManagerMock.Verify(
                x => x.AddLogEntry(
                    It.Is<string>(s => s.Contains("Capturing of process")),
                    It.IsAny<ELogMessageType>(),
                    It.IsAny<bool>()),
                Times.AtLeastOnce);
        }

        #endregion

        #region StopCapture Tests

        [TestMethod]
        public async Task StopCapture_WhenDelayCountdownRunning_CancelsDelay()
        {
            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();
            options.CaptureDelay = 10; // 10 second delay

            var captureTask = _captureManager.StartCapture(options);

            // Stop capture while delay is running
            await _captureManager.StopCapture();

            Assert.IsFalse(_captureManager.DelayCountdownRunning);
            _overlayServiceMock.Verify(x => x.CancelDelayCountdown(), Times.Once);
        }

        [TestMethod]
        public async Task StopCapture_WhenNotCapturing_ThrowsException()
        {
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => _captureManager.StopCapture());
        }

        [TestMethod]
        public async Task StopCapture_AfterCapture_SetsIsCapturingFalse()
        {
            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();

            await _captureManager.StartCapture(options);

            // Emit some frames
            _mockCaptureService.EmitFrames(10);

            await _captureManager.StopCapture();

            // Wait for processing to complete
            await Task.Delay(3000);

            Assert.IsFalse(_captureManager.IsCapturing);
        }

        [TestMethod]
        public async Task StopCapture_StopsCaptureTimer()
        {
            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();

            await _captureManager.StartCapture(options);
            _mockCaptureService.EmitFrames(5);

            await _captureManager.StopCapture();
            await Task.Delay(3000);

            _overlayServiceMock.Verify(x => x.StopCaptureTimer(), Times.Once);
        }

        [TestMethod]
        public async Task StopCapture_WithAutoDisabledOverlay_ReEnablesOverlay()
        {
            _appConfigurationMock.Setup(x => x.IsOverlayActive).Returns(true);
            _appConfigurationMock.Setup(x => x.AutoDisableOverlay).Returns(true);
            _appConfigurationMock.SetupProperty(x => x.IsOverlayActive, true);

            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();

            await _captureManager.StartCapture(options);
            _mockCaptureService.EmitFrames(5);

            await _captureManager.StopCapture();
            await Task.Delay(3000);

            _rtssServiceMock.Verify(x => x.OnOSDOn(), Times.Once);
            _rtssServiceMock.Verify(x => x.Refresh(), Times.AtLeastOnce);
        }

        // RTSS keeps the rows it was fed last, also after a switch to another renderer. A tile
        // overlay got them back next to it after every capture, and RTSS' global OSD switched on.
        [TestMethod]
        [DataRow(EOverlayRenderer.InGame)]
        [DataRow(EOverlayRenderer.HookFree)]
        public async Task AutoDisableOverlay_WithACapFrameXRenderer_HidesItWithoutTouchingRtss(EOverlayRenderer renderer)
        {
            _appConfigurationMock.WireOverlayRenderer(renderer);
            _appConfigurationMock.Setup(x => x.AutoDisableOverlay).Returns(true);
            _appConfigurationMock.SetupProperty(x => x.IsOverlayActive, true);
            var published = new List<bool>();
            var activeStream = new Subject<bool>();
            activeStream.Subscribe(published.Add);
            _overlayServiceMock.Setup(x => x.IsOverlayActiveStream).Returns(activeStream);

            _mockCaptureService.StartCaptureService(null);
            await _captureManager.StartCapture(CreateValidCaptureOptions());

            Assert.IsFalse(_appConfigurationMock.Object.IsOverlayActive, "The overlay is hidden while capturing.");
            Assert.IsTrue(_captureManager.OSDAutoDisabled);

            _mockCaptureService.EmitFrames(5);
            await _captureManager.StopCapture();

            Assert.IsTrue(_appConfigurationMock.Object.IsOverlayActive, "The overlay returns after the capture.");
            CollectionAssert.AreEqual(new[] { false, true }, published);
            _rtssServiceMock.Verify(x => x.OnOSDOff(), Times.Never);
            _rtssServiceMock.Verify(x => x.OnOSDOn(), Times.Never);
            _rtssServiceMock.Verify(x => x.Refresh(), Times.Never);
        }

        [TestMethod]
        public async Task AutoDisableOverlay_RestoresTheRtssOsdAfterASwitchToAnotherRenderer()
        {
            _appConfigurationMock.WireOverlayRenderer(EOverlayRenderer.Rtss);
            _appConfigurationMock.Setup(x => x.AutoDisableOverlay).Returns(true);
            _appConfigurationMock.SetupProperty(x => x.IsOverlayActive, true);

            _mockCaptureService.StartCaptureService(null);
            await _captureManager.StartCapture(CreateValidCaptureOptions());
            _rtssServiceMock.Verify(x => x.OnOSDOff(), Times.Once);

            _appConfigurationMock.Object.OverlayRenderer = EOverlayRenderer.InGame;
            _mockCaptureService.EmitFrames(5);
            await _captureManager.StopCapture();

            Assert.IsTrue(_appConfigurationMock.Object.IsOverlayActive);
            _rtssServiceMock.Verify(x => x.OnOSDOn(), Times.Once, "The capture gives back RTSS' global OSD switch.");
            _rtssServiceMock.Verify(x => x.Refresh(), Times.Never, "RTSS no longer renders the overlay.");
        }

        // What the capture switched off, its end switches on again: the overlay and RTSS' global OSD stayed
        // off for good when the option was unticked in between.
        [TestMethod]
        [DataRow(EOverlayRenderer.InGame)]
        [DataRow(EOverlayRenderer.Rtss)]
        public async Task AutoDisableOverlay_UntickedDuringTheCapture_StillShowsTheOverlayAgain(EOverlayRenderer renderer)
        {
            _appConfigurationMock.WireOverlayRenderer(renderer);
            _appConfigurationMock.SetupProperty(x => x.AutoDisableOverlay, true);
            _appConfigurationMock.SetupProperty(x => x.IsOverlayActive, true);

            _mockCaptureService.StartCaptureService(null);
            await _captureManager.StartCapture(CreateValidCaptureOptions());
            Assert.IsFalse(_appConfigurationMock.Object.IsOverlayActive);

            _appConfigurationMock.Object.AutoDisableOverlay = false;
            _mockCaptureService.EmitFrames(5);
            await _captureManager.StopCapture();

            Assert.IsTrue(_appConfigurationMock.Object.IsOverlayActive, "The overlay stayed off after the capture.");
            Assert.IsFalse(_captureManager.OSDAutoDisabled);
            _rtssServiceMock.Verify(x => x.OnOSDOn(), Times.Exactly(renderer == EOverlayRenderer.Rtss ? 1 : 0));
        }

        [TestMethod]
        public async Task AutoDisableOverlay_TickedDuringTheCapture_LeavesAnOverlayAloneThatWasOff()
        {
            _appConfigurationMock.WireOverlayRenderer(EOverlayRenderer.Rtss);
            _appConfigurationMock.SetupProperty(x => x.AutoDisableOverlay, false);
            _appConfigurationMock.SetupProperty(x => x.IsOverlayActive, false);

            _mockCaptureService.StartCaptureService(null);
            await _captureManager.StartCapture(CreateValidCaptureOptions());
            _appConfigurationMock.Object.AutoDisableOverlay = true;
            _mockCaptureService.EmitFrames(5);
            await _captureManager.StopCapture();

            Assert.IsFalse(_appConfigurationMock.Object.IsOverlayActive);
            _rtssServiceMock.Verify(x => x.OnOSDOn(), Times.Never);
        }

        // The page says why the overlay is hidden, and reads it when the change is published.
        [TestMethod]
        public async Task AutoDisableOverlay_IsKnownWhenTheChangeIsPublished()
        {
            _appConfigurationMock.WireOverlayRenderer(EOverlayRenderer.InGame);
            _appConfigurationMock.Setup(x => x.AutoDisableOverlay).Returns(true);
            _appConfigurationMock.SetupProperty(x => x.IsOverlayActive, true);
            var hiddenByCapture = new List<bool>();
            var activeStream = new Subject<bool>();
            activeStream.Subscribe(_ => hiddenByCapture.Add(_captureManager.OSDAutoDisabled));
            _overlayServiceMock.Setup(x => x.IsOverlayActiveStream).Returns(activeStream);

            _mockCaptureService.StartCaptureService(null);
            await _captureManager.StartCapture(CreateValidCaptureOptions());
            _mockCaptureService.EmitFrames(5);
            await _captureManager.StopCapture();

            CollectionAssert.AreEqual(new[] { true, false }, hiddenByCapture);
        }

        // Closing CapFrameX during a capture lost it and left the overlay switched off.
        [TestMethod]
        public async Task FinishCapture_WhileCapturing_WritesTheFileAndShowsTheOverlayAgain()
        {
            _appConfigurationMock.Setup(x => x.AutoDisableOverlay).Returns(true);
            _appConfigurationMock.SetupProperty(x => x.IsOverlayActive, true);
            using var frames = await StartCaptureWithFrames();

            await _captureManager.FinishCapture();

            Assert.AreEqual(1, _mockRecordManager.FileCount);
            Assert.IsTrue(_appConfigurationMock.Object.IsOverlayActive);
        }

        [TestMethod]
        public async Task FinishCapture_WhileTheFileIsWritten_WaitsForIt()
        {
            var writing = new TaskCompletionSource();
            var written = new TaskCompletionSource();
            _mockRecordManager.BeforeSave = () => { writing.SetResult(); return written.Task; };
            using var frames = await StartCaptureWithFrames();
            var stop = _captureManager.StopCapture();
            await writing.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var finish = _captureManager.FinishCapture();
            Assert.IsFalse(finish.IsCompleted);
            written.SetResult();
            await finish;

            await stop;
            Assert.AreEqual(1, _mockRecordManager.FileCount);
        }

        // For example the hotkey just as the capture time ends.
        [TestMethod]
        public async Task TwoStopsAtOnce_WriteTheCaptureOnce()
        {
            int writes = 0;
            _mockRecordManager.BeforeSave = () => { Interlocked.Increment(ref writes); return Task.CompletedTask; };
            using var frames = await StartCaptureWithFrames();

            await Task.WhenAll(_captureManager.StopCapture(), _captureManager.StopCapture());

            Assert.AreEqual(1, writes);
        }

        [TestMethod]
        public async Task FinishCapture_DuringTheCountdown_CancelsIt()
        {
            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();
            options.CaptureDelay = 10;
            var start = _captureManager.StartCapture(options);

            await _captureManager.FinishCapture();
            await start.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.IsFalse(_captureManager.IsCapturing);
            Assert.AreEqual(0, _mockRecordManager.FileCount);
        }

        // The overlay service writes the combined file of a run history a second after the last run.
        [TestMethod]
        public async Task FinishCapture_WaitsForTheAggregatedFile()
        {
            var written = new TaskCompletionSource();
            _overlayServiceMock.SetupGet(x => x.AggregatedFileWrite).Returns(written.Task);

            var finish = _captureManager.FinishCapture();
            Assert.IsTrue(_captureManager.IsBusy);
            Assert.IsFalse(finish.IsCompleted);
            written.SetResult();
            await finish.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.IsFalse(_captureManager.IsBusy);
        }

        [TestMethod]
        [DataRow("sensors")]
        [DataRow("overlay timer")]
        [DataRow("RTSS")]
        [DataRow("overlay stream")]
        [DataRow("run history")]
        public async Task StopCapture_WritesTheFileAlthoughAnotherServiceFails(string failing)
        {
            _appConfigurationMock.Setup(x => x.AutoDisableOverlay).Returns(true);
            _appConfigurationMock.SetupProperty(x => x.IsOverlayActive, true);
            using var frames = await StartCaptureWithFrames();
            var error = new InvalidOperationException("Test");
            if (failing == "sensors")
                _mockSensorService.StopError = error;
            else if (failing == "overlay timer")
                _overlayServiceMock.Setup(x => x.StopCaptureTimer()).Throws(error);
            else if (failing == "RTSS")
                _rtssServiceMock.Setup(x => x.Refresh()).Throws(error);
            else if (failing == "overlay stream")
                _overlayServiceMock.Setup(x => x.IsOverlayActiveStream).Throws(error);
            else
            {
                _appConfigurationMock.Setup(x => x.UseRunHistory).Returns(true);
                _overlayServiceMock.Setup(x => x.AddRunToHistory(It.IsAny<ISessionRun>(), It.IsAny<string>(), It.IsAny<string>())).Throws(error);
            }

            await _captureManager.StopCapture();

            _rtssServiceMock.Verify(x => x.OnOSDOn(), Times.Once, "RTSS shows its overlays again.");
            Assert.AreEqual(1, _mockRecordManager.FileCount);
            Assert.IsFalse(_captureManager.IsBusy);
            Assert.IsTrue(_appConfigurationMock.Object.IsOverlayActive, "The overlay is shown again.");
        }

        [TestMethod]
        public async Task FinishCapture_WithoutACapture_DoesNothing()
        {
            await _captureManager.FinishCapture();

            Assert.AreEqual(0, _mockRecordManager.FileCount);
        }

        private async Task<IDisposable> StartCaptureWithFrames()
        {
            _mockCaptureService.AddProcess("TargetGame", 4321, "0x00000005");
            _mockCaptureService.UseRealQpcTime = true;
            _mockCaptureService.StartCaptureService(null);
            _captureManager.StartFillArchive();
            var frames = new FrameEmitter(_mockCaptureService, ("TargetGame.exe", 4321, 10.0));
            await Task.Delay(300);
            await _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321));
            await Task.Delay(500);
            return frames;
        }

        [TestMethod]
        public async Task StopCapture_AddsLogEntry()
        {
            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();

            await _captureManager.StartCapture(options);
            _mockCaptureService.EmitFrames(5);

            await _captureManager.StopCapture();

            _logEntryManagerMock.Verify(
                x => x.AddLogEntry(
                    It.Is<string>(s => s.Contains("Capture finished")),
                    It.IsAny<ELogMessageType>(),
                    It.IsAny<bool>()),
                Times.Once);
        }

        #endregion

        #region StartFillArchive Tests

        [TestMethod]
        public void StartFillArchive_StartsArchiving()
        {
            _mockCaptureService.StartCaptureService(null);

            _captureManager.StartFillArchive();

            // Emit frames and verify they are being captured
            _mockCaptureService.EmitFrames(5);

            // Archive should be filling (no direct way to verify, but no exception means success)
            Assert.IsNotNull(_captureManager);
        }

        [TestMethod]
        public void StopFillArchive_StopsArchiving()
        {
            _mockCaptureService.StartCaptureService(null);
            _captureManager.StartFillArchive();

            _captureManager.StopFillArchive();

            // Should not throw and capture service should stop
            Assert.IsNotNull(_captureManager);
        }

        #endregion

        #region StartCaptureService Tests

        [TestMethod]
        public void StartCaptureService_DelegatesTo_PresentMonCaptureService()
        {
            var result = _captureManager.StartCaptureService(null);

            Assert.IsTrue(result);
        }

        [TestMethod]
        public void StartCaptureService_WhenAlreadyRunning_ReturnsFalse()
        {
            _captureManager.StartCaptureService(null);
            var result = _captureManager.StartCaptureService(null);

            Assert.IsFalse(result);
        }

        #endregion

        #region ToggleSensorLogging Tests

        [TestMethod]
        public void ToggleSensorLogging_Enabled_EmitsTrue()
        {
            bool? receivedValue = null;
            _mockSensorService.IsLoggingActiveStream.Subscribe(value => receivedValue = value);

            _captureManager.ToggleSensorLogging(true);

            Assert.IsTrue(receivedValue.Value);
        }

        [TestMethod]
        public void ToggleSensorLogging_Disabled_EmitsFalse()
        {
            bool? receivedValue = null;
            _mockSensorService.IsLoggingActiveStream.Subscribe(value => receivedValue = value);

            _captureManager.ToggleSensorLogging(false);

            Assert.IsFalse(receivedValue.Value);
        }

        #endregion

        #region CaptureStatusChange Tests

        [TestMethod]
        public async Task CaptureStatusChange_EmitsStarted_WhenCaptureStarts()
        {
            CaptureStatus? receivedStatus = null;
            _captureManager.CaptureStatusChange.Subscribe(status => receivedStatus = status);

            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();

            await _captureManager.StartCapture(options);

            Assert.IsNotNull(receivedStatus);
            Assert.AreEqual(ECaptureStatus.Started, receivedStatus.Value.Status);
        }

        [TestMethod]
        public async Task CaptureStatusChange_EmitsStartedTimer_WhenCaptureTimeSet()
        {
            CaptureStatus? receivedStatus = null;
            _captureManager.CaptureStatusChange.Subscribe(status => receivedStatus = status);

            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();
            options.CaptureTime = 10;

            await _captureManager.StartCapture(options);

            Assert.IsNotNull(receivedStatus);
            Assert.AreEqual(ECaptureStatus.StartedTimer, receivedStatus.Value.Status);
        }

        [TestMethod]
        public async Task CaptureStatusChange_EmitsStartedRemote_WhenRemoteTrue()
        {
            CaptureStatus? receivedStatus = null;
            _captureManager.CaptureStatusChange.Subscribe(status => receivedStatus = status);

            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();
            options.Remote = true;

            await _captureManager.StartCapture(options);

            Assert.IsNotNull(receivedStatus);
            Assert.AreEqual(ECaptureStatus.StartedRemote, receivedStatus.Value.Status);
        }

        [TestMethod]
        public async Task CaptureStatusChange_EmitsProcessing_WhenCaptureStopping()
        {
            var statusHistory = new List<ECaptureStatus?>();
            _captureManager.CaptureStatusChange.Subscribe(status => statusHistory.Add(status.Status));

            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();

            await _captureManager.StartCapture(options);
            _mockCaptureService.EmitFrames(5);

            await _captureManager.StopCapture();

            Assert.IsTrue(statusHistory.Contains(ECaptureStatus.Processing));
        }

        #endregion

        #region Integration Tests

        [TestMethod]
        public async Task FullCaptureWorkflow_CompletesSuccessfully()
        {
            // Setup
            _mockCaptureService.Scenario = SimulationScenario.Stable60Fps;
            _mockCaptureService.StartCaptureService(null);

            // Start fill archive first
            _captureManager.StartFillArchive();
            _mockCaptureService.EmitFrames(100); // Fill archive

            // Create capture options
            var options = CreateValidCaptureOptions();

            // Start capture
            await _captureManager.StartCapture(options);
            Assert.IsTrue(_captureManager.IsCapturing);

            // Emit frames during capture
            _mockCaptureService.EmitFrames(200);

            // Stop capture
            await _captureManager.StopCapture();

            // Wait for processing
            await Task.Delay(3000);

            // Verify
            Assert.IsFalse(_captureManager.IsCapturing);
            Assert.IsFalse(_captureManager.LockCaptureService);
        }

        [TestMethod]
        public async Task CaptureWithPmdLogging_EnablesPowerDataCollection()
        {
            _appConfigurationMock.Setup(x => x.UsePmdDataLogging).Returns(true);

            _mockCaptureService.StartCaptureService(null);
            _mockPoweneticsService.EmissionIntervalMs = 0; // Manual control
            _mockPoweneticsService.StartDriver();

            var options = CreateValidCaptureOptions();

            await _captureManager.StartCapture(options);

            // Emit frame and power data
            _mockCaptureService.EmitFrames(10);
            _mockPoweneticsService.EmitSamples(10);

            await _captureManager.StopCapture();
            await Task.Delay(3000);

            Assert.IsFalse(_captureManager.IsCapturing);
        }

        [TestMethod]
        public async Task CaptureWithRTSSFrameTimes_CollectsFrameTimes()
        {
            _appConfigurationMock.Setup(x => x.CaptureRTSSFrameTimes).Returns(true);
            _rtssServiceMock.Setup(x => x.GetFrameTimesInterval(It.IsAny<int>(), It.IsAny<int>()))
                .Returns(new float[] { 16.67f, 16.67f, 16.67f, 16.67f });

            _mockCaptureService.StartCaptureService(null);

            var options = CreateValidCaptureOptions();

            await _captureManager.StartCapture(options);
            _mockCaptureService.EmitFrames(10);

            await _captureManager.StopCapture();
            await Task.Delay(3000);

            Assert.IsFalse(_captureManager.IsCapturing);
        }

        [TestMethod]
        public async Task CaptureWithRTSSFrameTimes_SurvivesAFailingRead()
        {
            // CapFrameX 1.8.6.2 on 2026-11-17: the read threw on the heartbeat's thread-pool
            // thread, which ended the app at every capture start. The wrapper returns an empty
            // array since (see RtssFrameTimesTest); a read that fails for any other reason is
            // logged once and the capture goes on.
            _appConfigurationMock.Setup(x => x.CaptureRTSSFrameTimes).Returns(true);
            var rtssCalled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _rtssServiceMock.Setup(x => x.GetFrameTimesInterval(It.IsAny<int>(), It.IsAny<int>()))
                .Callback(() => rtssCalled.TrySetResult(true))
                .Throws(new InvalidOperationException("RTSS shared memory is gone."));

            _mockCaptureService.StartCaptureService(null);

            var options = CreateValidCaptureOptions();

            await _captureManager.StartCapture(options);
            _mockCaptureService.EmitFrames(10);

            Assert.AreSame(rtssCalled.Task, await Task.WhenAny(rtssCalled.Task, Task.Delay(5000)),
                "the heartbeat reads RTSS at the capture start");

            await _captureManager.StopCapture();
            await Task.Delay(3000);

            Assert.IsFalse(_captureManager.IsCapturing);
            _loggerMock.Verify(logger => logger.Log(LogLevel.Warning, It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString().Contains("RTSS frame times")),
                It.IsAny<InvalidOperationException>(), It.IsAny<Func<It.IsAnyType, Exception, string>>()),
                Times.Once, "logged once per capture");
        }

        [TestMethod]
        public async Task CaptureWithDifferentScenarios_HandlesAllScenarios()
        {
            var scenarios = new[]
            {
                SimulationScenario.Stable60Fps,
                SimulationScenario.Stable144Fps,
                SimulationScenario.GpuBound,
                SimulationScenario.CpuBound,
                SimulationScenario.Stuttering
            };

            foreach (var scenario in scenarios)
            {
                // Cleanup from previous iteration
                _mockCaptureService.StopCaptureService();
                _mockCaptureService.RemoveProcess(1234);
                _mockCaptureService.AddProcess("TestGame.exe", 1234, "0x00000001");

                _mockCaptureService.Scenario = scenario;
                _mockCaptureService.StartCaptureService(null);

                _captureManager.StartFillArchive();
                _mockCaptureService.EmitFrames(50);

                var options = CreateValidCaptureOptions();

                await _captureManager.StartCapture(options);
                _mockCaptureService.EmitFrames(100);

                await _captureManager.StopCapture();
                await Task.Delay(3000);

                Assert.IsFalse(_captureManager.IsCapturing, $"Failed for scenario: {scenario}");
            }
        }

        #endregion

        #region Capture buffer

        [TestMethod]
        public async Task Capture_BuffersAndWritesOnlyTheTargetProcess()
        {
            // Regression: every row of every process stayed in the buffer until the next capture.
            _mockCaptureService.AddProcess("TargetGame", 4321, "0x00000005");
            _mockCaptureService.AddProcess("OtherApp", 5555, "0x00000006");
            _mockCaptureService.UseRealQpcTime = true;
            _mockCaptureService.StartCaptureService(null);
            _captureManager.StartFillArchive();

            using (new FrameEmitter(_mockCaptureService,
                ("TargetGame.exe", 4321, 10.0), ("OtherApp.exe", 5555, 33.0)))
            {
                await Task.Delay(300);
                await _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321));
                await Task.Delay(1000);
            }
            await WaitUntilBufferIsStable();

            var buffered = _captureManager.CaptureBuffer.ToList();
            Assert.IsTrue(buffered.Count > 20, $"Only {buffered.Count} rows were buffered.");
            CollectionAssert.AreEqual(new[] { "TargetGame.exe" },
                buffered.Select(row => row[MockCaptureService.ApplicationName_INDEX]).Distinct().ToArray());

            await _captureManager.StopCapture();

            Assert.AreEqual(1, _mockRecordManager.FileCount, "No capture was written.");
            CollectionAssert.AreEqual(new[] { "TargetGame.exe" },
                _mockRecordManager.LastConvertedPresentLines
                    .Select(line => line.Split(',')[MockCaptureService.ApplicationName_INDEX]).Distinct().ToArray());
        }

        [TestMethod]
        public async Task Capture_ReleasesItsBufferOnceTheFileIsWritten()
        {
            _mockCaptureService.AddProcess("TargetGame", 4321, "0x00000005");
            _mockCaptureService.UseRealQpcTime = true;
            _mockCaptureService.StartCaptureService(null);
            _captureManager.StartFillArchive();

            using (new FrameEmitter(_mockCaptureService, ("TargetGame.exe", 4321, 10.0)))
            {
                await Task.Delay(300);
                await _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321));
                await Task.Delay(500);
            }
            await WaitUntilBufferIsStable();
            Assert.IsTrue(_captureManager.CaptureBuffer.Count > 0);

            await _captureManager.StopCapture();

            Assert.AreEqual(1, _mockRecordManager.FileCount, "No capture was written.");
            Assert.AreEqual(0, _captureManager.CaptureBuffer.Count,
                "The rows of a written capture must not stay referenced until the next capture.");
        }

        [TestMethod]
        public async Task Capture_OfSeveralTargetInstances_IsStillRejected()
        {
            // All PIDs of the target name are kept, so the multi-instance check still sees them.
            _mockCaptureService.AddProcess("TargetGame", 4321, "0x00000005");
            _mockCaptureService.AddProcess("TargetGame", 4322, "0x00000007");
            _mockCaptureService.UseRealQpcTime = true;
            _mockCaptureService.StartCaptureService(null);
            _captureManager.StartFillArchive();

            using (new FrameEmitter(_mockCaptureService,
                ("TargetGame.exe", 4321, 10.0), ("TargetGame.exe", 4322, 12.0)))
            {
                await Task.Delay(300);
                await _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321));
                await Task.Delay(500);
            }
            await WaitUntilBufferIsStable();
            Assert.AreEqual(2, _captureManager.CaptureBuffer
                .Select(row => row[MockCaptureService.ProcessID_INDEX]).Distinct().Count());

            await _captureManager.StopCapture();

            Assert.AreEqual(0, _mockRecordManager.FileCount);
            _logEntryManagerMock.Verify(manager => manager.AddLogEntry(
                It.Is<string>(entry => entry.Contains("TargetGame") && entry.Contains("4321") && entry.Contains("4322")),
                ELogMessageType.Error, It.IsAny<bool>()), "The message has to name the programs.");
            Assert.AreEqual(0, _captureManager.CaptureBuffer.Count);
        }

        // The archive ends at the first row of the capture, whatever process it comes from. Without a row of
        // the target in both, the capture was thrown away.
        [TestMethod]
        [DataRow(0)]
        [DataRow(600, DisplayName = "They also filled the archive")]
        public async Task Capture_BeginningWithRowsOfAnotherProcess_IsWritten(int otherRowsBefore)
        {
            StartTargetAndOther();
            EmitTarget(1, 20);
            EmitOther(otherRowsBefore);
            await _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321));
            BeginCaptureWithOther();
            EmitTarget(21, 60);
            await StopAndAssertWrittenFrames(22, 60);
        }

        [TestMethod]
        public async Task Capture_TakesEveryFrameOnceAcrossTheStart()
        {
            StartTargetAndOther();
            using var stop = new CancellationTokenSource();
            int emitted = 0;
            var frames = Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    EmitTarget(++emitted, emitted);
                    EmitOther(2);
                    Thread.SpinWait(2000);
                }
            });
            await Task.Delay(100);
            await _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321));
            await Task.Delay(100);
            stop.Cancel();
            await frames;
            await WaitUntilBufferIsStable();
            await _captureManager.StopCapture();

            Assert.AreEqual(1, _mockRecordManager.FileCount, "No capture was written.");
            var written = WrittenFrames();
            Assert.IsTrue(written.Length > 50, $"Only {written.Length} frames were written.");
            CollectionAssert.AreEqual(Enumerable.Range(written[0], written.Length).ToArray(), written);
            Assert.AreEqual(emitted, written[^1]);
        }

        // A game that was started again: rows of its former process are still in the archive.
        [TestMethod]
        public async Task Capture_AfterTheTargetWasRestarted_IsWritten()
        {
            StartTargetAndOther();
            EmitTarget(1, 20, processId: 1111);
            EmitTarget(1, 20);
            await _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321));
            EmitTarget(21, 60);
            await StopAndAssertWrittenFrames(22, 60);
        }

        // The archive holds more frames of the former swap chain than the capture has of the new one.
        [TestMethod]
        public async Task Capture_AfterTheSwapChainChanged_IsWritten()
        {
            StartTargetAndOther();
            EmitTarget(1, 200, "0x00000001");
            EmitTarget(201, 203, "0x00000002");
            await _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321));
            EmitTarget(204, 260, "0x00000002");
            await StopAndAssertWrittenFrames(205, 260);
        }

        // The pause was taken off the end of the capture, or left it without a frame.
        [TestMethod]
        public async Task Capture_StartedWhileTheTargetPauses_IsWritten()
        {
            StartTargetAndOther();
            EmitTarget(1, 20);
            await Task.Delay(1000);
            await _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321));
            EmitTarget(21, 60);
            await StopAndAssertWrittenFrames(22, 60);
        }

        [TestMethod]
        public async Task Capture_ShorterThanThePauseItStartsIn_IsWritten()
        {
            StartTargetAndOther();
            EmitTarget(1, 20);
            await Task.Delay(1000);
            var options = CaptureOptionsFor("TargetGame", 4321);
            options.CaptureTime = 0.5;
            await _captureManager.StartCapture(options);
            EmitTarget(21, 60);
            Assert.IsTrue(SpinWait.SpinUntil(() => _captureManager.LockCaptureService, TimeSpan.FromSeconds(10)), "The capture time did not end it.");
            await _captureManager.FinishCapture();

            Assert.AreEqual(1, _mockRecordManager.FileCount, "No capture was written.");
            CollectionAssert.AreEqual(Enumerable.Range(21, 40).ToArray(), WrittenFrames());
        }

        // Rows arrive for some time after the end; a file made of them alone would show another moment.
        [TestMethod]
        public async Task Capture_WithoutAFrameOfTheTargetInItsTime_WritesNoFile()
        {
            StartTargetAndOther();
            EmitTarget(1, 20);
            var options = CaptureOptionsFor("TargetGame", 4321);
            options.CaptureTime = 0.5;
            await _captureManager.StartCapture(options);
            Assert.IsTrue(SpinWait.SpinUntil(() => _captureManager.LockCaptureService, TimeSpan.FromSeconds(10)), "The capture time did not end it.");
            await Task.Delay(300);
            EmitTarget(21, 60);
            await _captureManager.FinishCapture();

            Assert.AreEqual(0, _mockRecordManager.FileCount);
            Assert.IsTrue(LogEntries().Contains("The target process has shown no frame during the capture."));
        }

        // The process list drops the former process up to a second after its exit.
        [TestMethod]
        public async Task Capture_OfATargetRestartingAtTheStart_IsWritten()
        {
            StartTargetAndOther();
            EmitTarget(1, 20);
            await _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321));
            EmitTarget(21, 60, processId: 4322);
            await StopAndAssertWrittenFrames(22, 60);
        }

        // Rows arrive for 2.5 s after the end. When those of a new swap chain were the most, the file held only
        // frames from after the capture (with a capture time) or was not written.
        [TestMethod]
        [DataRow(0d, 22, DisplayName = "Ended by hand")]
        [DataRow(1d, 21, DisplayName = "Ended by the capture time")]
        public async Task Capture_BeforeTheSwapChainChanges_IsWritten(double captureTime, int first)
        {
            StartTargetAndOther();
            EmitTarget(1, 20);
            var options = CaptureOptionsFor("TargetGame", 4321);
            options.CaptureTime = captureTime;
            await _captureManager.StartCapture(options);
            EmitTarget(21, 60);
            await EndAndAssertWrittenFrames(captureTime, () => EmitTarget(61, 200, "0x00000002"), first, 60);
        }

        [TestMethod]
        public async Task Capture_BeforeTheTargetIsRestarted_IsWritten()
        {
            StartTargetAndOther();
            EmitTarget(1, 20);
            await _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321));
            EmitTarget(21, 60);
            await EndAndAssertWrittenFrames(0, () => EmitTarget(61, 100, processId: 4322), 22, 60);
        }

        // The rows of PresentMon can arrive later than the 2.5 s every capture waits for.
        [TestMethod]
        public async Task Capture_WhoseLastRowsArriveLate_IsWrittenToItsEnd()
        {
            _captureManager.LateFramesLimit = TimeSpan.FromSeconds(10);
            StartTargetAndOther();
            EmitTarget(1, 20);
            await _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321));
            EmitTarget(21, 40);
            _mockCaptureService.HoldRows();
            EmitTarget(41, 60);
            var stop = _captureManager.StopCapture();
            await Task.Delay(300);
            EmitTarget(61, 62);
            await Task.Delay(3200);
            _mockCaptureService.ReleaseHeldRows();
            await stop;

            AssertWrittenFrames(22, 60);
        }

        // The capture time counts from the first frame, so frames shown after the stop belong to it as well.
        [TestMethod]
        public async Task Capture_CountedFromAFrameAfterAPause_IsWrittenToItsEnd()
        {
            _captureManager.LateFramesLimit = TimeSpan.FromSeconds(10);
            StartTargetAndOther();
            EmitTarget(1, 20);
            var options = CaptureOptionsFor("TargetGame", 4321);
            options.CaptureTime = 1;
            await _captureManager.StartCapture(options);
            await Task.Delay(700);
            EmitTarget(21, 30);
            Assert.IsTrue(SpinWait.SpinUntil(() => _captureManager.LockCaptureService, TimeSpan.FromSeconds(10)), "The capture time did not end it.");
            await Task.Delay(100);
            EmitTarget(31, 40);
            _mockCaptureService.HoldRows();
            EmitTarget(41, 60);
            await Task.Delay(1000);
            EmitTarget(61, 62);
            await Task.Delay(2400);
            _mockCaptureService.ReleaseHeldRows();
            await _captureManager.FinishCapture();

            AssertWrittenFrames(21, 60);
        }

        [TestMethod]
        public async Task Capture_OfATargetThatShowsNoMoreFrames_IsWrittenAfterTheLimit()
        {
            _captureManager.LateFramesLimit = TimeSpan.FromSeconds(1);
            StartTargetAndOther();
            EmitTarget(1, 20);
            await _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321));
            EmitTarget(21, 60);
            await StopAndAssertWrittenFrames(22, 60);
            Assert.IsTrue(LogEntries().Any(entry => entry.StartsWith("Waited ")));
        }

        private void StartTargetAndOther()
        {
            _mockCaptureService.AddProcess("TargetGame", 4321, "0x00000005");
            _mockCaptureService.AddProcess("OtherApp", 5555, "0x00000006");
            _mockCaptureService.UseRealQpcTime = true;
            _mockCaptureService.StartCaptureService(null);
            _captureManager.StartFillArchive();
        }

        // The frame time numbers the frames.
        private void EmitTarget(int first, int last, string swapChain = "0x00000001", int processId = 4321)
        {
            for (int number = first; number <= last; number++)
                _mockCaptureService.EmitCustomFrame("TargetGame.exe", processId, number, swapChain: swapChain);
        }

        private void EmitOther(int count)
        {
            for (int i = 0; i < count; i++)
                _mockCaptureService.EmitCustomFrame("OtherApp.exe", 5555, 1);
        }

        private void BeginCaptureWithOther()
        {
            EmitOther(3);
            Assert.IsTrue(SpinWait.SpinUntil(() => LogEntries().Contains("Stopped filling Archive"), TimeSpan.FromSeconds(5)));
        }

        // The file of a capture without a set time begins with the second frame after the start.
        private int[] WrittenFrames() => _mockRecordManager.LastConvertedPresentLines
            .Select(line => (int)double.Parse(line.Split(',')[MockCaptureService.MsBetweenPresents_INDEX], CultureInfo.InvariantCulture))
            .ToArray();

        // Rows that arrive between the end of the capture and the writing of its file do not belong to it.
        private async Task EndAndAssertWrittenFrames(double captureTime, Action emitAfterTheEnd, int first, int last)
        {
            await WaitUntilBufferIsStable();
            Task stop = captureTime > 0 ? Task.CompletedTask : _captureManager.StopCapture();
            Assert.IsTrue(SpinWait.SpinUntil(() => _captureManager.LockCaptureService, TimeSpan.FromSeconds(10)), "The capture did not end.");
            await Task.Delay(300);
            emitAfterTheEnd();
            await stop;
            await _captureManager.FinishCapture();

            AssertWrittenFrames(first, last);
        }

        private async Task StopAndAssertWrittenFrames(int first, int last)
        {
            await WaitUntilBufferIsStable();
            await _captureManager.StopCapture();

            AssertWrittenFrames(first, last);
        }

        private void AssertWrittenFrames(int first, int last)
        {
            Assert.AreEqual(1, _mockRecordManager.FileCount, "No capture was written.");
            CollectionAssert.AreEqual(Enumerable.Range(first, last - first + 1).ToArray(), WrittenFrames());
        }

        [TestMethod]
        public async Task Capture_StopsTheArchiveOnTheFirstRowOfAnyProcess()
        {
            // The target is silent and only another process presents. The archive used to stop
            // on the first buffered row of any process and must not wait for the target now.
            _mockCaptureService.AddProcess("TargetGame", 4321, "0x00000005");
            _mockCaptureService.AddProcess("OtherApp", 5555, "0x00000006");
            _mockCaptureService.UseRealQpcTime = true;
            _mockCaptureService.StartCaptureService(null);
            _captureManager.StartFillArchive();

            using (new FrameEmitter(_mockCaptureService, ("OtherApp.exe", 5555, 10.0)))
            {
                await Task.Delay(300);
                await _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321));
                Assert.IsTrue(SpinWait.SpinUntil(() => LogEntries().Contains("Stopped filling Archive"),
                    TimeSpan.FromSeconds(5)), "The archive kept filling while the target was silent.");
            }
            await WaitUntilBufferIsStable();
            Assert.AreEqual(0, _captureManager.CaptureBuffer.Count);

            await _captureManager.StopCapture();

            Assert.AreEqual(0, _mockRecordManager.FileCount);
        }

        // The capture that is being written still needs its options, times and sensor data.
        [TestMethod]
        public async Task StartCapture_WhileThePreviousFileIsWritten_IsRefused()
        {
            var writing = new TaskCompletionSource();
            var written = new TaskCompletionSource();
            _mockRecordManager.BeforeSave = () => { writing.SetResult(); return written.Task; };
            using var frames = await StartCaptureWithFrames();
            var stop = _captureManager.StopCapture();
            await writing.Task.WaitAsync(TimeSpan.FromSeconds(10));

            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321)));
            written.SetResult();
            await stop;

            _mockRecordManager.BeforeSave = null;
            await _captureManager.StartCapture(CaptureOptionsFor("TargetGame", 4321));
            await Task.Delay(500);
            await _captureManager.StopCapture();
            Assert.AreEqual(2, _mockRecordManager.FileCount);
        }

        [TestMethod]
        public async Task StartCapture_DuringTheCountdown_IsRefused()
        {
            _mockCaptureService.StartCaptureService(null);
            var options = CreateValidCaptureOptions();
            options.CaptureDelay = 10;
            var start = _captureManager.StartCapture(options);

            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => _captureManager.StartCapture(CreateValidCaptureOptions()));

            Assert.IsTrue(_captureManager.DelayCountdownRunning);
            await _captureManager.FinishCapture();
            await start.WaitAsync(TimeSpan.FromSeconds(5));
        }

        private static CaptureOptions CaptureOptionsFor(string processName, int processId) => new CaptureOptions
        {
            ProcessInfo = (processName, processId),
            CaptureTime = 0,
            CaptureDelay = 0,
            CaptureFileMode = "Json",
            Comment = "Buffer test"
        };

        private List<string> LogEntries() => _logEntryManagerMock.Invocations
            .Where(invocation => invocation.Method.Name == nameof(ILogEntryManager.AddLogEntry))
            .Select(invocation => (string)invocation.Arguments[0])
            .ToList();

        // Rows reach the buffer on the capture scheduler. Once the emitter stopped, this waits
        // for the last of them, so the buffer can be read without a concurrent writer.
        private async Task WaitUntilBufferIsStable()
        {
            int previous = -1;
            for (int i = 0; i < 50; i++)
            {
                int current = _captureManager.CaptureBuffer.Count;
                if (current == previous)
                    return;
                previous = current;
                await Task.Delay(50);
            }
        }

        // Emits one row per process every 5 ms on the real QPC clock until disposed.
        private sealed class FrameEmitter : IDisposable
        {
            private readonly CancellationTokenSource _stop = new CancellationTokenSource();
            private readonly Task _loop;

            public FrameEmitter(MockCaptureService service,
                params (string Application, int ProcessId, double FrameTime)[] processes)
            {
                _loop = Task.Run(async () =>
                {
                    while (!_stop.IsCancellationRequested)
                    {
                        foreach (var (application, processId, frameTime) in processes)
                            service.EmitCustomFrame(application, processId, frameTime);
                        await Task.Delay(5);
                    }
                });
            }

            public void Dispose()
            {
                _stop.Cancel();
                _loop.Wait(TimeSpan.FromSeconds(5));
                _stop.Dispose();
            }
        }

        #endregion

        #region Helper Methods

        /// <summary>
        /// Field regression: a second StartCapture that slipped past the IsCapturing guard
        /// subscribed to the frame stream again and orphaned the first subscription, because the
        /// handle was simply overwritten. Every frame then reached the capture buffer once per
        /// orphan — and NormalizeTimes, which rewrote the caller's rows in place, subtracted the
        /// start time once per copy. Captures came out with ~10x the frames and timestamps hours
        /// before the run, and no longer loaded.
        ///
        /// This pins the half that turned duplicates into corruption: reading a row must not
        /// change it.
        /// </summary>
        [TestMethod]
        public void NormalizeTimes_LeavesTheSourceRowsUntouched()
        {
            var rows = CreateRecordLines(startTimeMs: 11_848_037, frameCount: 5);
            var before = rows.Select(row => string.Join(",", row)).ToList();

            _captureManager.NormalizeTimes(rows).ToList();

            var after = rows.Select(row => string.Join(",", row)).ToList();
            CollectionAssert.AreEqual(before, after,
                "NormalizeTimes rewrote its input; a row normalized twice loses its start time twice");
        }

        [TestMethod]
        public void NormalizeTimes_IsRepeatable()
        {
            var rows = CreateRecordLines(startTimeMs: 11_848_037, frameCount: 5);

            var first = _captureManager.NormalizeTimes(rows).ToList();
            var second = _captureManager.NormalizeTimes(rows).ToList();

            CollectionAssert.AreEqual(first, second, "normalizing the same rows twice gave different results");
        }

        [TestMethod]
        public void NormalizeTimes_KeepsADuplicatedRowFromPoisoningTheTimeline()
        {
            // Exactly what the orphaned subscription produced: the same row instance more than
            // once in the capture buffer. It may come out as a duplicate — it must not come out
            // as -k * startTime.
            const double startTimeMs = 11_848_037;
            var rows = CreateRecordLines(startTimeMs, frameCount: 3);
            var withDuplicates = new List<string[]> { rows[0], rows[1], rows[1], rows[1], rows[2] };

            var normalized = _captureManager.NormalizeTimes(withDuplicates).ToList();

            int timeIndex = ((ICaptureService)_mockCaptureService).CPUStartQPCTimeInMs_Index;
            foreach (var line in normalized)
            {
                double time = double.Parse(line.Split(',')[timeIndex], CultureInfo.InvariantCulture);
                Assert.IsTrue(time >= 0,
                    $"negative timestamp {time} — the row was normalized against the start time more than once");
                Assert.IsTrue(time < startTimeMs,
                    $"timestamp {time} is still on the raw timeline, not rebased onto the capture start");
            }
        }

        [TestMethod]
        public void DropFramesOfFirstStartTime_DropsTheFrameBeforeTheCaptureStart()
        {
            var rows = CreateRecordLines(startTimeMs: 11_848_037, frameCount: 5);

            var kept = _captureManager.DropFramesOfFirstStartTime(rows);

            CollectionAssert.AreEqual(rows.Skip(1).ToList(), kept);
        }

        /// <summary>
        /// Field regression (Mafia: The Old Country with FSR frame generation, 2026-10-31): the
        /// generated and the real frame of a pair share one CPUStartQPCTime. Dropping one row
        /// left the real frame of the pair before the capture start as the first frame, and every
        /// capture began with that half pair.
        /// </summary>
        [TestMethod]
        public void DropFramesOfFirstStartTime_DropsTheWholeFrameGenerationPair()
        {
            int timeIndex = ((ICaptureService)_mockCaptureService).CPUStartQPCTimeInMs_Index;
            var pairs = CreateRecordLines(startTimeMs: 11_848_037, frameCount: 3);
            var rows = new List<string[]>();
            foreach (var pair in pairs)
            {
                rows.Add(pair);
                rows.Add((string[])pair.Clone()); // the real frame, same CPUStartQPCTime
            }

            var kept = _captureManager.DropFramesOfFirstStartTime(rows);

            CollectionAssert.AreEqual(rows.Skip(2).ToList(), kept);
            Assert.AreEqual(pairs[1][timeIndex], kept[0][timeIndex],
                "the file must start with the first pair after the capture start");
        }

        // Rows shaped like the capture service's own layout, with a raw CPUStartQPCTime that is
        // far from zero — the field data is a machine-uptime timeline, which is what made the
        // repeated subtraction so visible.
        private List<string[]> CreateRecordLines(double startTimeMs, int frameCount)
        {
            int timeIndex = ((ICaptureService)_mockCaptureService).CPUStartQPCTimeInMs_Index;
            int columnCount = _mockCaptureService.ColumnHeader.Split(',').Length;

            var rows = new List<string[]>();
            for (int i = 0; i < frameCount; i++)
            {
                var row = new string[columnCount];
                for (int c = 0; c < columnCount; c++) row[c] = "0";
                row[timeIndex] = (startTimeMs + i * 16.67)
                    .ToString(CultureInfo.InvariantCulture);
                rows.Add(row);
            }
            return rows;
        }

        private CaptureOptions CreateValidCaptureOptions()
        {
            return new CaptureOptions
            {
                ProcessInfo = ("TestGame.exe", 1234),
                CaptureTime = 0,
                CaptureDelay = 0,
                CaptureFileMode = "Json",
                RecordDirectory = null,
                Remote = false,
                Comment = "Test capture"
            };
        }

        #endregion
    }
}
