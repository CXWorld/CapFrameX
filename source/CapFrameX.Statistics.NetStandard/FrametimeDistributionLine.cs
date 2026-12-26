using System;
using System.Collections.Generic;

namespace CapFrameX.Statistics.NetStandard
{
    /// <summary>
    /// The line of a frametime distribution chart. The distribution holds only the bins with frames;
    /// connected directly, they would show frames in the empty bins between them.
    /// </summary>
    public static class FrametimeDistributionLine
    {
        /// <summary>
        /// Adds the first and the last empty bin of every gap with 0 %, whatever the size of the gap.
        /// </summary>
        /// <param name="distributionPoints">
        /// Points of <see cref="SessionExtensions.GetFrametimeDistributionPoints"/> or
        /// <see cref="SessionExtensions.GetDisplayTimeDistributionPoints"/>, ordered by x.
        /// </param>
        public static IList<Point> WithEmptyBins(IList<Point> distributionPoints)
        {
            const double binWidth = SessionExtensions.DistributionBinWidth;
            var line = new List<Point>(distributionPoints.Count);

            for (int i = 0; i < distributionPoints.Count; i++)
            {
                if (i > 0)
                {
                    double previous = distributionPoints[i - 1].X;
                    double current = distributionPoints[i].X;
                    double emptyBins = Math.Round((current - previous) / binWidth) - 1;

                    if (emptyBins >= 1)
                        line.Add(new Point(Math.Round(previous + binWidth, 10), 0));
                    if (emptyBins >= 2)
                        line.Add(new Point(Math.Round(current - binWidth, 10), 0));
                }

                line.Add(distributionPoints[i]);
            }

            return line;
        }
    }
}
