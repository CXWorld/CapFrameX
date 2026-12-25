using OxyPlot;
using OxyPlot.Annotations;
using System.Globalization;
using System.Linq;

namespace CapFrameX.Statistics.PlotBuilder
{
    /// <summary>
    /// Marks the frametime of a refresh rate in a distribution chart. The label stands to the right of
    /// the line and is left out where it would reach the next line or the edge of the chart.
    /// </summary>
    public class RefreshRateLine : LineAnnotation
    {
        private const double LabelMargin = 5;

        private static readonly int[] _refreshRates = [30, 60, 90, 120, 144, 240];

        public string Label { get; }

        private double Position => Transform(new DataPoint(X, 0)).X;

        private RefreshRateLine(int refreshRate)
        {
            Label = refreshRate.ToString(CultureInfo.InvariantCulture) + " Hz";
            X = 1000d / refreshRate;
            Type = LineAnnotationType.Vertical;
            StrokeThickness = 2;
            Color = OxyColors.Gray;
            TextColor = OxyColor.FromRgb(150, 150, 150);
            FontSize = 10;
            FontWeight = FontWeights.Bold;
        }

        public static void AddTo(PlotModel model)
        {
            foreach (int refreshRate in _refreshRates)
                model.Annotations.Add(new RefreshRateLine(refreshRate));
        }

        public override void Render(IRenderContext rc)
        {
            base.Render(rc);

            var area = PlotModel.PlotArea;
            double left = Position;
            double end = PlotModel.Annotations.OfType<RefreshRateLine>()
                .Select(line => line.Position)
                .Where(position => position > left)
                .Append(area.Right)
                .Min();
            double width = rc.MeasureText(Label, ActualFont, ActualFontSize, ActualFontWeight).Width;
            if (left < area.Left || left + LabelMargin + width > end)
                return;

            rc.DrawText(new ScreenPoint(left + LabelMargin, area.Top + LabelMargin), Label, ActualTextColor,
                ActualFont, ActualFontSize, ActualFontWeight, 0, HorizontalAlignment.Left, VerticalAlignment.Top);
        }
    }
}
