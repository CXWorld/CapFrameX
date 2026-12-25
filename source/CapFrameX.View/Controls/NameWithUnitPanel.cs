using System;
using System.Windows;
using System.Windows.Controls;

namespace CapFrameX.View.Controls
{
    /// <summary>
    /// Holds a name and its unit. In a narrow list the name is shortened and the unit stays: the values of
    /// a row often have the same name and differ in the unit only. The unit goes when nothing would be left
    /// of the name.
    /// </summary>
    public class NameWithUnitPanel : Panel
    {
        /// <summary>Room for a letter and the ellipsis.</summary>
        public const double LeastNameWidth = 18;

        private double _nameWidth;
        private double _unitWidth;

        /// <summary>The widths of name and unit in the available width.</summary>
        public static (double Name, double Unit) Share(double name, double unit, double available)
        {
            if (name + unit <= available)
                return (name, unit);
            return available - unit >= Math.Min(name, LeastNameWidth) ? (available - unit, unit) : (Math.Min(name, available), 0);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            UIElement name = InternalChildren[0], unit = InternalChildren[1];
            var unlimited = new Size(double.PositiveInfinity, availableSize.Height);
            name.Measure(unlimited);
            unit.Measure(unlimited);
            double full = name.DesiredSize.Width;
            (_nameWidth, _unitWidth) = Share(full, unit.DesiredSize.Width, availableSize.Width);
            // The text ends in an ellipsis only if it is measured with the width it gets.
            if (_nameWidth < full)
                name.Measure(new Size(_nameWidth, availableSize.Height));
            return new Size(_nameWidth + _unitWidth, Math.Max(name.DesiredSize.Height, unit.DesiredSize.Height));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            InternalChildren[0].Arrange(new Rect(0, 0, _nameWidth, finalSize.Height));
            InternalChildren[1].Arrange(new Rect(_nameWidth, 0, _unitWidth, finalSize.Height));
            return finalSize;
        }
    }
}
