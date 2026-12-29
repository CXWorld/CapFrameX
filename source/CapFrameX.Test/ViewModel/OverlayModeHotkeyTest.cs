using System;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading.Tasks;
using CapFrameX.Capture.Contracts;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Logging;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Data;
using CapFrameX.Hardware.Controller;
using CapFrameX.Monitoring.Contracts;
using CapFrameX.Overlay;
using CapFrameX.PresentMonInterface;
using CapFrameX.Test.Hotkey;
using CapFrameX.Test.Mocks;
using CapFrameX.ViewModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>
    /// The hotkey that switches between the row and the tile overlay. It is pressed in a game: it must not
    /// show an overlay that is hidden, for example by a running capture, nor change the overlay in a measurement.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class OverlayModeHotkeyTest
    {
        private const string Hotkey = "Alt+T";

        private readonly Mock<IAppConfiguration> _configuration = new Mock<IAppConfiguration>();
        private readonly Mock<IOverlayDesignService> _designs = new Mock<IOverlayDesignService>();
        private readonly Mock<ILogger<OverlayViewModel>> _logger = new Mock<ILogger<OverlayViewModel>>();
        private CaptureManager _captureManager;
        private OverlayViewModel _model;

        [TestInitialize]
        public void Initialize()
        {
            _configuration.SetupAllProperties();
            _configuration.WireOverlayRenderer(EOverlayRenderer.InGame);
            _configuration.SetupGet(config => config.OnValueChanged).Returns(Observable.Never<(string key, object value)>());
            _configuration.Object.IsOverlayActive = true;
            _configuration.Object.LastOverlayDesignProfileId = "second";
            _configuration.Object.OverlayModeHotkey = Hotkey;

            _designs.SetupGet(service => service.Profiles).Returns(new[]
            {
                new OverlayDesignInfo("first", "First design"), new OverlayDesignInfo("second", "Second design")
            });
            _designs.SetupGet(service => service.CanActivate).Returns(true);
            _designs.Setup(service => service.Activate(It.IsAny<string>(), It.IsAny<bool>()))
                .Callback<string, bool>((id, _) => ShowDesign(id));
            _designs.Setup(service => service.Deactivate()).Callback(() => ShowDesign(null));

            var capture = new Mock<ICaptureService>();
            capture.SetupGet(service => service.IsCaptureModeActiveStream).Returns(new Subject<bool>());
            _captureManager = new CaptureManager(capture.Object, Mock.Of<ISensorService>(), Mock.Of<IOverlayService>(), null, null,
                NullLogger<CaptureManager>.Instance, Mock.Of<IAppConfiguration>(), Mock.Of<IRTSSService>(), Mock.Of<ISensorConfig>(),
                null, null, null, Mock.Of<ILogEntryManager>());

            var entries = new Mock<IOverlayEntryProvider>();
            entries.Setup(provider => provider.GetOverlayEntries(false)).ReturnsAsync(Array.Empty<IOverlayEntry>());
            _model = new OverlayViewModel(Mock.Of<IOverlayService>(), entries.Object, _configuration.Object,
                Mock.Of<IPathService>(), Mock.Of<ISensorService>(), Mock.Of<IRTSSService>(), Mock.Of<IThreadAffinityController>(),
                Mock.Of<IOnlineMetricService>(), new OverlayTemplateService(Mock.Of<ISensorService>()), null, null,
                _designs.Object, logger: _logger.Object, captureManager: _captureManager);
        }

        [TestMethod]
        public void SwitchesToTheLastTileProfileAndBackWithoutTouchingTheVisibility()
        {
            Press();
            Assert.IsTrue(_model.IsTileOverlayEnabled);
            _designs.Verify(service => service.Activate("second", false), Times.Once);

            Press();
            Assert.IsFalse(_model.IsTileOverlayEnabled);
            _designs.Verify(service => service.Deactivate(), Times.Once);

            Press();
            Assert.AreEqual("second", _model.ShownDesignId);
            Assert.IsTrue(_configuration.Object.IsOverlayActive);
        }

        [TestMethod]
        public void TheSwitchOfThePageStillShowsTheOverlay()
        {
            _model.IsTileOverlayEnabled = true;

            _designs.Verify(service => service.Activate("second", true), Times.Once);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void AHiddenOverlayKeepsItsMode(bool tiles)
        {
            if (tiles) ShowDesign("first");
            _configuration.Object.IsOverlayActive = false;

            Press();

            AssertNothingSwitched();
            Assert.IsFalse(_configuration.Object.IsOverlayActive);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void ACaptureAndItsCountdownKeepTheMode(bool countdown)
        {
            if (countdown) _captureManager.DelayCountdownRunning = true;
            else _captureManager.IsCapturing = true;

            Press();
            AssertNothingSwitched();

            _captureManager.DelayCountdownRunning = false;
            _captureManager.IsCapturing = false;
            Press();
            Assert.IsTrue(_model.IsTileOverlayEnabled);
        }

        [TestMethod]
        [DataRow(EOverlayRenderer.Rtss)]
        [DataRow(EOverlayRenderer.Off)]
        public void ARendererWithoutTilesKeepsTheRows(EOverlayRenderer renderer)
        {
            if (renderer == EOverlayRenderer.Rtss) _model.OverlayModeRtss = true;
            else _model.OverlayModeOff = true;
            _designs.SetupGet(service => service.CanActivate).Returns(false);
            _configuration.Object.IsOverlayActive = true;

            Press();

            AssertNothingSwitched();
        }

        [TestMethod]
        public void WithoutATileProfileTheRowsStay()
        {
            _designs.SetupGet(service => service.Profiles).Returns(Array.Empty<OverlayDesignInfo>());
            _designs.Raise(service => service.Changed += null, EventArgs.Empty);

            Press();

            AssertNothingSwitched();
        }

        [TestMethod]
        public void AnOpenDeletionQuestionKeepsTheMode()
        {
            ShowDesign("first");
            _model.DeleteSavedDesignCommand.Execute(_model.SavedDesigns[1]);

            Press();

            AssertNothingSwitched();
            Assert.IsTrue(_model.IsDeleteDesignDialogOpen);
        }

        [TestMethod]
        public void AFailedSwitchKeepsTheRowsAndIsLogged()
        {
            var error = new System.IO.IOException("Library is locked");
            _designs.Setup(service => service.Activate(It.IsAny<string>(), It.IsAny<bool>())).Throws(error);

            Press();

            Assert.IsFalse(_model.IsTileOverlayEnabled);
            StringAssert.Contains(_model.DesignStatus, "Library is locked");
            _logger.Verify(logger => logger.Log(LogLevel.Warning, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), error,
                It.IsAny<Func<It.IsAnyType, Exception, string>>()), Times.Once);
        }

        [TestMethod]
        public void ANewKeyWorksAtOnceAndTheOldOneNoLonger()
        {
            _model.OverlayModeHotkeyString = "Control+F9";
            Press();
            AssertNothingSwitched();

            HotkeyDictionaryBuilderTest.Trigger("Control+F9");
            Assert.IsTrue(_model.IsTileOverlayEnabled);

            _model.OverlayModeHotkeyString = string.Empty;
            HotkeyDictionaryBuilderTest.Trigger("Control+F9");
            Assert.IsTrue(_model.IsTileOverlayEnabled);
        }

        private static void Press() => HotkeyDictionaryBuilderTest.Trigger(Hotkey);

        private void ShowDesign(string id)
        {
            _designs.SetupGet(service => service.ActiveProfileId).Returns(id);
            _designs.SetupGet(service => service.IsEnabled).Returns(id != null);
            _designs.Raise(service => service.Changed += null, EventArgs.Empty);
        }

        private void AssertNothingSwitched()
        {
            _designs.Verify(service => service.Activate(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
            _designs.Verify(service => service.Deactivate(), Times.Never);
        }
    }
}
