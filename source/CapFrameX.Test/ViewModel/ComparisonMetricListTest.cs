using CapFrameX.Contracts.Configuration;
using CapFrameX.Statistics.NetStandard.Contracts;
using CapFrameX.Test.Localization;
using CapFrameX.ViewModel;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Prism.Events;

namespace CapFrameX.Test.ViewModel
{
    // Comparison has no CPU active times, so "CPU Active average" always stayed without a value.
    [STATestClass]
    [DoNotParallelize]
    public class ComparisonMetricListTest
    {
        [TestMethod]
        public void MetricLists_LeaveOutTheMetricWithoutAValue()
        {
            using var subscriptions = new CxLangSubscriptions();
            var model = CreateViewModel("Average", "P1", "P0dot2");

            foreach (var items in new[] { model.FirstMetricItems, model.SecondMetricItems, model.ThirdMetricItems })
                CollectionAssert.DoesNotContain(items, EMetric.CpuActiveAverage);
        }

        [TestMethod]
        public void SavedMetricThatIsNoLongerOffered_FallsBackToTheDefault()
        {
            using var subscriptions = new CxLangSubscriptions();
            var model = CreateViewModel("CpuActiveAverage", "Median", "CpuActiveAverage");

            Assert.AreEqual(EMetric.Average, model.SelectedFirstMetric);
            Assert.AreEqual(EMetric.Median, model.SelectedSecondMetric);
            Assert.AreEqual(EMetric.P0dot2, model.SelectedThirdMetric);
        }

        private static ComparisonViewModel CreateViewModel(string first, string second, string third)
        {
            var settings = new Mock<IAppConfiguration>().SetupAllProperties().Object;
            settings.ComparisonFirstMetric = first;
            settings.ComparisonSecondMetric = second;
            settings.ComparisonThirdMetric = third;
            settings.ComparisonContext = "DateTime";
            settings.SecondComparisonContext = "None";
            settings.FirstMetricBarColor = "#336699";
            settings.SecondMetricBarColor = "#669933";
            settings.ThirdMetricBarColor = "#993366";
            settings.ComparisonLineGraphColors = [];
            var analyzer = new Mock<IFrametimeAnalyzer>();
            analyzer.Setup(item => item.GetLShapeQuantiles(It.IsAny<ELShapeMetrics>())).Returns([50d, 99d]);
            return new ComparisonViewModel(Mock.Of<IStatisticProvider>(), analyzer.Object, new EventAggregator(),
                settings, null, NullLogger<ComparisonViewModel>.Instance);
        }
    }
}
