using CapFrameX.View.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CapFrameX.Test.View
{
    /// <summary>The cards of the OSD options: as many columns as fit, which fill the page together.</summary>
    [STATestClass]
    public class OsdColumnsPanelTest
    {
        [TestMethod]
        [DataRow(300, "0+300 0+300 0+300")]
        [DataRow(500, "0+500 0+500 0+500")]
        [DataRow(899, "0+899 0+899 0+899")]
        [DataRow(900, "0+444 456+444 456+444")]
        [DataRow(1050, "0+519 531+519 531+519")]
        [DataRow(1355, "0+671.5 683.5+671.5 683.5+671.5")]
        [DataRow(1356, "0+444 456+444 912+444")]
        [DataRow(1524, "0+500 512+500 1024+500")]
        public void TheCards_FillTheWidth(double width, string expected)
        {
            var panel = Create();
            panel.Measure(new Size(width, double.PositiveInfinity));
            panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));

            Assert.AreEqual(expected, string.Join(" ", panel.Children.Cast<Border>()
                .Select(card => FormattableString.Invariant($"{card.TranslatePoint(default, panel).X}+{card.ActualWidth}"))));
        }

        [TestMethod]
        public void TheHeight_FollowsTheWiderCards()
        {
            // The text needs two lines at the least width of a card and one when the card is wider.
            var panel = new OsdColumnsPanel { ColumnWidth = 100, Spacing = 12 };
            panel.Children.Add(new WrapPanel { Children = { new Border { Width = 60, Height = 20 }, new Border { Width = 60, Height = 20 } } });

            panel.Measure(new Size(100, double.PositiveInfinity));
            Assert.AreEqual(40, panel.DesiredSize.Height);
            panel.Measure(new Size(150, double.PositiveInfinity));
            Assert.AreEqual(20, panel.DesiredSize.Height);
        }

        private static OsdColumnsPanel Create()
        {
            var panel = new OsdColumnsPanel { ColumnWidth = 444, Spacing = 12 };
            foreach (var (three, two) in new[] { (0, 0), (1, 1), (2, 1) })
            {
                var card = new Border { Height = 50 };
                OsdColumnsPanel.SetThreeColumnIndex(card, three);
                OsdColumnsPanel.SetTwoColumnIndex(card, two);
                panel.Children.Add(card);
            }

            return panel;
        }
    }
}
