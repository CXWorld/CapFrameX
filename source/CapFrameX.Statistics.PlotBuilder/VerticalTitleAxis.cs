using OxyPlot;
using OxyPlot.Axes;
using System;
using System.Linq;

namespace CapFrameX.Statistics.PlotBuilder
{
    /// <summary>
    /// A vertical axis that shows its title in full. OxyPlot cuts off a title longer than the axis;
    /// here it goes on two lines while the chart is too low for it.
    /// </summary>
    internal sealed class VerticalTitleAxis : LinearAxis
    {
        // A title may be a little longer than the axis; there is room above and below it.
        private const double MAX_LENGTH_SHARE = 1.2;

        // An ordinary space at the start of a line gets lost in an SVG file.
        private const char PADDING = '\u00A0';

        private string _drawnTitle;

        public VerticalTitleAxis()
        {
            ClipTitle = false;
        }

        /// <summary>
        /// Called while OxyPlot lays out the chart, before the title is drawn.
        /// </summary>
        public override void Measure(IRenderContext rc)
        {
            double height = PlotModel.PlotArea.Height;
            string title = Title;
            double length = Length(rc, title);
            if (length > height * MAX_LENGTH_SHARE)
            {
                title = Break(rc, title);
                length = Length(rc, title);
            }
            _drawnTitle = title;

            // Beside the middle of the axis, but not beyond the upper edge of the chart.
            double overlap = length / 2 - (PlotModel.PlotArea.Top + height / 2);
            TitlePosition = overlap > 0 && height > 0 ? Math.Max(0.5 - overlap / height, 0.01) : 0.5;

            WithDrawnTitle(() => base.Measure(rc));
        }

        public override void Render(IRenderContext rc, int pass) => WithDrawnTitle(() => base.Render(rc, pass));

        // The box with the values of a clicked point shows the title too, so it keeps its one line.
        private void WithDrawnTitle(Action action)
        {
            string title = Title;
            Title = _drawnTitle;
            try
            {
                action();
            }
            finally
            {
                Title = title;
            }
        }

        private double Length(IRenderContext rc, string title)
            => rc.MeasureText(title, ActualTitleFont, ActualTitleFontSize, ActualTitleFontWeight).Width;

        // At the space nearest to the middle. OxyPlot aligns both lines at their start, so the shorter one is moved to the centre.
        private string Break(IRenderContext rc, string title)
        {
            var spaces = Enumerable.Range(0, title.Length).Where(index => title[index] == ' ').ToList();
            if (spaces.Count == 0)
                return title;

            int space = spaces.OrderBy(index => Math.Abs(title.Length - 1 - 2 * index)).First();
            string first = title[..space], second = title[(space + 1)..];
            double difference = Length(rc, first) - Length(rc, second);
            string padding = new string(PADDING, (int)Math.Round(Math.Abs(difference) / 2 / (Length(rc, new string(PADDING, 100)) / 100)));
            return difference > 0 ? first + "\n" + padding + second : padding + first + "\n" + second;
        }
    }
}
