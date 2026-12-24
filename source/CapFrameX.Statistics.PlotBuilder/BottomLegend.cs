using OxyPlot;
using OxyPlot.Legends;
using System;

namespace CapFrameX.Statistics.PlotBuilder
{
    /// <summary>
    /// A legend below the chart that takes as many rows as its entries need. The Analysis page shows
    /// a selection in the lower left corner of the charts, so both sides stay free.
    /// </summary>
    public class BottomLegend : Legend
    {
        public const double SideWidth = 80;

        public BottomLegend()
        {
            LegendPlacement = LegendPlacement.Outside;
            LegendPosition = LegendPosition.BottomCenter;
            LegendOrientation = LegendOrientation.Horizontal;
            LegendItemSpacing = 12;
        }

        public override OxySize GetLegendSize(IRenderContext rc, OxySize availableLegendArea)
            => base.GetLegendSize(rc, new OxySize(Math.Max(0, availableLegendArea.Width - 2 * SideWidth), availableLegendArea.Height));
    }
}
