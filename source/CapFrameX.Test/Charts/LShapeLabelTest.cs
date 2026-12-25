using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;
using CapFrameX.ViewModel;
using LiveCharts;
using LiveCharts.Defaults;
using LiveCharts.Dtos;
using LiveCharts.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Point = System.Windows.Point;

namespace CapFrameX.Test.Charts
{
    /// <summary>
    /// The labels of the L-shape chart: 14 percentiles, four of them between 99.5 and 99.95 %.
    /// </summary>
    [STATestClass]
    public class LShapeLabelTest
    {
        [TestMethod]
        [DataRow(ELShapeMetrics.Frametimes, 1100, "99,99.9,95,90")]
        [DataRow(ELShapeMetrics.Frametimes, 500, "99,95,90")]
        [DataRow(ELShapeMetrics.FPS, 1100, "1,0.1,5,10")]
        [DataRow(ELShapeMetrics.FPS, 500, "1,5,10")]
        public void NoLabelCoversAnother(ELShapeMetrics metric, int width, string expected)
        {
            var labels = ShownLabels(metric, width);

            for (int i = 0; i < labels.Count; i++)
                foreach (var other in labels.Skip(i + 1))
                    Assert.IsFalse(labels[i].Area.IntersectsWith(other.Area), $"{labels[i].Text} covers {other.Text}.");
            foreach (string percentile in expected.Split(','))
                Assert.IsTrue(labels.Any(label => label.Text.StartsWith(percentile + "%", StringComparison.Ordinal)),
                    $"{percentile} is missing in {string.Join(" | ", labels.Select(label => label.Text))}");
        }

        private static List<(string Text, Rect Area)> ShownLabels(ELShapeMetrics metric, int width)
        {
            var points = new FrametimeAnalyzer().GetLShapeQuantiles(metric)
                .Select(percentile => new ObservablePoint(percentile, 16.6 + Math.Max(percentile, 100 - percentile) / 50));
            var chart = new CartesianChart
            {
                DisableAnimations = true,
                IsMocked = true,
                Series = new SeriesCollection
                {
                    new LineSeries
                    {
                        Values = new ChartValues<ObservablePoint>(points),
                        FontSize = 11,
                        PointGeometrySize = 5,
                        DataLabels = true,
                        LabelPriority = point => DataViewModel.GetLShapeLabelPriority(point.X),
                        LabelPoint = point => string.Format(CultureInfo.InvariantCulture, "{0}%, {1:0.0} ms", point.X, point.Y)
                    }
                }
            };
            chart.AxisX.Add(new Axis());
            chart.AxisY.Add(new Axis());
            chart.Model.ControlSize = new CoreSize(width, 300);
            chart.Model.Updater.Run(false, true);
            // The labels get their size here, as in a chart on the screen.
            chart.Measure(new Size(width, 300));
            chart.Arrange(new Rect(0, 0, width, 300));
            chart.UpdateLayout();
            chart.Model.Updater.Run(false, true);

            return Descendants(chart).OfType<ContentControl>()
                .Where(label => label.Content is DataLabelViewModel && label.Visibility == Visibility.Visible)
                .Select(label =>
                {
                    label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    return (((DataLabelViewModel)label.Content).FormattedText,
                        new Rect(new Point(Canvas.GetLeft(label), Canvas.GetTop(label)), label.DesiredSize));
                })
                .ToList();
        }

        private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
            => LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()
                .SelectMany(child => Descendants(child).Prepend(child));
    }
}
