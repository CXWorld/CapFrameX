using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MaterialDesignThemes.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    [STATestClass]
    [DoNotParallelize]
    public class SensorViewLayoutTest
    {
        [TestMethod]
        public void RoundButtons_AreBlueLikeOnTheOtherPages()
        {
            var page = RenderedView.Load("SensorView.xaml", 1070, 780);
            var buttons = RenderedView.Descendants<Button>(page).Where(button => button.Content is PackIcon && button.ActualWidth == 28).ToList();

            Assert.HasCount(4, buttons);
            foreach (var button in buttons)
            {
                Assert.AreEqual((Color)ColorConverter.ConvertFromString("#0271F9"), ((SolidColorBrush)button.Background).Color);
                Assert.AreEqual(Colors.White, ((SolidColorBrush)button.Foreground).Color);
            }
        }

        [TestMethod]
        public void LogSensors_StandsOnTheLineOfThePollingPeriod()
        {
            var page = RenderedView.Load("SensorView.xaml", 1070, 780);
            var period = List(page, "Sensor polling [ms]");
            period.ItemsSource = new[] { 250 };
            period.SelectedIndex = 0;
            page.UpdateLayout();

            Assert.AreEqual(RenderedView.CentreOf(Text(period, "250"), page), RenderedView.CentreOf(Text(page, "Log sensors"), page), 1);
        }

        [TestMethod]
        [DataRow(800, 560)]
        [DataRow(1070, 780)]
        public void EvaluationList_KeepsItsDistanceFromTheButton(double width, double height)
        {
            var page = RenderedView.Load("SensorView.xaml", width, height);
            var list = List(page, "Evaluation");
            var button = RenderedView.Descendants<Button>(page).Single(item => item.Width == 150);

            double gap = list.TranslatePoint(new Point(), page).X - button.TranslatePoint(new Point(button.ActualWidth, 0), page).X;
            Assert.IsGreaterThanOrEqualTo(20, gap);
        }

        // The cards of Capture, Aggregation and Cloud have an icon and a title of 14.
        [TestMethod]
        public void CardTitles_LookLikeOnTheOtherPages()
        {
            var page = RenderedView.Load("SensorView.xaml", 1070, 780);

            var title = Text(page, "Sensor items");
            Assert.AreEqual(14, title.FontSize);
            Assert.AreEqual(FontWeights.Medium, title.FontWeight);
            foreach (var kind in new[] { PackIconKind.FormatListChecks, PackIconKind.ChartBoxOutline })
            {
                var icon = RenderedView.Descendants<PackIcon>(page).Single(item => item.Kind == kind);
                Assert.AreEqual(RenderedView.CentreOf(title, page), RenderedView.CentreOf(icon, page), 1);
            }
        }

        private static ComboBox List(FrameworkElement page, string hint)
            => RenderedView.Descendants<ComboBox>(page).Single(list => hint.Equals(HintAssist.GetHint(list)));

        private static TextBlock Text(DependencyObject root, string text)
            => RenderedView.Descendants<TextBlock>(root).First(block => block.Text == text);
    }
}
