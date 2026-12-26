using System.Linq;
using System.Windows;
using System.Windows.Controls;
using MaterialDesignThemes.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The pages made of centred cards begin at one distance from the navigation bar, so nothing jumps
    /// when switching between them.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class PageTopTest
    {
        [TestMethod]
        [DataRow("InfoView.xaml")]
        [DataRow("CaptureView.xaml")]
        [DataRow("AggregationView.xaml")]
        [DataRow("SensorView.xaml")]
        [DataRow("CloudView.xaml")]
        public void FirstCard_KeepsTheSameDistance(string view)
        {
            var page = RenderedView.Load(view, 1070, 780);
            double top = RenderedView.Descendants<FrameworkElement>(page)
                .Where(element => element is Card or Border { CornerRadius.TopLeft: > 0 } && element.ActualHeight > 50)
                .Min(card => card.TranslatePoint(new Point(), page).Y);

            Assert.AreEqual(16, top, 0.5);
        }
    }
}
