using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using CapFrameX.View.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// Tabs stay inside the window: while the strip is too narrow for all headers, the widest ones
    /// shrink and trim their text.
    /// </summary>
    [STATestClass]
    public class TabHeaderPanelTest
    {
        [TestMethod]
        public void GetWidthLimit_HeadersThatFit_AreNotLimited()
        {
            Assert.AreEqual(double.PositiveInfinity, TabHeaderPanel.GetWidthLimit([50, 100, 150], 300));
            Assert.AreEqual(double.PositiveInfinity, TabHeaderPanel.GetWidthLimit([50, 100, 150], double.PositiveInfinity));
            Assert.AreEqual(double.PositiveInfinity, TabHeaderPanel.GetWidthLimit([], 300));
        }

        [TestMethod]
        public void GetWidthLimit_TakesTheMissingWidthFromTheWidestHeaders()
        {
            Assert.AreEqual(125, TabHeaderPanel.GetWidthLimit([150, 50, 200], 300));
            Assert.AreEqual(150, TabHeaderPanel.GetWidthLimit([100, 50, 200], 300));
            Assert.AreEqual(20, TabHeaderPanel.GetWidthLimit([150, 50, 200], 60));
        }

        [TestMethod]
        public void Headers_KeepTheirWidth_WhileTheStripIsWideEnough()
        {
            var panel = Panel("FPS", "Frame time distribution", "Sensor data");
            Layout(panel, 1000);
            double[] widths = Widths(panel);

            Layout(panel, 1500);

            CollectionAssert.AreEqual(widths, Widths(panel));
            Assert.IsFalse(panel.Children.Cast<TextBlock>().Any(TrimmedTextToolTip.IsTrimmed));
        }

        [TestMethod]
        public void NarrowStrip_KeepsEveryHeaderInsideAndTrimsTheWidest()
        {
            var panel = Panel("FPS", "Frame time distribution", "Sensor data");
            Layout(panel, 1000);
            double needed = Widths(panel).Sum();

            Layout(panel, needed - 30);

            var last = (TextBlock)panel.Children[2];
            double right = last.TranslatePoint(new Point(last.ActualWidth, 0), panel).X;
            Assert.IsTrue(right <= needed - 30 + 0.01, $"The last header ends at {right}, outside of {needed - 30}.");
            Assert.IsFalse(TrimmedTextToolTip.IsTrimmed((TextBlock)panel.Children[0]));
            Assert.IsTrue(TrimmedTextToolTip.IsTrimmed((TextBlock)panel.Children[1]));
            Assert.IsFalse(TrimmedTextToolTip.IsTrimmed(last));
        }

        [TestMethod]
        public void TrailingContent_IsThereForScreenReadersWhileItIsVisible()
        {
            var save = new Button { Content = "Save" };
            var bar = new UserControl { Content = save };
            var tabs = new TrailingTabControl();
            tabs.Items.Add(new TabItem { Header = "Rows" });
            TabHeaderPanel.SetTrailing(tabs, bar);
            var peer = UIElementAutomationPeer.CreatePeerForElement(tabs);

            CollectionAssert.Contains(peer.GetChildren(), UIElementAutomationPeer.FromElement(bar));
            Assert.AreEqual(AutomationControlType.Tab, peer.GetAutomationControlType());

            bar.Visibility = Visibility.Collapsed;
            peer.ResetChildrenCache();
            CollectionAssert.DoesNotContain(peer.GetChildren(), UIElementAutomationPeer.FromElement(bar));
        }

        private static TabHeaderPanel Panel(params string[] headers)
        {
            var panel = new TabHeaderPanel();
            foreach (string header in headers)
                panel.Children.Add(new TextBlock { Text = header, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
            return panel;
        }

        private static double[] Widths(TabHeaderPanel panel)
            => [.. panel.Children.Cast<TextBlock>().Select(header => header.ActualWidth)];

        private static void Layout(TabHeaderPanel panel, double width)
        {
            panel.Measure(new Size(width, 25));
            panel.Arrange(new Rect(0, 0, width, 25));
        }
    }
}
