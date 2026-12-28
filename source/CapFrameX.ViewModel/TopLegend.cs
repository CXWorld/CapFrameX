using OxyPlot;
using OxyPlot.Legends;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CapFrameX.ViewModel
{
    /// <summary>
    /// A legend above the plot area. Names of several lines are written on one line as soon as the
    /// legend needs more than a third of the height, in smaller letters where they are too wide. With
    /// many records it would still leave no room for the chart, so it lies on the chart then.
    /// </summary>
    internal class TopLegend : Legend
    {
        private const double MAX_HEIGHT_SHARE = 1d / 3;
        private const double MIN_FONT_SIZE = 10;

        private readonly List<(OxyPlot.Series.Series Series, string Title, string JoinedTitle)> _joinedTitles = new();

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
            LegendFontSize = double.NaN;
            RestoreTitles();
            base.EnsureLegendProperties();
        }

        /// <summary>
        /// OxyPlot asks the outside legends for their size first and then the inside ones, so a legend
        /// that moves inside here reserves no space above the chart and is asked again.
        /// </summary>
        public override OxySize GetLegendSize(IRenderContext rc, OxySize availableLegendArea)
        {
            var size = base.GetLegendSize(rc, availableLegendArea);
            if (LegendPlacement == LegendPlacement.Inside || (_joinedTitles.Count == 0 && size.Height <= PlotModel.Height * MAX_HEIGHT_SHARE))
                return size;

            // OxyPlot asks again with less room once the axes have their width, so the size found before may not fit.
            JoinTitles();
            double fontSize = double.IsNaN(LegendFontSize) ? PlotModel.DefaultFontSize : LegendFontSize;
            do
            {
                LegendFontSize = fontSize--;
                size = base.GetLegendSize(rc, availableLegendArea);
                if (size.Height <= PlotModel.Height * MAX_HEIGHT_SHARE && size.Width >= GetWidthOfTheLongestTitle(rc))
                    return size;
            }
            while (fontSize >= MIN_FONT_SIZE);

            LegendFontSize = double.NaN;
            RestoreTitles();
            LegendPlacement = LegendPlacement.Inside;
            return OxySize.Empty;
        }

        // OxyPlot limits the legend to the room there is and cuts the names off at its edge.
        private double GetWidthOfTheLongestTitle(IRenderContext rc)
            => PlotModel.Series.Max(series => rc.MeasureText(series.Title, LegendFont ?? PlotModel.DefaultFont, LegendFontSize, LegendFontWeight).Width)
                + LegendSymbolLength + LegendSymbolMargin + 2 * LegendPadding;

        private void JoinTitles()
        {
            foreach (var series in PlotModel.Series.Where(series => series.Title?.Contains('\n') == true))
            {
                string title = series.Title;
                series.Title = string.Join(" · ", title.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
                _joinedTitles.Add((series, title, series.Title));
            }
        }

        private void RestoreTitles()
        {
            // A title set since the last drawing stays.
            foreach (var (series, title, joinedTitle) in _joinedTitles)
                if (series.Title == joinedTitle)
                    series.Title = title;
            _joinedTitles.Clear();
        }
    }
}
