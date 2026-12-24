using CapFrameX.Statistics.NetStandard;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace CapFrameX.Test.Statistics
{
    [TestClass]
    public class FrametimeDistributionLineTest
    {
        [TestMethod]
        public void AWideGapFallsToZeroAtBothEnds()
            => AssertLine([new Point(32, 5), new Point(74, 1)],
                [(32, 5), (32.1, 0), (73.9, 0), (74, 1)]);

        [TestMethod]
        public void OneEmptyBinIsOneZero()
            => AssertLine([new Point(10, 5), new Point(10.2, 1)],
                [(10, 5), (10.1, 0), (10.2, 1)]);

        [TestMethod]
        public void NeighboringBinsStayConnected()
            => AssertLine([new Point(10, 5), new Point(10.1, 3), new Point(10.2, 1)],
                [(10, 5), (10.1, 3), (10.2, 1)]);

        [TestMethod]
        public void NoPointsMakeNoLine()
            => AssertLine([], []);

        private static void AssertLine(Point[] distribution, (double, double)[] expected)
            => CollectionAssert.AreEqual(expected,
                FrametimeDistributionLine.WithEmptyBins(distribution).Select(point => (point.X, point.Y)).ToArray());
    }
}
