using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    [STATestClass]
    [DoNotParallelize]
    public class ComparisonViewLayoutTest
    {
        [TestMethod]
        public void DistributionChart_FillsItsTab()
        {
            var grid = DistributionGrid(out _);

            Assert.IsGreaterThan(300, grid.ActualHeight);
            Assert.IsGreaterThan(grid.ActualHeight * 0.9, Chart(grid).ActualHeight);
        }

        [TestMethod]
        public void RangeSlider_StandsBelowTheDistributionChart()
        {
            var grid = DistributionGrid(out var page);
            var slider = grid.Children.OfType<Grid>().Single();
            slider.Visibility = Visibility.Visible;
            page.UpdateLayout();

            var chart = Chart(grid);
            Assert.IsGreaterThan(300, chart.ActualHeight);
            Assert.IsGreaterThanOrEqualTo(chart.TranslatePoint(new Point(0, chart.ActualHeight), grid).Y, slider.TranslatePoint(new Point(), grid).Y);
        }

        private static Grid DistributionGrid(out FrameworkElement page)
        {
            page = RenderedView.Load("ComparisonView.xaml", 1070, 780);
            var tabs = RenderedView.Descendants<TabControl>(page).First();
            var distribution = tabs.Items.OfType<TabItem>().Single(tab => tab.Content is Grid { Name: "DistributionGrid" });
            tabs.SelectedItem = distribution;
            page.UpdateLayout();
            return (Grid)distribution.Content;
        }

        private static FrameworkElement Chart(Grid grid)
            => grid.Children.OfType<FrameworkElement>().Single(child => child.GetType().Name == "PlotViewCustomZoom");
    }
}
