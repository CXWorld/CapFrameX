using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Hardware.Controller;
using CapFrameX.Overlay;
using CapFrameX.PresentMonInterface;
using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>
    /// The classic-row text options of the Overlay tab (bold text, text outline) read and write the
    /// settings the renderers follow and tell the view about every change.
    /// </summary>
    [STATestClass]
    public class OverlayViewModelTextStyleTest
    {
        private Mock<IAppConfiguration> _configuration;
        private Mock<IOverlayEntryProvider> _provider;

        [TestMethod]
        public void TheOptionsReadTheSettings()
        {
            var viewModel = CreateViewModel();
            _configuration.Object.OsdBoldText = true;
            _configuration.Object.OsdTextOutline = true;
            _configuration.Object.OsdTextOutlineColor = "FF336699";
            _configuration.Object.OsdTextOutlineWidth = 2;

            Assert.IsTrue(viewModel.OsdBoldText);
            Assert.IsTrue(viewModel.OsdTextOutline);
            Assert.AreEqual("FF336699", viewModel.OsdTextOutlineColor);
            Assert.AreEqual(2, viewModel.OsdTextOutlineWidth);
        }

        [TestMethod]
        public void TheOptionsWriteTheSettingsAndRaisePropertyChanged()
        {
            var viewModel = CreateViewModel();
            var raised = new List<string>();
            viewModel.PropertyChanged += (sender, args) => raised.Add(args.PropertyName);

            viewModel.OsdBoldText = true;
            viewModel.OsdTextOutline = true;
            viewModel.OsdTextOutlineColor = "80FF0000";
            viewModel.OsdTextOutlineWidth = 2;
            viewModel.OsdFramelessGraphs = true;

            Assert.IsTrue(_configuration.Object.OsdFramelessGraphs);
            Assert.IsTrue(_configuration.Object.OsdBoldText);
            Assert.IsTrue(_configuration.Object.OsdTextOutline);
            Assert.AreEqual("80FF0000", _configuration.Object.OsdTextOutlineColor);
            Assert.AreEqual(2, _configuration.Object.OsdTextOutlineWidth);
            CollectionAssert.IsSubsetOf(
                new[]
                {
                    nameof(OverlayViewModel.OsdBoldText),
                    nameof(OverlayViewModel.OsdTextOutline),
                    nameof(OverlayViewModel.OsdTextOutlineColor),
                    nameof(OverlayViewModel.OsdTextOutlineWidth),
                    nameof(OverlayViewModel.OsdFramelessGraphs)
                },
                raised);
        }

        [TestMethod]
        public void TheOutlineWidthOffersOneAndTwoPixels()
        {
            var viewModel = CreateViewModel();

            CollectionAssert.AreEqual(new[] { 1, 2 }, viewModel.OsdTextOutlineWidths.ToArray());
        }

        // The color picker's converter throws on text that is no color.
        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("red")]
        [DataRow("#FF000000")]
        [DataRow("FF00")]
        public void AnOutlineColorThatIsNoColorShowsOpaqueBlack(string stored)
        {
            var viewModel = CreateViewModel();
            _configuration.Object.OsdTextOutlineColor = stored;

            Assert.AreEqual("FF000000", viewModel.OsdTextOutlineColor);
        }

        // A hand-edited width outside the list would leave the combo box without a selection.
        [TestMethod]
        public void AWidthOutsideTheListShowsAndStoresTheNearestOne()
        {
            var viewModel = CreateViewModel();

            _configuration.Object.OsdTextOutlineWidth = 5;
            Assert.AreEqual(2, viewModel.OsdTextOutlineWidth);
            _configuration.Object.OsdTextOutlineWidth = 0;
            Assert.AreEqual(1, viewModel.OsdTextOutlineWidth);

            viewModel.OsdTextOutlineWidth = 9;
            Assert.AreEqual(2, _configuration.Object.OsdTextOutlineWidth);
        }

        // One switch for the units of every entry; an entry keeps its own choice in its format options.
        [TestMethod]
        public void SmallUnitsShowAndSetTheChoiceOfEveryEntry()
        {
            var viewModel = CreateViewModel();
            Assert.AreEqual(false, viewModel.SmallUnits, "Without entries nothing is checked.");
            var first = new OverlayEntryWrapper("First");
            var second = new OverlayEntryWrapper("Second");
            viewModel.OverlayEntries.Add(first);
            viewModel.OverlayEntries.Add(second);
            Assert.AreEqual(false, viewModel.SmallUnits);

            viewModel.SmallUnits = true;
            Assert.IsTrue(first.UnitSuperscript && second.UnitSuperscript);
            Assert.AreEqual(true, viewModel.SmallUnits);
            Assert.IsTrue(viewModel.SaveButtonIsEnable, "The profile has to be saved.");
            _provider.Verify(provider => provider.MarkPendingChanges(), Times.AtLeastOnce());

            second.UnitSuperscript = false;
            Assert.IsNull(viewModel.SmallUnits, "Entries that differ are neither on nor off.");

            // The check box turns "mixed" into "off" on a click; the click means "all".
            viewModel.SmallUnits = false;
            Assert.IsTrue(first.UnitSuperscript && second.UnitSuperscript);

            viewModel.SmallUnits = false;
            Assert.IsFalse(first.UnitSuperscript || second.UnitSuperscript);
        }

        [TestMethod]
        public void SmallUnitsFollowAnEditedEntryAndAReloadedProfile()
        {
            var viewModel = CreateViewModel();
            var raised = new List<string>();
            viewModel.PropertyChanged += (sender, args) => raised.Add(args.PropertyName);

            var entry = new OverlayEntryWrapper("First");
            viewModel.OverlayEntries.Add(entry);
            CollectionAssert.Contains(raised, nameof(OverlayViewModel.SmallUnits));

            viewModel.AttachEntryCallbacks();
            raised.Clear();
            entry.UnitSuperscript = true;
            CollectionAssert.Contains(raised, nameof(OverlayViewModel.SmallUnits));
        }

        private OverlayViewModel CreateViewModel()
        {
            _configuration = new Mock<IAppConfiguration>();
            _configuration.SetupAllProperties();
            _configuration.SetupGet(config => config.OnValueChanged)
                .Returns(Observable.Never<(string key, object value)>());

            var provider = _provider = new Mock<IOverlayEntryProvider>();
            provider.Setup(p => p.GetOverlayEntries(false))
                .Returns(() => Task.FromResult(Array.Empty<IOverlayEntry>()));
            provider.SetupGet(p => p.OverlayEntriesChanged)
                .Returns(Observable.Never<IOverlayEntry[]>());

            return new OverlayViewModel(
                Mock.Of<IOverlayService>(),
                provider.Object,
                _configuration.Object,
                Mock.Of<IPathService>(),
                Mock.Of<ISensorService>(),
                Mock.Of<IRTSSService>(),
                Mock.Of<IThreadAffinityController>(),
                Mock.Of<IOnlineMetricService>(),
                new OverlayTemplateService(Mock.Of<ISensorService>()),
                hookLearnedProfileService: null,
                hookOverlayStatusService: null);
        }
    }
}
