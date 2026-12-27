using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Hardware.Controller;
using CapFrameX.Overlay;
using CapFrameX.PresentMonInterface;
using CapFrameX.Test.Localization;
using CapFrameX.Test.Mocks;
using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Xml.Linq;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>
    /// The list of displays is read again whenever the Overlay page opens. The chosen display was gone
    /// from the box afterwards.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class HookFreeDisplaySelectionTest
    {
        [TestMethod]
        public void OpeningThePage_KeepsTheChosenDisplayInTheBox()
        {
            using var subscriptions = new CxLangSubscriptions();
            var model = CreateViewModel();
            if (model.HookFreeDisplayItemsSource.Count == 0)
                Assert.Inconclusive("This session has no display.");
            var box = ReadDisplaySelector();
            box.DataContext = model;
            Pump();
            int last = model.HookFreeDisplayItemsSource.Count - 1;
            box.SelectedIndex = last;

            model.OnNavigatedTo(null);
            Pump();
            try
            {
                // SelectedItem alone can hold the display while the box shows nothing.
                Assert.AreEqual(last, box.SelectedIndex);
                Assert.AreSame(model.HookFreeDisplayItemsSource[last], box.SelectedItem);
            }
            finally
            {
                model.OnNavigatedFrom(null);
            }
        }

        private static ComboBox ReadDisplaySelector()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName, "CapFrameX.sln")))
                directory = directory.Parent;
            var document = XDocument.Load(Path.Combine(directory.FullName, "source", "CapFrameX.View", "OverlayView.xaml"));
            XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            var selector = document.Descendants(wpf + "ComboBox")
                .Single(box => ((string)box.Attribute("ItemsSource"))?.Contains("HookFreeDisplayItemsSource") == true);
            return (ComboBox)XamlReader.Parse(new XElement(wpf + "ComboBox", selector.Attributes()
                .Where(attribute => attribute.Name == "ItemsSource" || attribute.Name == "SelectedItem")).ToString());
        }

        private static void Pump()
            => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        private static OverlayViewModel CreateViewModel()
        {
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupAllProperties();
            configuration.WireOverlayRenderer(EOverlayRenderer.HookFree);
            configuration.SetupGet(config => config.OnValueChanged).Returns(Observable.Never<(string, object)>());
            var overlay = new Mock<IOverlayService>();
            overlay.SetupGet(service => service.IsOverlayActiveStream).Returns(new BehaviorSubject<bool>(true));
            var rtss = new Mock<IRTSSService>();
            rtss.SetupGet(service => service.IsMissingStream).Returns(Observable.Never<bool>());
            var provider = new Mock<IOverlayEntryProvider>();
            provider.Setup(entries => entries.GetOverlayEntries(false)).Returns(() => Task.FromResult(Array.Empty<IOverlayEntry>()));
            return new OverlayViewModel(overlay.Object, provider.Object, configuration.Object, Mock.Of<IPathService>(),
                Mock.Of<ISensorService>(), rtss.Object, Mock.Of<IThreadAffinityController>(), Mock.Of<IOnlineMetricService>(),
                new OverlayTemplateService(Mock.Of<ISensorService>()),
                hookLearnedProfileService: null, hookOverlayStatusService: null);
        }
    }
}
