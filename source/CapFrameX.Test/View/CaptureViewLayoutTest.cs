using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml.Linq;
using CapFrameX.Contracts.Localization;
using CapFrameX.Overlay;
using CapFrameX.Test.Localization;
using MaterialDesignThemes.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The Capture page has text fields and lists side by side. They stand on one line and start at
    /// one height, although the two controls differ in size.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class CaptureViewLayoutTest
    {
        private const double ArrowWidth = 24;

        [TestMethod]
        [DataRow("Capture hotkey", "Hotkey sound")]
        [DataRow("Number of runs", "Reset run history")]
        [DataRow("Outlier metric", "Outlier percentage")]
        public void FieldsOfOneRow_StandOnOneLine(string first, string second)
        {
            var page = RenderedView.Load("CaptureView.xaml", 1070, 780);
            var left = Field(page, first);
            var right = Field(page, second);

            Assert.AreEqual(BottomOf(left, page), BottomOf(right, page), 0.5, $"\"{first}\" and \"{second}\" end at different heights.");
            Assert.AreEqual(left.FontSize, right.FontSize, $"\"{first}\" and \"{second}\" differ in text size.");
        }

        [TestMethod]
        public void BothColumns_StartAtOneHeight()
        {
            var page = RenderedView.Load("CaptureView.xaml", 1070, 780);
            var tab = RenderedView.Descendants<Border>(RenderedView.Descendants<TabItem>(page).First()).First(border => border.CornerRadius.TopLeft > 0);

            Assert.AreEqual(tab.TranslatePoint(new Point(), page).Y, TopOfCard(page, "Running processes"), 0.5);
        }

        [TestMethod]
        [DataRow(0)]
        [DataRow(1)]
        public void SmallestWindow_NeedsNoScrollBar(int tab)
        {
            var page = RenderedView.Load("CaptureView.xaml", SmallestPageWidth(), 543);
            RenderedView.Descendants<TabControl>(page).Single().SelectedIndex = tab;
            // The state in Spanish and German takes three lines.
            RenderedView.Descendants<TextBlock>(page).Single(text => text.FontSize == 16 && text.TextWrapping == TextWrapping.Wrap).Text = "1\n2\n3";
            page.UpdateLayout();

            var scroll = RenderedView.Descendants<ScrollViewer>(page).First();
            Assert.AreEqual(0, scroll.ScrollableHeight, 0.5);
            Assert.AreEqual(0, scroll.ScrollableWidth, 0.5);
        }

        [TestMethod]
        [DataRow("Process ignore list")]
        [DataRow("Capture settings")]
        [DataRow("Run history")]
        public void CardTitles_StandAtOneHeight(string title)
        {
            var page = RenderedView.Load("CaptureView.xaml", 1070, 780);

            Assert.AreEqual(TitleInCard(page, "Running processes"), TitleInCard(page, title), 0.5);
        }

        [TestMethod]
        public void CaptureSettings_KeepTheirHeightInBothTabs()
        {
            var page = RenderedView.Load("CaptureView.xaml", 1070, 780);
            double runHistory = Card(page, "Capture settings").ActualHeight;
            RenderedView.Descendants<TabControl>(page).Single().SelectedIndex = 1;
            page.UpdateLayout();

            Assert.AreEqual(runHistory, Card(page, "Capture settings").ActualHeight, 0.5);
        }

        [TestMethod]
        [DataRow("en")]
        [DataRow("de")]
        [DataRow("es")]
        [DataRow("pt")]
        [DataRow("ru")]
        [DataRow("ko")]
        [DataRow("zh")]
        public void TitlesAndOutlierHandling_AreShownInFull(string language)
        {
            using var subscriptions = new CxLangSubscriptions();
            string previous = CxLang.Instance.UiLanguage;
            try
            {
                CxLang.Instance.SetUiLanguage(language);
                var page = RenderedView.Load("CaptureView.xaml", 1070, 780);
                foreach (var field in RenderedView.Descendants<Control>(page).Where(field => field is TextBox or ComboBox && field.ActualWidth > 0 && HintAssist.GetHint(field) is string))
                {
                    string title = (string)HintAssist.GetHint(field);
                    Assert.IsLessThanOrEqualTo(field.ActualWidth + 0.5, RenderedView.TextWidth(title, field.FontSize * HintAssist.GetFloatingScale(field)), title);
                }

                var handling = (ComboBox)Field(page, CxLang.T("CaptureView_OutlierHandling"));
                foreach (var value in Enum.GetValues<EOutlierHandling>().Select(value => CxLang.TranslateEnum(value)))
                    Assert.IsLessThanOrEqualTo(handling.ActualWidth - ArrowWidth, RenderedView.TextWidth(value, handling.FontSize), value);
            }
            finally
            {
                CxLang.Instance.SetUiLanguage(previous);
            }
        }

        [TestMethod]
        [DataRow("en")]
        [DataRow("de")]
        [DataRow("es")]
        [DataRow("pt")]
        [DataRow("ru")]
        [DataRow("ko")]
        [DataRow("zh")]
        public void TheReasonForMissingFrames_StandsAboveTheButtonThatEndsIt(string language)
        {
            using var subscriptions = new CxLangSubscriptions();
            string previous = CxLang.Instance.UiLanguage;
            try
            {
                CxLang.Instance.SetUiLanguage(language);
                var page = RenderedView.Load("CaptureView.xaml", 1070, 780);
                var button = RenderedView.Descendants<Button>(page).Single(element => element.Name == "EndBlockingSessionButton");
                double cards = Card(page, CxLang.T("CaptureView_ProcessIgnoreList")).TranslatePoint(new Point(), page).X;
                Assert.IsFalse(button.IsVisible || button.ActualHeight > 0, "The button is there without a blockade.");

                page.DataContext = new
                {
                    IsFrameDeliveryBlocked = true,
                    CaptureStateInfo = CxLang.Format("CaptureViewModel_FramesBlockedByServiceOf0", "Energy Server Service queencreek")
                };
                page.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                page.UpdateLayout();

                var reason = RenderedView.Descendants<TextBlock>(page).Single(text => text.Text.Contains("queencreek"));
                Assert.IsGreaterThan(0, button.ActualHeight);
                Assert.IsGreaterThanOrEqualTo(BottomOf(reason, page), button.TranslatePoint(new Point(), page).Y);
                Assert.AreEqual(cards, Card(page, CxLang.T("CaptureView_ProcessIgnoreList")).TranslatePoint(new Point(), page).X, 0.5, "The reason moves the cards.");
                Assert.IsLessThanOrEqualTo(4 * reason.FontSize * 1.5, reason.ActualHeight, "The reason takes more than four lines.");
                Assert.AreEqual(0, RenderedView.Descendants<ScrollViewer>(page).First().ScrollableHeight, 0.5);
            }
            finally
            {
                CxLang.Instance.SetUiLanguage(previous);
            }
        }

        private static Control Field(FrameworkElement page, string hint)
            => RenderedView.Descendants<Control>(page).First(field => field is TextBox or ComboBox && hint.Equals(HintAssist.GetHint(field)));

        private static double BottomOf(FrameworkElement element, FrameworkElement page)
            => element.TranslatePoint(new Point(0, element.ActualHeight), page).Y;

        private static double TopOfCard(FrameworkElement page, string title)
            => Card(page, title).TranslatePoint(new Point(), page).Y;

        // Beside the record list at its default width; the window leaves the pages at least as much.
        private static double SmallestPageWidth()
        {
            var shell = RenderedView.Source("CapFrameX", "Shell.xaml");
            double page = (double)shell.Descendants().Single(element => (string)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "RightColumn").Attribute("MinWidth");
            double window = (double)shell.Attribute("MinWidth");
            Assert.AreEqual(424, window - page, "The window does not leave the pages their smallest width.");
            Assert.IsLessThan(1280, window, "The window does not fit a 1920x1080 display at 150 %.");
            return page;
        }

        private static double TitleInCard(FrameworkElement page, string title)
        {
            var card = Card(page, title);
            var text = RenderedView.Descendants<TextBlock>(card).First(block => block.Text == title);
            return text.TranslatePoint(new Point(0, text.ActualHeight / 2), card).Y;
        }

        private static Border Card(FrameworkElement page, string title)
            => RenderedView.Descendants<Border>(page).Last(border => border.CornerRadius.TopLeft == 6
                && RenderedView.Descendants<TextBlock>(border).Any(text => text.Text == title));
    }
}
