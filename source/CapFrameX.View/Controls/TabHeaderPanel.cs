using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CapFrameX.View.Controls
{
    /// <summary>
    /// Lines up tab headers from the left, each as wide as it asks for. While they need more than
    /// the panel has, the widest ones give way first and trim their text, so no tab ends up
    /// outside the window where it can neither be seen nor clicked.
    /// </summary>
    public sealed class TabHeaderPanel : Panel
    {
        /// <summary>
        /// Content of a <see cref="TabControl"/> shown at the right end of its tab strip. The tabs
        /// get the width it leaves.
        /// </summary>
        public static readonly DependencyProperty TrailingProperty = DependencyProperty.RegisterAttached(
            "Trailing", typeof(object), typeof(TabHeaderPanel), new PropertyMetadata(null));

        public static object GetTrailing(DependencyObject element) => element.GetValue(TrailingProperty);

        public static void SetTrailing(DependencyObject element, object value) => element.SetValue(TrailingProperty, value);

        /// <summary>
        /// The width no header may exceed for all of them to fit into <paramref name="available"/>;
        /// infinite if they fit as they are.
        /// </summary>
        public static double GetWidthLimit(IEnumerable<double> widths, double available)
        {
            double remaining = available;
            double[] ascending = [.. widths.Order()];
            for (int i = 0; i < ascending.Length; i++)
            {
                double share = remaining / (ascending.Length - i);
                if (ascending[i] > share)
                    return Math.Max(0, share);

                remaining -= ascending[i];
            }

            return double.PositiveInfinity;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var headers = InternalChildren.Cast<UIElement>().ToArray();
            foreach (var header in headers)
                header.Measure(new Size(double.PositiveInfinity, availableSize.Height));

            double limit = GetWidthLimit(headers.Select(header => header.DesiredSize.Width), availableSize.Width);
            foreach (var header in headers.Where(header => header.DesiredSize.Width > limit))
                header.Measure(new Size(limit, availableSize.Height));

            return new Size(headers.Sum(header => header.DesiredSize.Width),
                headers.Select(header => header.DesiredSize.Height).DefaultIfEmpty().Max());
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double left = 0;
            foreach (UIElement header in InternalChildren)
            {
                header.Arrange(new Rect(left, 0, header.DesiredSize.Width, finalSize.Height));
                left += header.DesiredSize.Width;
            }

            return finalSize;
        }
    }
}
