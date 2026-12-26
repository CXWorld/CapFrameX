using CapFrameX.View.Controls;
using MahApps.Metro.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO.Packaging;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The range slider of the Analysis and Comparison pages. MahApps 3 dropped the dictionaries its
    /// style was based on, which only shows when a page is opened, and hands a dragged value to the
    /// binding before it is limited to MinRange.
    /// </summary>
    [STATestClass]
    public class CustomRangeSliderTest
    {
        private class Range
        {
            public double First { get; set; }
            public double Last { get; set; } = 20;
        }

        [TestMethod]
        [DataRow("PART_LeftThumb", 50, 19, 20)]
        [DataRow("PART_RightThumb", -50, 0, 1)]
        public void AThumbDraggedPastTheOtherKeepsTheMinimumRange(string thumbName, double change, double first, double last)
        {
            var range = new Range();
            var slider = CreateSlider(range);
            var thumb = (Thumb)slider.Template.FindName(thumbName, slider);

            for (int i = 0; i < 40; i++)
            {
                thumb.RaiseEvent(new DragDeltaEventArgs(change, 0));
                slider.UpdateLayout();
                Assert.IsLessThan(range.Last, range.First);
            }

            Assert.AreEqual(first, range.First, 1e-6);
            Assert.AreEqual(last, range.Last, 1e-6);
        }

        private static CustomRangeSlider CreateSlider(Range range)
        {
            _ = PackUriHelper.UriSchemePack; // registers the pack scheme
            var styles = (ResourceDictionary)Application.LoadComponent(
                new Uri("/CapFrameX.View;component/Styles/CustomRangeSliderStyle.xaml", UriKind.Relative));

            var slider = new CustomRangeSlider
            {
                Style = (Style)styles["CustomRangeSlider"],
                Maximum = 20,
                MinRange = 1
            };
            slider.SetBinding(RangeSlider.LowerValueProperty, CreateBinding(range, nameof(Range.First)));
            slider.SetBinding(RangeSlider.UpperValueProperty, CreateBinding(range, nameof(Range.Last)));
            slider.Measure(new Size(1000, 60));
            slider.Arrange(new Rect(0, 0, 1000, 60));
            slider.UpdateLayout();
            return slider;
        }

        private static Binding CreateBinding(Range range, string path)
            => new Binding(path) { Source = range, UpdateSourceTrigger = UpdateSourceTrigger.Explicit };
    }
}
