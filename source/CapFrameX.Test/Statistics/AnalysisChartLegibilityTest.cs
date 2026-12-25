using CapFrameX.Data.Session.Classes;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;
using CapFrameX.Statistics.PlotBuilder;
using CapFrameX.Statistics.PlotBuilder.Contracts;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using OxyPlot;
using OxyPlot.Axes;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using LineSeries = OxyPlot.Series.LineSeries;

namespace CapFrameX.Test.Statistics
{
    /// <summary>
    /// The Analysis charts with every additional graph switched on.
    /// </summary>
    [TestClass]
    public class AnalysisChartLegibilityTest
    {
        [TestMethod]
        [DataRow(700, 3)]
        [DataRow(1500, 1)]
        public void TheLegendNamesEveryGraph(int width, int expectedRows)
        {
            var model = BuildFrametimeGraph();

            string svg = SvgExporter.ExportToString(model, width, 400, false);

            var rows = new HashSet<double>();
            foreach (var series in model.Series)
            {
                var text = Regex.Match(svg, @"translate\([\d.]+,([\d.]+)\)""[^>]*>" + Regex.Escape(series.Title) + "</text>");
                Assert.IsTrue(text.Success, $"{series.Title} is not in the legend.");
                double y = Number(text.Groups[1]);
                Assert.IsTrue(y < 395, $"{series.Title} stands at {y}, below the visible chart.");
                rows.Add(y);
            }
            Assert.AreEqual(expectedRows, rows.Count, "Rows of the legend");
            var legend = model.Legends[0].LegendArea;
            Assert.IsTrue(legend.Left >= 120,
                $"The legend starts at {legend.Left}, on the scale selection in the corner.");
        }

        [TestMethod]
        [DataRow(200)]
        [DataRow(400)]
        public void PercentagesDoNotCoverEachOther(int height)
        {
            var model = BuildFrametimeGraph();

            string svg = SvgExporter.ExportToString(model, 700, height, false);

            var axis = model.Axes.Single(value => value.Position == AxisPosition.Right);
            var labels = Regex.Matches(svg, @"translate\(([\d.]+),([\d.]+)\)""[^>]*>\d+</text>")
                .Select(text => (X: Number(text.Groups[1]), Y: Number(text.Groups[2])))
                .Where(text => text.X > model.PlotArea.Right)
                .Select(text => text.Y).Order().ToArray();
            Assert.IsTrue(labels.Length >= 2, "The axis needs values.");
            double distance = labels.Zip(labels.Skip(1), (upper, lower) => lower - upper).Min();
            Assert.IsTrue(distance >= axis.FontSize * 1.2, $"The values stand {distance:F1} apart.");
        }

        [TestMethod]
        [DataRow(EFilterMode.None)]
        [DataRow(EFilterMode.TimeIntervalAverage)]
        [DataRow(EFilterMode.RawPlusAverage)]
        public void EveryFpsGraphHasItsOwnColor(EFilterMode filterMode)
            => AssertOwnColors(BuildFpsGraph(filterMode));

        [TestMethod]
        public void EveryGraphHasItsOwnColor()
            => AssertOwnColors(BuildFrametimeGraph());

        private static void AssertOwnColors(PlotModel model)
        {
            var graphs = model.Series.OfType<LineSeries>()
                .Where(series => series.LineStyle is not (LineStyle.Dash or LineStyle.LongDash))
                .Select(series => (series.Title, Color: series.LineStyle == LineStyle.None ? series.MarkerFill : series.Color))
                .ToArray();

            for (int i = 0; i < graphs.Length; i++)
                foreach (var other in graphs.Skip(i + 1))
                {
                    double difference = Difference(graphs[i].Color, other.Color);
                    Assert.IsTrue(difference >= 9, $"{graphs[i].Title} and {other.Title} differ by {difference:F1} only.");
                }
        }

