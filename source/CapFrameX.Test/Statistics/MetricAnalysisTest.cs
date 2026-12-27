using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System.Linq;

namespace CapFrameX.Test.Statistics
{
    [TestClass]
    public class MetricAnalysisTest
    {
        private static readonly FrametimeStatisticProvider Provider = new(Mock.Of<IFrametimeStatisticProviderOptions>(
            options => options.FpsValuesRoundingDigits == 0 && options.IntervalAverageWindowTime == 500));

        // A few FPS per 10 W: without decimals most records would read the same.
        [TestMethod]
        public void FpsPerWatt_KeepsItsTwoDecimalsInTheText()
        {
            var samples = new MetricSamples { Frametimes = [10, 10], CpuPower = [30], GpuPower = [70] };

            var analysis = Provider.GetMetricAnalysis(samples, false, nameof(EMetric.CpuFpsPerWatt), nameof(EMetric.GpuFpsPerWatt));

            Assert.AreEqual("Avg=100 FPS | CPU FPS/10W=33.33 | GPU FPS/10W=14.29", analysis.ResultString);
        }

        [TestMethod]
        [DataRow(new[] { double.NaN, 100, 108 }, new[] { false, false, false })]
        [DataRow(new[] { 100, 108, double.NaN }, new[] { false, false, false })]
        [DataRow(new[] { 100, double.NaN, 100, 120 }, new[] { false, false, false, true })]
        [DataRow(new[] { double.NaN, double.NaN }, new[] { false, false })]
        public void OutlierAnalysis_ComparesOnlyTheRunsWithAValue(double[] values, bool[] expected)
        {
            var analyses = values.Select(value => Mock.Of<IMetricAnalysis>(analysis => analysis.Second == value)).ToList();

            CollectionAssert.AreEqual(expected, Provider.GetOutlierAnalysis(analyses, "Second", 5));
        }
    }
}
