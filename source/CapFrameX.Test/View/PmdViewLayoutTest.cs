using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CapFrameX.Contracts.Localization;
using CapFrameX.Test.Localization;
using MaterialDesignThemes.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    [STATestClass]
    [DoNotParallelize]
    public class PmdViewLayoutTest
    {
        [TestMethod]
        [DataRow("GPU total power")]
        [DataRow("System power")]
        public void WarningIcon_StandsOnTheLineOfTheTitle(string title)
        {
            var page = RenderedView.Load("PmdView.xaml", 1070, 780);
            var box = RenderedView.Descendants<GroupBox>(page).First(group => title.Equals(group.Header));
            var icon = RenderedView.Descendants<PackIcon>(box).Single(item => item.Kind == PackIconKind.Information);
            icon.Visibility = Visibility.Visible;
            page.UpdateLayout();

            var text = RenderedView.Descendants<TextBlock>(box).First(block => block.Text == title);
            Assert.AreEqual(RenderedView.CentreOf(text, page), RenderedView.CentreOf(icon, page), 1);
        }

        [TestMethod]
        [DataRow("en")]
        [DataRow("de")]
        [DataRow("es")]
        [DataRow("pt")]
        [DataRow("ru")]
        [DataRow("ko")]
        [DataRow("zh")]
        public void WarningIcon_KeepsItsDistanceFromTheTitle(string language)
        {
            using var subscriptions = new CxLangSubscriptions();
            string previous = CxLang.Instance.UiLanguage;
            try
            {
                CxLang.Instance.SetUiLanguage(language);
                var page = RenderedView.Load("PmdView.xaml", 1070, 780);
                foreach (var icon in RenderedView.Descendants<PackIcon>(page).Where(item => item.Kind == PackIconKind.Information).ToList())
                {
                    icon.Visibility = Visibility.Visible;
                    page.UpdateLayout();
                    var box = RenderedView.Descendants<GroupBox>(page).First(group => RenderedView.Descendants<PackIcon>(group).Contains(icon));
                    var title = RenderedView.Descendants<TextBlock>(box).First(block => box.Header.Equals(block.Text));

                    double gap = icon.TranslatePoint(new Point(), title).X - WidthOfText(title);
                    Assert.IsGreaterThanOrEqualTo(6, gap, title.Text);
                }
            }
            finally
            {
                CxLang.Instance.SetUiLanguage(previous);
            }
        }

        // The block itself fills the box.
        private static double WidthOfText(TextBlock block)
        {
            block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return block.DesiredSize.Width;
        }
    }
}
