using System.Collections.Generic;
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
    public class AggregationViewLayoutTest
    {
        private const double ArrowWidth = 24;

        [TestMethod]
        [DataRow(543, 0)]
        [DataRow(780, 275)]
        public void SettingsAndResult_AreShownWithoutScrolling(double height, double tableHeight)
        {
            var page = RenderedView.Load("AggregationView.xaml", 840, height);
            // The note about records of another game.
            ((UIElement)RenderedView.Descendants<PackIcon>(page).Single(icon => icon.Kind == PackIconKind.AlertCircleOutline).Parent).Visibility = Visibility.Collapsed;
            page.UpdateLayout();

            Assert.AreEqual(0, RenderedView.Descendants<ScrollViewer>(page).First().ScrollableHeight, 0.5);
            Assert.IsGreaterThanOrEqualTo(tableHeight, RenderedView.Descendants<DataGrid>(page).Single().ActualHeight);
        }

        [TestMethod]
        public void Buttons_FollowTheSettingsTheyUse()
        {
            var page = RenderedView.Load("AggregationView.xaml", 840, 780);
            var buttons = Buttons(page);
            Assert.HasCount(3, buttons);

            double lastSetting = Lists(page).Max(list => Bottom(list, page));
            foreach (var button in buttons)
                Assert.AreEqual(lastSetting, Bottom(button, page), 0.5);
        }

        // Both do the same. Excluding the outliers must not take the place of "Aggregate" when one appears.
        [TestMethod]
        public void IncludingOutliers_StandsWhereAggregateStood()
        {
            var page = RenderedView.Load("AggregationView.xaml", 840, 780);
            double aggregate = Left(Button(page, "AggregationView_Aggregate"), page);
            double thirdMetric = Left(Lists(page).Single(list => HintAssist.GetHint(list) is "Third metric"), page);

            Assert.AreEqual(aggregate, Left(Button(page, "AggregationView_AggregateIncludingOutliers"), page), 0.5);
            Assert.AreEqual(thirdMetric, Left(Button(page, "AggregationView_AggregateExcludingOutliers"), page), 0.5);
        }

        [TestMethod]
        [DataRow("en")]
        [DataRow("de")]
        [DataRow("es")]
        [DataRow("pt")]
        [DataRow("ru")]
        [DataRow("ko")]
        [DataRow("zh")]
        public void OutlierSettings_AreShownInFull(string language)
        {
            using var subscriptions = new CxLangSubscriptions();
            string previous = CxLang.Instance.UiLanguage;
            try
            {
                CxLang.Instance.SetUiLanguage(language);
                var page = RenderedView.Load("AggregationView.xaml", 840, 780);
                foreach (var list in Lists(page))
                {
                    string title = (string)HintAssist.GetHint(list);
                    Assert.IsLessThanOrEqualTo(list.ActualWidth, RenderedView.TextWidth(title, list.FontSize * HintAssist.GetFloatingScale(list)), title);
                }

                var metric = Lists(page).Single(list => CxLang.T("AggregationView_OutlierMetric").Equals(HintAssist.GetHint(list)));
                foreach (string value in new[] { "RelatedMetric_Average", "RelatedMetric_Second", "RelatedMetric_Third" }.Select(key => CxLang.T(key)))
                    Assert.IsLessThanOrEqualTo(metric.ActualWidth - ArrowWidth, RenderedView.TextWidth(value, metric.FontSize), value);
            }
            finally
            {
                CxLang.Instance.SetUiLanguage(previous);
            }
        }

        private static List<ComboBox> Lists(FrameworkElement page)
            => [.. RenderedView.Descendants<ComboBox>(page)];

        private static List<Button> Buttons(FrameworkElement page)
            => [.. RenderedView.Descendants<Button>(page).Where(button => button.Height == 45)];

        private static Button Button(FrameworkElement page, string key)
            => Buttons(page).Single(button => RenderedView.Descendants<TextBlock>(button).Any(block => block.Text == CxLang.T(key)));

        private static double Left(FrameworkElement element, FrameworkElement page)
            => element.TranslatePoint(new Point(), page).X;

        private static double Bottom(FrameworkElement element, FrameworkElement page)
            => element.TranslatePoint(new Point(0, element.ActualHeight), page).Y;
    }
}
