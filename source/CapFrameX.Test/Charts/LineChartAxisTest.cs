using System.Globalization;
using System.Linq;
using System.Windows.Controls;
using LiveCharts;
using LiveCharts.Dtos;
using LiveCharts.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Charts
{
    /// <summary>
    /// The axis of a line chart starts one step below the lowest value. For frame times that was at -20 ms.
    /// </summary>
    [STATestClass]
    public class LineChartAxisTest
    {
        [TestMethod]
        [DataRow(8d, 60d)]
        [DataRow(16d, 210d)]
        [DataRow(0d, 90d)]
        public void ValuesFromZeroOn_NeverGetANegativeAxis(double lowest, double highest)
            => Assert.AreEqual(0, LowestLabel(lowest, highest));

        [TestMethod]
        public void HighValues_KeepTheRoomBelowThem()
            => Assert.IsTrue(LowestLabel(100, 144) is > 0 and < 100);

        [TestMethod]
        public void NegativeValues_StayInsideTheChart()
            => Assert.IsLessThan(-8, LowestLabel(-8, 60));

        private static double LowestLabel(double lowest, double highest)
        {
            const string mark = "y";
            var axis = new Axis { LabelFormatter = value => value.ToString(CultureInfo.InvariantCulture) + mark };
            var chart = new CartesianChart
            {
                DisableAnimations = true,
                IsMocked = true,
                Series = [new LineSeries { Values = new ChartValues<double> { lowest, (lowest + highest) / 2, highest } }]
            };
            chart.AxisX.Add(new Axis());
            chart.AxisY.Add(axis);
            chart.Model.ControlSize = new CoreSize(600, 130);
            chart.Model.Updater.Run(false, true);
            chart.Model.Updater.Run(false, true);
            return ((Canvas)chart.Content).Children.OfType<TextBlock>().Where(label => label.Text.EndsWith(mark))
                .Min(label => double.Parse(label.Text[..^1], CultureInfo.InvariantCulture));
        }
    }
}