        [TestMethod]
        public void NumbersHaveADecimalPointOnEveryWindows()
        {
            var culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("es-ES");
                var model = BuildFrametimeGraph();
                model.Axes[0].MajorStep = 0.5;

                string svg = SvgExporter.ExportToString(model, 700, 400, false);

                StringAssert.Contains(svg, ">0.5</text>");
                Assert.IsFalse(Regex.IsMatch(svg, @">\d+,\d+</text>"));
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
        }

        private static double Number(Group text) => double.Parse(text.Value, CultureInfo.InvariantCulture);

        // Distance in OKLab, times 100
        private static double Difference(OxyColor first, OxyColor second)
        {
            var (a, b) = (ToLab(first), ToLab(second));
            return 100 * Math.Sqrt(a.Zip(b, (x, y) => (x - y) * (x - y)).Sum());
        }

        private static double[] ToLab(OxyColor color)
        {
            double linear(byte value) => value <= 10 ? value / 255d / 12.92 : Math.Pow((value / 255d + 0.055) / 1.055, 2.4);
            double r = linear(color.R), g = linear(color.G), b = linear(color.B);
            double l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459945 * b);
            double m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
            double s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
            return
            [
                0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s
            ];
        }

        private static SessionSensorData2 CreateSensorData(double[] times)
        {
            var sensorData = new SessionSensorData2();
            void add(string name, string type, double[] values)
            {
                if (!sensorData.ContainsKey(name))
                    sensorData.Add(name, new SessionSensorEntry(name, type));
                foreach (double value in values)
                    sensorData[name].Values.AddLast(value);
            }

            add("MeasureTime", "Time", times);
            add("BetweenMeasureTime", "Time", [1, 1, 1]);
            add("CPU Total", "Load", [40, 41, 42]);
            add("CPU Max", "Load", [80, 81, 82]);
            add("GPU Core", "Load", [97, 98, 99]);
            add("GPU Power Limit", "Factor", [1, 0, 1]);
            return sensorData;
        }

        private static PlotModel BuildFrametimeGraph()
        {
            var (session, settings, options) = CreateRecord();
            var builder = new FrametimePlotBuilder(options, new FrametimeStatisticProvider(options));
            builder.BuildPlotmodel(session, settings, 0, 2, ERemoveOutlierMethod.None);
            Assert.AreEqual(13, builder.PlotModel.Series.Count, "The chart must show every graph.");
            return builder.PlotModel;
        }

        private static PlotModel BuildFpsGraph(EFilterMode filterMode)
        {
            var (session, settings, options) = CreateRecord();
            var builder = new FpsGraphPlotBuilder(options, new FrametimeStatisticProvider(options));
            builder.BuildPlotmodel(session, settings, 0, 2, ERemoveOutlierMethod.None, filterMode);
            Assert.AreEqual(filterMode is EFilterMode.RawPlusAverage ? 8 : 7, builder.PlotModel.Series.Count,
                "The chart must show every graph.");
            return builder.PlotModel;
        }

        private static (Session, IPlotSettings, IFrametimeStatisticProviderOptions) CreateRecord()
        {
            double[] times = [0, 1, 2];
            double[] values = [10, 12, 11];
            var session = new Session();
            session.Runs.Add(new SessionRun
            {
                CaptureData = new SessionCaptureData(3)
                {
                    TimeInSeconds = times,
                    MsBetweenPresents = values,
                    MsBetweenDisplayChange = values,
                    GpuActive = values,
                    CpuActive = values,
                    PcLatency = values,
                    AnimationError = values
                },
                SensorData2 = CreateSensorData(times)
            });

            var settings = new Mock<IPlotSettings> { DefaultValue = DefaultValue.Empty };
            settings.SetReturnsDefault(true);
            settings.SetupGet(value => value.ShowAggregationSeparators).Returns(false);
            settings.SetupGet(value => value.LowFPSThreshold).Returns(30);
            settings.SetupGet(value => value.StutteringFactor).Returns(2.5);
            var options = new Mock<IFrametimeStatisticProviderOptions>();
            options.SetupGet(value => value.FpsValuesRoundingDigits).Returns(2);
            options.SetupGet(value => value.IntervalAverageWindowTime).Returns(500);

            return (session, settings.Object, options.Object);
        }
    }
}
