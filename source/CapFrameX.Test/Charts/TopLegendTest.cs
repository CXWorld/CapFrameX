using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;
using System.IO;
using System.Windows.Controls;
using System.Linq;

namespace CapFrameX.Test.Charts
{
    [STATestClass]
    public class TopLegendTest
    {
        private static PlotModel CreateModel(int records)
        {
            var model = new PlotModel { DefaultFontSize = 13 };
            model.Legends.Add(new TopLegend());
            model.Axes.Add(new LinearAxis { Position = AxisPosition.Bottom });
            model.Axes.Add(new LinearAxis { Position = AxisPosition.Left });

            for (int i = 0; i < records; i++)
            {
                var series = new LineSeries { Title = $"{"Graphics card of the PC",-42}\n{"Memory of the PC",-42}\nDate and time {i}" };
                series.Points.Add(new DataPoint(0, i));
                series.Points.Add(new DataPoint(1, i));
                model.Series.Add(series);
            }

            return model;
        }

        private static void Draw(PlotModel model, double height = 260)
            => new SvgExporter { Width = 480, Height = height }.Export(model, Stream.Null);

        private static void DrawLikeTheApp(IPlotModel model, double height = 257, double width = 548)
        {
            model.Update(true);
            model.Render(new OxyPlot.Wpf.CanvasRenderContext(new Canvas()), new OxyRect(0, 0, width, height));
        }

        [TestMethod]
        public void AFewRecordsAreNamedAboveTheChart()
        {
            var model = CreateModel(2);

            Draw(model);

            Assert.IsTrue(model.Legends[0].LegendArea.Bottom <= model.PlotArea.Top);
        }

        // A few records at the smallest window: the names lay over the lines and the last one was missing.
        [TestMethod]
        public void NamesOfSeveralLinesAreJoinedWhereTheyWouldCoverTheChart()
        {
            var model = CreateModel(5);

            Draw(model);

            Assert.IsTrue(model.Legends[0].LegendArea.Bottom <= model.PlotArea.Top);
            Assert.IsTrue(model.PlotArea.Height > 110, $"height {model.PlotArea.Height}");
            Assert.AreEqual(LegendPlacement.Outside, model.Legends[0].LegendPlacement);
            Assert.AreEqual("Graphics card of the PC · Memory of the PC · Date and time 4", model.Series[4].Title);
        }

        // Four records with their processor, graphics card and date, measured like on the Comparison
        // page. How wide WPF draws the names differs by some pixels from PC to PC, so the chart gets
        // narrower here until they no longer fit. It is high enough for four lines at every scaling.
        [TestMethod]
        public void JoinedNamesAreWrittenSmallerWhereTheyAreTooWide()
        {
            var model = CreateModel(4);
            foreach (var series in model.Series)
                series.Title = "13th Gen Intel Core i3-13100F\nNVIDIA GeForce RTX 3070\n2026-10-06 10:56:05";

            const double height = 300;
            double width = 700;
            DrawLikeTheApp(model, height, width);
            Assert.AreEqual(model.DefaultFontSize, model.Legends[0].LegendFontSize);

            while (model.Legends[0].LegendFontSize == model.DefaultFontSize && width > 300)
                DrawLikeTheApp(model, height, width -= 10);

            Assert.AreEqual(LegendPlacement.Outside, model.Legends[0].LegendPlacement);
            Assert.IsTrue(model.Legends[0].LegendArea.Bottom <= model.PlotArea.Top);
            Assert.IsTrue(model.Legends[0].LegendFontSize < model.DefaultFontSize,
                $"width {width}, font size {model.Legends[0].LegendFontSize}");

            DrawLikeTheApp(model, 900, width);

            Assert.AreEqual(double.NaN, model.Legends[0].LegendFontSize);
        }

        // OxyPlot cuts a name at the edge of the legend instead of reporting that it needs more room.
        [TestMethod]
        public void JoinedNamesAreNeverCutOff()
        {
            var model = CreateModel(4);
            for (int i = 0; i < 4; i++)
                model.Series[i].Title = "NVIDIA GeForce RTX 3070\n64GB (2x32GB) 3200MT/s\nAoE2DE_s" + (i % 2 == 0 ? "\n2026-10-06 00:52:42" : "");
            var context = new OxyPlot.Wpf.CanvasRenderContext(new Canvas());

            for (double width = 900; width >= 300; width -= 5)
            {
                DrawLikeTheApp(model, width: width);
                var legend = model.Legends[0];
                if (legend.LegendPlacement == LegendPlacement.Inside)
                    continue;

                double fontSize = double.IsNaN(legend.LegendFontSize) ? model.DefaultFontSize : legend.LegendFontSize;
                double name = model.Series.Max(series => context.MeasureText(series.Title, model.DefaultFont, fontSize, FontWeights.Normal).Width);
                Assert.IsTrue(legend.LegendArea.Width >= name + legend.LegendSymbolLength + legend.LegendSymbolMargin + legend.LegendPadding,
                    $"width {width}, font size {fontSize}: {name:0.0} in {legend.LegendArea.Width:0.0}");
            }
        }

        [TestMethod]
        public void NamesTooLongForOneLineKeepTheirLines()
        {
            var model = CreateModel(5);
            foreach (var series in model.Series)
                series.Title = series.Title.Replace("PC", "PC with a very long product name");
            string title = model.Series[4].Title;

            DrawLikeTheApp(model);

            Assert.AreEqual(title, model.Series[4].Title);
        }

        [TestMethod]
        public void NamesAreShownInFullAgainWithEnoughRoom()
        {
            var model = CreateModel(5);
            Draw(model);

            Draw(model, 900);

            Assert.AreEqual($"{"Graphics card of the PC",-42}\n{"Memory of the PC",-42}\nDate and time 4", model.Series[4].Title);
        }

        [TestMethod]
        public void ManyRecordsLeaveTheChartItsHeight()
        {
            var model = CreateModel(13);

            Draw(model);

            Assert.IsTrue(model.PlotArea.Height > 200, $"height {model.PlotArea.Height}");
            Assert.AreEqual(LegendPlacement.Inside, model.Legends[0].LegendPlacement);
        }

        [TestMethod]
        public void TheLegendReturnsAboveTheChartWithFewerRecords()
        {
            var model = CreateModel(13);
            Draw(model);

            while (model.Series.Count > 2)
                model.Series.Remove(model.Series.Last());
            Draw(model);

            Assert.IsTrue(model.Legends[0].LegendArea.Bottom <= model.PlotArea.Top);
        }
    }
}
