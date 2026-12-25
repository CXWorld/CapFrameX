using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Data;
using CapFrameX.Hardware.Controller;
using CapFrameX.Overlay;
using CapFrameX.PresentMonInterface;
using CapFrameX.Test.Mocks;
using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Reactive.Subjects;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>
    /// The line in the header of the Overlay page: why the overlay cannot be seen right now. It gives only
    /// reasons CapFrameX knows for sure, and nothing while none is known.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class OverlayNotVisibleReasonTest
    {
        private readonly Mock<IAppConfiguration> _configuration = new Mock<IAppConfiguration>();
        private readonly Subject<(string key, object value)> _configurationChanges = new Subject<(string key, object value)>();
        private readonly BehaviorSubject<bool> _overlayActive = new BehaviorSubject<bool>(true);
        private readonly Mock<IRTSSService> _rtss = new Mock<IRTSSService>();
        private readonly Subject<bool> _rtssMissing = new Subject<bool>();
        private readonly CaptureManager _captureManager = (CaptureManager)RuntimeHelpers.GetUninitializedObject(typeof(CaptureManager));
        private readonly List<string> _raised = new List<string>();

        [TestMethod]
        [DataRow(EOverlayRenderer.InGame)]
        [DataRow(EOverlayRenderer.HookFree)]
        [DataRow(EOverlayRenderer.Rtss)]
        public void AVisibleOverlayGivesNoReason(EOverlayRenderer renderer)
        {
            Assert.AreEqual(string.Empty, CreateViewModel(renderer).OverlayNotVisibleReason);
        }

        [TestMethod]
        public void TheRendererSetToOffIsTheReason()
        {
            var viewModel = CreateViewModel(EOverlayRenderer.InGame);

            viewModel.OverlayModeOff = true;

            AssertReason(viewModel, "OverlayView_NotVisibleRendererOff");
        }

        [TestMethod]
        public void MissingRtssIsAReasonOnlyWithRtss()
        {
            var viewModel = CreateViewModel(EOverlayRenderer.InGame, isRtssInstalled: false);
            Assert.AreEqual(string.Empty, viewModel.OverlayNotVisibleReason);

            viewModel.OverlayModeRtss = true;

            AssertReason(viewModel, "OverlayView_NotVisibleRtssNotInstalled");
        }

        [TestMethod]
        public void TheSwitchIsTheReasonAndTheLineFollowsIt()
        {
            var viewModel = CreateViewModel(EOverlayRenderer.InGame);

            viewModel.IsOverlayActive = false;
            AssertReason(viewModel, "OverlayView_NotVisibleSwitchedOff");

            _raised.Clear();
            viewModel.IsOverlayActive = true;
            Assert.AreEqual(string.Empty, viewModel.OverlayNotVisibleReason);
            CollectionAssert.Contains(_raised, nameof(OverlayViewModel.OverlayNotVisibleReason));
        }

        [TestMethod]
        public void ACaptureThatHidTheOverlayIsTheReasonUntilItEnds()
        {
            var viewModel = CreateViewModel(EOverlayRenderer.InGame);

            HideByCapture(true);
            AssertReason(viewModel, "OverlayView_NotVisibleCapture");

            HideByCapture(false);
            Assert.AreEqual(string.Empty, viewModel.OverlayNotVisibleReason);
        }

        [TestMethod]
        public void HideOsdOnRtssIsTheReasonWithRtssOnly()
        {
            var viewModel = CreateViewModel(EOverlayRenderer.Rtss);

            _configuration.Object.HideOverlay = true;
            _configurationChanges.OnNext((nameof(IAppConfiguration.HideOverlay), true));
            Pump();
            AssertReason(viewModel, "OverlayView_DisableHideOSDOnRTSS");

            viewModel.OverlayModeHookFree = true;
            Assert.AreEqual(string.Empty, viewModel.OverlayNotVisibleReason);
        }

        [TestMethod]
        public void RtssThatDoesNotRunIsTheReasonUntilItRuns()
        {
            var viewModel = CreateViewModel(EOverlayRenderer.Rtss);

            _rtssMissing.OnNext(true);
            Pump();
            AssertReason(viewModel, "OverlayView_NotVisibleRtssNotRunning");

            _rtssMissing.OnNext(false);
            Pump();
            Assert.AreEqual(string.Empty, viewModel.OverlayNotVisibleReason);
        }

        // The preview starts either way: the overlay can be switched on while its window is open.
        [TestMethod]
        public void ThePreviewButtonSaysThatTheOverlayWillBeMissing()
        {
            var viewModel = CreateViewModel(EOverlayRenderer.InGame);
            Assert.AreEqual(CxLang.T("OverlayView_LaunchPreviewApp"), viewModel.OverlayPreviewToolTip);

            viewModel.IsOverlayActive = false;

            StringAssert.StartsWith(viewModel.OverlayPreviewToolTip, CxLang.T("OverlayView_LaunchPreviewApp"));
            StringAssert.Contains(viewModel.OverlayPreviewToolTip, viewModel.OverlayNotVisibleReason);
            CollectionAssert.Contains(_raised, nameof(OverlayViewModel.OverlayPreviewToolTip));
            viewModel.LaunchOverlayPreviewAppCommand.Execute(null);
            Assert.IsFalse(viewModel.IsOverlayActive, "The preview must not switch the overlay on.");
        }

        // The header is 752 wide in the smallest window; a longer reason would end in an ellipsis.
        [TestMethod]
        public void EveryReasonFitsTheHeaderInEveryLanguage()
        {
            string[] keys = ["OverlayView_NotVisibleCapture", "OverlayView_NotVisibleRendererOff", "OverlayView_NotVisibleRtssNotInstalled",
                "OverlayView_NotVisibleRtssNotRunning", "OverlayView_NotVisibleSwitchedOff", "OverlayView_DisableHideOSDOnRTSS"];
            string language = CxLang.Instance.UiLanguage;
            try
            {
                foreach (var option in CxLang.Instance.Languages)
                {
                    CxLang.Instance.SetUiLanguage(option.Code);
                    foreach (string key in keys)
                    {
                        var line = new TextBlock { Text = CxLang.T(key), FontSize = 12, FontFamily = new FontFamily("Segoe UI") };
                        line.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                        Assert.IsTrue(line.DesiredSize.Width <= 752, $"{option.Code} {key}: {line.DesiredSize.Width}");
                    }
                }
            }
            finally
            {
                CxLang.Instance.SetUiLanguage(language);
            }
        }

        private void AssertReason(OverlayViewModel viewModel, string key)
        {
            Assert.AreEqual(CxLang.T(key), viewModel.OverlayNotVisibleReason);
            Assert.AreNotEqual(key, viewModel.OverlayNotVisibleReason, "The text is missing in the catalog.");
            CollectionAssert.Contains(_raised, nameof(OverlayViewModel.OverlayNotVisibleReason));
        }

        private void HideByCapture(bool hide)
        {
            _captureManager.OSDAutoDisabled = hide;
            _configuration.Object.IsOverlayActive = !hide;
            _overlayActive.OnNext(!hide);
            Pump();
        }

        private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

        private OverlayViewModel CreateViewModel(EOverlayRenderer renderer, bool isRtssInstalled = true)
        {
            _configuration.SetupAllProperties();
            _configuration.WireOverlayRenderer(renderer);
            _configuration.Object.IsOverlayActive = true;
            _configuration.SetupGet(config => config.OnValueChanged).Returns(_configurationChanges);
            _rtss.Setup(service => service.IsRTSSInstalled()).Returns(isRtssInstalled);
            _rtss.SetupGet(service => service.IsMissingStream).Returns(_rtssMissing);
            var overlay = new Mock<IOverlayService>();
            overlay.SetupGet(service => service.IsOverlayActiveStream).Returns(_overlayActive);
            var provider = new Mock<IOverlayEntryProvider>();
            provider.Setup(p => p.GetOverlayEntries(false)).Returns(() => Task.FromResult(Array.Empty<IOverlayEntry>()));

            var viewModel = new OverlayViewModel(overlay.Object, provider.Object, _configuration.Object,
                Mock.Of<IPathService>(), Mock.Of<ISensorService>(), _rtss.Object, Mock.Of<IThreadAffinityController>(),
                Mock.Of<IOnlineMetricService>(), new OverlayTemplateService(Mock.Of<ISensorService>()),
                hookLearnedProfileService: null, hookOverlayStatusService: null, captureManager: _captureManager);
            Pump();
            viewModel.PropertyChanged += (_, args) => _raised.Add(args.PropertyName);
            return viewModel;
        }
    }
}
