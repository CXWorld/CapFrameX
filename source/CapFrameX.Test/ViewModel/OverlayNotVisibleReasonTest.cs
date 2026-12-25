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
using CapFrameX.ViewModel.OverlayRows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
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
    /// reasons CapFrameX knows for sure, and names the renderer while none is known.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class OverlayNotVisibleReasonTest
    {
        private readonly Mock<IAppConfiguration> _configuration = new Mock<IAppConfiguration>();
        private readonly Subject<(string key, object value)> _configurationChanges = new Subject<(string key, object value)>();
        private readonly BehaviorSubject<bool> _overlayActive = new BehaviorSubject<bool>(true);
        private readonly Mock<IOverlayService> _overlay = new Mock<IOverlayService>();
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

        [TestMethod]
        [DataRow(EOverlayRenderer.InGame, "OverlayView_CapFrameXInGame")]
        [DataRow(EOverlayRenderer.HookFree, "OverlayView_CapFrameXHookFree")]
        [DataRow(EOverlayRenderer.Rtss, "OverlayView_RTSS")]
        public void AVisibleOverlayNamesItsRenderer(EOverlayRenderer renderer, string key)
        {
            string line = CreateViewModel(renderer).OverlayStatusLine;
            Assert.AreEqual(string.Format(CxLang.T("OverlayView_ActiveRenderer"), CxLang.T(key)), line);
            StringAssert.Contains(line, CxLang.T(key), "The text is missing in the catalog.");
        }

        [TestMethod]
        public void TheReasonStandsInPlaceOfTheRenderer()
        {
            var viewModel = CreateViewModel(EOverlayRenderer.HookFree);

            viewModel.IsOverlayActive = false;
            Assert.AreEqual(viewModel.OverlayNotVisibleReason, viewModel.OverlayStatusLine);
            CollectionAssert.Contains(_raised, nameof(OverlayViewModel.OverlayStatusLine));

            viewModel.IsOverlayActive = true;
            _raised.Clear();
            viewModel.OverlayModeRtss = true;
            StringAssert.Contains(viewModel.OverlayStatusLine, "RTSS");
            CollectionAssert.Contains(_raised, nameof(OverlayViewModel.OverlayStatusLine));
        }

        [TestMethod]
        public void TheRowsShowTheReadingsOfTheOverlay()
        {
            var entry = new OverlayEntryWrapper("Framerate") { GroupName = "A", ShowOnOverlay = true, ShowOnOverlayIsEnabled = true, IsNumeric = true, Value = 0.0 };
            var copy = entry.Clone();
            copy.Value = 60.0;
            _overlay.SetupGet(service => service.CurrentOverlayEntries).Returns(new[] { copy });
            var viewModel = CreateViewModel(EOverlayRenderer.HookFree);

            viewModel.OverlayEntries.Add(entry);
            Pump();

            Assert.AreEqual("60", viewModel.RowEditor.Items.OfType<OverlayRowItem>().Single().Values[0].ValueText);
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
            _overlay.SetupGet(service => service.IsOverlayActiveStream).Returns(_overlayActive);
            var provider = new Mock<IOverlayEntryProvider>();
            provider.Setup(p => p.GetOverlayEntries(false)).Returns(() => Task.FromResult(Array.Empty<IOverlayEntry>()));

            var viewModel = new OverlayViewModel(_overlay.Object, provider.Object, _configuration.Object,
                Mock.Of<IPathService>(), Mock.Of<ISensorService>(), _rtss.Object, Mock.Of<IThreadAffinityController>(),
                Mock.Of<IOnlineMetricService>(), new OverlayTemplateService(Mock.Of<ISensorService>()),
                hookLearnedProfileService: null, hookOverlayStatusService: null, captureManager: _captureManager);
            Pump();
            viewModel.PropertyChanged += (_, args) => _raised.Add(args.PropertyName);
            return viewModel;
        }
    }
}
