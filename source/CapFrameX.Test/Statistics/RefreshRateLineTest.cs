using CapFrameX.Statistics.PlotBuilder;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OxyPlot;
using OxyPlot.Axes;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace CapFrameX.Test.Statistics
{
    [TestClass]
    public class RefreshRateLineTest
    {
        // The label of a line stands on its right side.
        [TestMethod]
        [DataRow(0, 40, "240 Hz|144 Hz|120 Hz|90 Hz|60 Hz|30 Hz", DisplayName = "Room for every label")]
        [DataRow(0, 400, "60 Hz|30 Hz", DisplayName = "A label that would reach the next line is left out")]
        [DataRow(6.8, 33.5, "144 Hz|120 Hz|90 Hz|60 Hz", DisplayName = "Neither edge cuts a label")]
        public void LabelsAreCompleteAndApart(double minimum, double maximum, string expected)
        {
            var model = new PlotModel { Culture = CultureInfo.InvariantCulture };
            model.Axes.Add(new LinearAxis { Position = AxisPosition.Bottom, Minimum = minimum, Maximum = maximum });
            model.Axes.Add(new LinearAxis { Position = AxisPosition.Left, Minimum = 0, Maximum = 20 });
            RefreshRateLine.AddTo(model);

            string svg = SvgExporter.ExportToString(model, 1200, 400, false);

            var labels = Regex.Matches(svg, @"translate\(([\d.]+),[\d.]+\)""[^>]*>(\d+ Hz)</text>")
                .Select(text => (Left: double.Parse(text.Groups[1].Value, CultureInfo.InvariantCulture), Text: text.Groups[2].Value))
                .OrderBy(label => label.Left).ToArray();
            Assert.AreEqual(expected, string.Join("|", labels.Select(label => label.Text)));
            foreach (var (left, text) in labels)
            {
                double line = model.Axes[0].Transform(1000d / int.Parse(text[..^3], CultureInfo.InvariantCulture));
                Assert.IsTrue(left > line && left < line + 10, $"{text} starts at {left}, its line stands at {line}.");
            }
        }
    }
}
