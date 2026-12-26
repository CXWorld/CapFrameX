using OxyPlot;
using OxyPlot.Legends;

namespace CapFrameX.ViewModel
{
    /// <summary>
    /// A legend above the plot area. With many records it would leave no room for the chart, so it
    /// lies on the chart as soon as it needs more than a third of the height.
    /// </summary>
    internal class TopLegend : Legend
    {
        private const double MAX_HEIGHT_SHARE = 1d / 3;

        public TopLegend()
        {
            LegendPosition = LegendPosition.TopCenter;
            LegendPlacement = LegendPlacement.Outside;
            LegendOrientation = LegendOrientation.Horizontal;
        }

        /// <summary>
        /// Called at the start of every drawing: the window or the records may have changed.
        /// </summary>
        public override void EnsureLegendProperties()
        {
            LegendPlacement = LegendPlacement.Outside;
            base.EnsureLegendProperties();
        }

        /// <summary>
        /// OxyPlot asks the outside legends for their size first and then the inside ones, so a legend
        /// that moves inside here reserves no space above the chart and is asked again.
        /// </summary>
        public override OxySize GetLegendSize(IRenderContext rc, OxySize availableLegendArea)
        {
            var size = base.GetLegendSize(rc, availableLegendArea);
            if (LegendPlacement == LegendPlacement.Inside || size.Height <= PlotModel.Height * MAX_HEIGHT_SHARE)
                return size;

            LegendPlacement = LegendPlacement.Inside;
            return OxySize.Empty;
        }
    }
}
