using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;
using System.IO;
using System.Linq;

namespace CapFrameX.Test.Charts
{
    [TestClass]
    public class TopLegendTest
    {
        private static PlotModel CreateModel(int records)
        {
            var model = new PlotModel();
            model.Legends.Add(new TopLegend());
            model.Axes.Add(new LinearAxis { Position = AxisPosition.Bottom });
            model.Axes.Add(new LinearAxis { Position = AxisPosition.Left });

            for (int i = 0; i < records; i++)
            {
                var series = new LineSeries { Title = $"Processor of the PC\nGraphics card of the PC {i}" };
                series.Points.Add(new DataPoint(0, i));
                series.Points.Add(new DataPoint(1, i));
                model.Series.Add(series);
            }

            return model;
        }

        private static void Draw(PlotModel model)
            => new SvgExporter { Width = 600, Height = 260 }.Export(model, Stream.Null);

        [TestMethod]
        public void AFewRecordsAreNamedAboveTheChart()
        {
            var model = CreateModel(2);

            Draw(model);

            Assert.IsTrue(model.Legends[0].LegendArea.Bottom <= model.PlotArea.Top);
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
