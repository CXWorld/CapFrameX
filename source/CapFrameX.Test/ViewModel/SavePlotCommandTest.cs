using System.Collections.Generic;
using System.Windows.Input;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Data;
using CapFrameX.ViewModel.DataContext;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Prism.Events;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>
    /// "Save plot" in the charts of the Analysis page: greyed out without a record, where it threw
    /// and nothing happened on screen, and usable as soon as there is one.
    /// </summary>
    [STATestClass]
    public class SavePlotCommandTest
    {
        [TestMethod]
        [DataRow("frametimes")]
        [DataRow("fps")]
        [DataRow("distribution")]
        public void SavePlot_NeedsARecord(string chart)
        {
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupAllProperties();
            var server = new LocalRecordDataServer(configuration.Object);
            var (context, svg, png) = Create(chart, server, configuration.Object);
            var notified = new List<string>();
            svg.CanExecuteChanged += (_, _) => notified.Add("svg");
            png.CanExecuteChanged += (_, _) => notified.Add("png");

            Assert.IsFalse(svg.CanExecute(null));
            Assert.IsFalse(png.CanExecute(null));

            context.RecordSession = RecordFiles.SessionWith("Game", RecordFiles.Run());

            Assert.IsTrue(svg.CanExecute(null));
            Assert.IsTrue(png.CanExecute(null));
            CollectionAssert.AreEquivalent(new[] { "svg", "png" }, notified, "The menu keeps its state until it is told.");

            context.RecordSession = null;

            Assert.IsFalse(svg.CanExecute(null));
            Assert.IsFalse(png.CanExecute(null));
            Assert.HasCount(4, notified);
        }

        private static (GraphDataContextBase Context, ICommand Svg, ICommand Png) Create(string chart,
            IRecordDataServer server, IAppConfiguration configuration)
        {
            var statistics = RecordFiles.StatisticProvider();
            var events = new EventAggregator();
            switch (chart)
            {
                case "frametimes":
                    var frametimes = new FrametimeGraphDataContext(server, configuration, statistics, events);
                    return (frametimes, frametimes.SavePlotAsSVG, frametimes.SavePlotAsPNG);
                case "fps":
                    var fps = new FpsGraphDataContext(server, configuration, statistics, events);
                    return (fps, fps.SavePlotAsSVG, fps.SavePlotAsPNG);
                default:
                    var distribution = new FrametimeDistributionGraphDataContext(server, configuration, statistics, events);
                    return (distribution, distribution.SavePlotAsSVG, distribution.SavePlotAsPNG);
            }
        }
    }
}
