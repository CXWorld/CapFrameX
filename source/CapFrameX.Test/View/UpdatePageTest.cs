using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Update;
using CapFrameX.ViewModel;
using MaterialDesignThemes.Wpf;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Subjects;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The update page of the settings says whether the update server can be reached and names the other
    /// download pages when it cannot.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class UpdatePageTest
    {
        // The width the settings popup leaves its pages.
        private const double PageWidth = 960 - 204;

        [TestMethod]
        public void UnreachableServer_ShowsTheOtherDownloadPages()
        {
            var page = Page(false, EUpdateState.Failed);

            Assert.AreEqual(Visibility.Visible, Part(page, "OtherDownloadPages").Visibility);
            Assert.AreEqual(PackIconKind.AlertCircle, StateIcon(page).Kind);
            var buttons = RenderedView.Descendants<Button>(Part(page, "OtherDownloadPages")).ToList();
            CollectionAssert.AreEqual(new[] { UpdateViewModel.GitHubDownloadUrl, UpdateViewModel.WebsiteDownloadUrl },
                buttons.Select(button => button.CommandParameter).ToList());
            Assert.IsTrue(buttons.All(button => button.IsEnabled && button.Command != null && button.ActualHeight > 0));
            // The brand blue cannot be read on the dark box.
            page.Resources["Cx.Brush.OutlinedAction.Foreground"] = Brushes.Lime;
            Assert.IsTrue(buttons.All(button => button.Foreground == Brushes.Lime && button.BorderBrush == Brushes.Lime));
        }

        [TestMethod]
        public void ReachableServer_IsShownWithoutThem()
        {
            var page = Page(true, EUpdateState.UpToDate);

            Assert.AreEqual(Visibility.Collapsed, Part(page, "OtherDownloadPages").Visibility);
            Assert.AreEqual(Visibility.Visible, Part(page, "UpdateServerState").Visibility);
            Assert.AreEqual(PackIconKind.CheckCircle, StateIcon(page).Kind);
        }

        [TestMethod]
        public void UnaskedServer_HasNoState()
            => Assert.AreEqual(Visibility.Collapsed, Part(Page(null, EUpdateState.Unknown), "UpdateServerState").Visibility);

        [TestMethod]
        public void EveryLanguage_FitsBesideTheTitleAndOnTheButtons()
        {
            foreach (string language in Languages())
            {
                var page = Page(false, EUpdateState.Failed);
                var state = Part(page, "UpdateServerState");
                var title = RenderedView.Descendants<TextBlock>((DependencyObject)state.Parent).Single(text => ReferenceEquals(text.Parent, state.Parent));

                Assert.IsLessThanOrEqualTo(state.TranslatePoint(new Point(), page).X, title.TranslatePoint(new Point(title.DesiredSize.Width, 0), page).X, language);
                Assert.IsLessThan(20, state.ActualHeight, $"{language}: the state takes one line.");
                foreach (var button in RenderedView.Descendants<Button>(Part(page, "OtherDownloadPages")))
                {
                    var text = RenderedView.Descendants<TextBlock>(button).Single();
                    Assert.IsLessThan(button.ActualWidth, RenderedView.TextWidth(text.Text, text.FontSize) + 32, text.Text);
                }
            }
        }

        /// <summary>Every language of the interface in turn, and the former one at the end.</summary>
        private static IEnumerable<string> Languages()
        {
            string previous = CxLang.Instance.UiLanguage;
            try
            {
                foreach (var language in CxLang.Instance.Languages.ToList())
                {
                    CxLang.Instance.SetUiLanguage(language.Code);
                    yield return language.Code;
                }
            }
            finally
            {
                CxLang.Instance.SetUiLanguage(previous);
            }
        }

        private static FrameworkElement Page(bool? isReachable, EUpdateState state)
        {
            var root = (Grid)RenderedView.Load("ColorbarView.xaml", 1600, 60);
            var popup = (PopupBox)root.FindName("OptionsPopupBox");
            var pages = Logical((DependencyObject)popup.PopupContent).OfType<ContentPresenter>().Single(presenter => presenter.Resources.Contains("UpdateContent"));
            var page = new ContentPresenter
            {
                Content = new { UpdateViewModel = ViewModel(isReachable, state) },
                ContentTemplate = (DataTemplate)pages.Resources["UpdateContent"],
                Width = PageWidth
            };
            root.Children.Add(page);
            root.Measure(new Size(1600, 900));
            root.Arrange(new Rect(0, 0, 1600, 900));
            root.UpdateLayout();
            root.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            return page;
        }

        private static UpdateViewModel ViewModel(bool? isReachable, EUpdateState state)
        {
            var message = state == EUpdateState.Failed ? new LocalizedText("UpdateViewModel_TheUpdateServerCouldNotBeReached") : null;
            var service = new Mock<IUpdateService>();
            service.SetupGet(updates => updates.IsConfigured).Returns(true);
            service.SetupGet(updates => updates.IsServerReachable).Returns(isReachable);
            service.SetupGet(updates => updates.StatusStream).Returns(new BehaviorSubject<UpdateStatus>(new UpdateStatus(state, localizedMessage: message)));
            service.SetupGet(updates => updates.AvailablePackages).Returns(Array.Empty<UpdatePackageInfo>());
            service.SetupGet(updates => updates.MinimumRollbackVersion).Returns(new Version(1, 9, 0, 0));
            var versions = new Mock<IAppVersionProvider>();
            versions.Setup(provider => provider.GetAppVersion()).Returns(new Version(1, 9, 4, 0));
            return new UpdateViewModel(service.Object, Mock.Of<IAppConfiguration>(), versions.Object, Mock.Of<ILogger<UpdateViewModel>>(), () => false);
        }

        private static FrameworkElement Part(FrameworkElement page, string name)
            => RenderedView.Descendants<FrameworkElement>(page).Single(element => element.Name == name);

        private static PackIcon StateIcon(FrameworkElement page)
            => RenderedView.Descendants<PackIcon>(Part(page, "UpdateServerState")).Single();

        private static IEnumerable<DependencyObject> Logical(DependencyObject element)
            => LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>().SelectMany(Logical).Prepend(element);
    }
}
