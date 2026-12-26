using System.Linq;
using System.Windows;
using System.Windows.Controls;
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
        [TestMethod]
        [DataRow("Capture hotkey", "Hotkey sound")]
        [DataRow("Number of runs", "Reset run history")]
        [DataRow("Outlier handling", "Outlier metric")]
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
        public void CaptureSettings_KeepTheirHeightInBothTabs()
        {
            var page = RenderedView.Load("CaptureView.xaml", 1070, 780);
            double runHistory = Card(page, "Capture settings").ActualHeight;
            RenderedView.Descendants<TabControl>(page).Single().SelectedIndex = 1;
            page.UpdateLayout();

            Assert.AreEqual(runHistory, Card(page, "Capture settings").ActualHeight, 0.5);
        }

        private static Control Field(FrameworkElement page, string hint)
            => RenderedView.Descendants<Control>(page).First(field => field is TextBox or ComboBox && hint.Equals(HintAssist.GetHint(field)));

        private static double BottomOf(FrameworkElement element, FrameworkElement page)
            => element.TranslatePoint(new Point(0, element.ActualHeight), page).Y;

        private static double TopOfCard(FrameworkElement page, string title)
            => Card(page, title).TranslatePoint(new Point(), page).Y;

        private static Border Card(FrameworkElement page, string title)
            => RenderedView.Descendants<Border>(page).Last(border => border.CornerRadius.TopLeft == 6
                && RenderedView.Descendants<TextBlock>(border).Any(text => text.Text == title));
    }
}
