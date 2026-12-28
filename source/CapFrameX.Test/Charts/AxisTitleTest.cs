using CapFrameX.Contracts.Localization;
using CapFrameX.Statistics.PlotBuilder;
using CapFrameX.Statistics.PlotBuilder.Contracts;
using LiveCharts;
using LiveCharts.Dtos;
using LiveCharts.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OxyPlot;
using OxyPlot.Wpf;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Axis = LiveCharts.Wpf.Axis;
using LineSeries = LiveCharts.Wpf.LineSeries;

namespace CapFrameX.Test.Charts
{
    /// <summary>
    /// The title of a vertical axis can be read in full in the low charts of the smallest window.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class AxisTitleTest
    {
        private const double Tolerance = 0.5;

        [TestMethod]
        [DataRow(130)]
        [DataRow(145)]
        [DataRow(300)]
        public void LShapeChart_ShowsTheTitleInFull(double height)
        {
            foreach (var (language, title) in Titles("ComparisonViewModel_PresentFrametimeMsLShape",
                "ComparisonViewModel_DisplayTimeMsLShape", "ComparisonViewModel_GPUActiveTimeMs"))
            {
                var (axis, block) = LShapeChart(title, height);

                Assert.AreEqual(title, OnOneLine(block.Text), language);
                double bottom = axis.GetTileTop(), top = bottom - axis.GetLabelSize().Width;
                Assert.IsTrue(top >= -Tolerance && bottom <= height + Tolerance, $"{language}: {top:0.0} to {bottom:0.0} of {height}");
            }
        }

        [TestMethod]
        public void LShapeChart_KeepsAShortTitleOnOneLine()
        {
            var (_, block) = LShapeChart("Frametimes [ms]", 130);

            Assert.AreEqual("Frametimes [ms]", block.Text.TrimEnd());
        }

        [TestMethod]
        [DataRow(EPlotAxis.YAXISFRAMETIMES, "ComparisonViewModel_FrameTimeMs2", 165)]
        [DataRow(EPlotAxis.YAXISFRAMETIMES, "ComparisonViewModel_FrameTimeMs2", 400)]
        [DataRow(EPlotAxis.YAXISDISTRIBUTION, "ComparisonViewModel_FrameTimeDistribution", 165)]
        [DataRow(EPlotAxis.YAXISDISTRIBUTION, "ComparisonViewModel_FrameTimeDistribution", 400)]
        public void AnalysisChart_ShowsTheTitleInFull(EPlotAxis axis, string key, double height)
        {
            foreach (var (language, title) in Titles(key))
            {
                var block = Draw(AnalysisModel(axis, title), height);

                Assert.AreEqual(title, OnOneLine(block.Text), language);
                var bounds = Bounds(block);
                Assert.IsGreaterThanOrEqualTo(LengthOf(block) - Tolerance, bounds.Height, $"{language}: \"{title}\" is cut off.");
                Assert.IsTrue(bounds.Top >= -Tolerance && bounds.Bottom <= height + Tolerance && bounds.Left >= -Tolerance,
                    $"{language}: {bounds} of {height}");
            }
        }

        [TestMethod]
        public void AnalysisChart_PutsTheTitleOnOneLineAgainWithEnoughRoom()
        {
            var model = AnalysisModel(EPlotAxis.YAXISDISTRIBUTION, "Frametime distribution [%]");

            Assert.AreEqual(2, Draw(model, 165).Text.Split('\n').Length);
            Assert.AreEqual(1, Draw(model, 400).Text.Split('\n').Length);
        }

        // How wide WPF draws a title differs by some pixels from PC to PC, so the chart gets lower until the title no longer fits.
        [TestMethod]
        public void AnalysisChart_KeepsATitleSlightlyLongerThanTheAxisOnOneLine()
        {
            var model = AnalysisModel(EPlotAxis.YAXISFRAMETIMES, "Frametime [ms]");
            double height = 300, axis, length;
            do
            {
                length = LengthOf(Draw(model, height));
                axis = model.PlotArea.Height;
            }
            while (!Draw(model, --height).Text.Contains('\n') && height > 60);

            Assert.IsLessThan(length, axis, "It went on two lines although it was shorter than the axis.");
        }

        // The box with the values of a clicked point names the axis.
        [TestMethod]
        public void AnalysisChart_LeavesTheNameOfTheAxisAlone()
        {
            var model = AnalysisModel(EPlotAxis.YAXISDISTRIBUTION, "Frametime distribution [%]");

            Assert.Contains("\n", Draw(model, 165).Text);
            Assert.AreEqual("Frametime distribution [%]", model.Axes.Single().Title);
        }

        [TestMethod]
        public void AnalysisChart_CentresBothLines()
        {
            foreach (var (language, title) in Titles("ComparisonViewModel_FrameTimeDistribution"))
            {
                var block = Draw(AnalysisModel(EPlotAxis.YAXISDISTRIBUTION, title), 145);
                double longest = LengthOf(block);

                foreach (string line in block.Text.Split('\n'))
                {
                    double whole = LengthOf(block, line), text = LengthOf(block, line.Trim());
                    Assert.AreEqual((longest - text) / 2, whole - text, 2.5, $"{language}: \"{line}\"");
                }
            }
        }

        private static (Axis Axis, TextBlock Title) LShapeChart(string title, double height)
        {
            var axis = new Axis { FontSize = 13, Title = title + Environment.NewLine + " " };
            var chart = new CartesianChart
            {
                DisableAnimations = true,
                IsMocked = true,
                Series = [new LineSeries { Values = new ChartValues<double> { 17, 18, 24 } }]
            };
            chart.AxisX.Add(new Axis { FontSize = 13, Title = "Percentiles [%]" });
            chart.AxisY.Add(axis);
            chart.Model.ControlSize = new CoreSize(550, height);
            chart.Model.Updater.Run(false, true);
            chart.Model.Updater.Run(false, true);
            return (axis, ((Canvas)chart.Content).Children.OfType<TextBlock>().Single(block => block.RenderTransform is RotateTransform));
        }

        private static PlotModel AnalysisModel(EPlotAxis axis, string title) => new Builder(axis, title).PlotModel;

        private static TextBlock Draw(IPlotModel model, double height)
        {
            var canvas = new Canvas();
            model.Update(true);
            model.Render(new CanvasRenderContext(canvas), new OxyRect(0, 0, 780, height));
            return canvas.Children.OfType<TextBlock>().Single(block => block.Text.Contains('['));
        }

        private static Rect Bounds(TextBlock block)
        {
            block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return block.RenderTransform.TransformBounds(new Rect(block.DesiredSize));
        }

        // OxyPlot makes the block narrower than its text to cut it off.
        private static double LengthOf(TextBlock block, string text = null)
        {
            var whole = new TextBlock { Text = text ?? block.Text, FontFamily = block.FontFamily, FontSize = block.FontSize, FontWeight = block.FontWeight };
            TextOptions.SetTextFormattingMode(whole, TextOptions.GetTextFormattingMode(block));
            whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return whole.DesiredSize.Width;
        }

        private static string OnOneLine(string title) => string.Join(" ", title.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

        private static List<(string Language, string Title)> Titles(params string[] keys)
        {
            string previous = CxLang.Instance.UiLanguage;
            try
            {
                var titles = new List<(string, string)>();
                foreach (var language in CxLang.Instance.Languages)
                {
                    CxLang.Instance.SetUiLanguage(language.Code);
                    titles.AddRange(keys.Select(key => (language.Code, CxLang.T(key))));
                }
                return titles;
            }
            finally
            {
                CxLang.Instance.SetUiLanguage(previous);
            }
        }

        // The axes as the Analysis page gets them.
        private sealed class Builder : CapFrameX.Statistics.PlotBuilder.PlotBuilder
        {
            public Builder(EPlotAxis axis, string title) : base(null, null)
            {
                Reset();
                AxisDefinitions[axis].Title = title;
                AxisDefinitions[axis].Minimum = 0;
                AxisDefinitions[axis].Maximum = 2.5;
                PlotModel.Axes.Add(AxisDefinitions[axis]);
            }
        }
    }
}
