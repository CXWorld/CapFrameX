using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using CapFrameX.Contracts.Localization;
using CapFrameX.Test.Localization;
using CapFrameX.View.Controls;
using LiveCharts;
using LiveCharts.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The statistics card of Analysis at the smallest window, about 345 px wide.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class DataViewLayoutTest
    {
        private const double PageWidth = 810;
        private const double PageHeight = 560;

        [TestMethod]
        public void SensorData_ShowsAllColumnsWithoutScrolling()
        {
            var page = LoadPage();
            var tabs = StatisticsTabs(page);
            var sensorData = tabs.Items.OfType<TabItem>().Single(tab => tab.Name == "SensorDataTab");
            sensorData.IsEnabled = true;
            tabs.SelectedItem = sensorData;
            page.UpdateLayout();
            WaitForLayout();

            var table = (DataGrid)sensorData.Content;
            Assert.IsGreaterThan(200, table.ActualWidth);
            Assert.IsLessThanOrEqualTo(table.ActualWidth, table.Columns.Sum(column => column.ActualWidth));
            // "CPU max thread load (%)" with its padding, and the scroll bar a longer table gets.
            Assert.IsGreaterThanOrEqualTo(157 + 17, table.Columns[0].ActualWidth);
        }

        // The card of its own that a wide window shows.
        [TestMethod]
        [DataRow("en")]
        [DataRow("de")]
        [DataRow("es")]
        [DataRow("pt")]
        [DataRow("ru")]
        [DataRow("ko")]
        [DataRow("zh")]
        public void SecondSensorTable_ShowsItsHeadersInFull(string language)
        {
            using var subscriptions = new CxLangSubscriptions();
            string previous = CxLang.Instance.UiLanguage;
            try
            {
                CxLang.Instance.SetUiLanguage(language);
                var page = RenderedView.Load("DataView.xaml", 1700, PageHeight);
                var card = RenderedView.Descendants<Grid>(page).Single(grid => grid.Name == "SecondSensorTab");
                var headers = RenderedView.Descendants<DataGridColumnHeader>(card).Where(header => header.Column != null).ToList();

                Assert.HasCount(4, headers);
                foreach (var header in headers)
                    Assert.IsLessThanOrEqualTo(header.Column.ActualWidth, header.Padding.Left + header.Padding.Right
                        + RenderedView.TextWidth((string)header.Content, header.FontSize), (string)header.Content);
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
        public void StutteringPie_FitsBesideItsLegend(string language)
        {
            string previous = CxLang.Instance.UiLanguage;
            Window window = null;
            try
            {
                CxLang.Instance.SetUiLanguage(language);
                var page = LoadPage();
                window = new Window { Content = page, Left = -5000, Top = 0, Width = PageWidth, Height = PageHeight, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                var tabs = StatisticsTabs(page);
                var chart = RenderedView.Descendants<PieChart>(tabs).Single();
                chart.DisableAnimations = true;
                chart.Series = [Slice("DataViewModel_Smooth01", "1164.43", 99.6), Slice("DataViewModel_LowFPS01", "0.25", 0.2), Slice("DataViewModel_Stuttering01", "0.33", 0.2)];
                WaitForLayout();

                var slices = RenderedView.Descendants<System.Windows.Shapes.Shape>(chart).Where(shape => shape.GetType().Name == "PieSlice").ToList();
                Assert.HasCount(3, slices);
                double right = slices.Max(slice => slice.TransformToAncestor(tabs).TransformBounds(slice.RenderedGeometry.Bounds).Right);
                Assert.IsLessThanOrEqualTo(tabs.ActualWidth, right);
            }
            finally
            {
                window?.Close();
                CxLang.Instance.SetUiLanguage(previous);
            }
        }

        [TestMethod]
        public void GpuBusyDeviation_HasTheTextColorOfTheTheme()
        {
            var page = LoadPage();
            var graphs = RenderedView.Descendants<TabControl>(page).Single(tabs => tabs.Name == "GraphTab");
            var texts = ((StackPanel)TabHeaderPanel.GetTrailing(graphs)).Children.OfType<TextBlock>().ToList();

            Assert.HasCount(3, texts);
            foreach (var text in texts)
                Assert.AreSame(page.FindResource("MaterialDesign.Brush.Foreground"), text.Foreground);
        }

        private static PieSeries Slice(string key, string seconds, double percent)
            => new() { Title = CxLang.Format(key, seconds, percent), Values = new ChartValues<double> { percent } };

        private static TabControl StatisticsTabs(FrameworkElement page)
            => RenderedView.Descendants<TabControl>(page).Single(tabs => tabs.Name == "StatisticsTabControl");

        // The code-behind hides the second cards when the window is narrow.
        private static FrameworkElement LoadPage()
        {
            var page = RenderedView.Load("DataView.xaml", PageWidth, PageHeight);
            foreach (var card in RenderedView.Descendants<Grid>(page).Where(grid => grid.Name is "SecondSensorTab" or "SecondThresholdTab"))
                card.Visibility = Visibility.Collapsed;
            page.UpdateLayout();
            return page;
        }

        private static void WaitForLayout()
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(700), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
            Dispatcher.PushFrame(frame);
            timer.Stop();
        }
    }
}
