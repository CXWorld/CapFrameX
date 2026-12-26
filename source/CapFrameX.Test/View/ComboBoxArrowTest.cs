using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using MaterialDesignThemes.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The arrow of a list stands beside its text. The style of the app moves the text down to the
    /// underline, while the arrow stayed in the middle of the box, 7 px higher in a list of 40 px.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class ComboBoxArrowTest
    {
        [TestMethod]
        [DataRow("AggregationView.xaml")]
        [DataRow("CaptureView.xaml")]
        [DataRow("ComparisonView.xaml")]
        [DataRow("DataView.xaml")]
        [DataRow("PmdView.xaml")]
        [DataRow("SensorView.xaml")]
        public void Arrow_StandsBesideTheText(string view)
        {
            var page = RenderedView.Load(view, 1070, 780);
            var lists = RenderedView.Descendants<ComboBox>(page).Where(list => list.ActualHeight > 0).ToList();
            Assert.IsNotEmpty(lists);

            foreach (var list in lists)
            {
                double text = RenderedView.CentreOf(RenderedView.Descendants<FrameworkElement>(list).First(part => part.Name == "InnerRoot"), list);
                double arrow = RenderedView.CentreOf(RenderedView.Descendants<Path>(list).First(part => part.Name == "arrow"), list);
                Assert.AreEqual(text, arrow, 1, $"{view}, \"{HintAssist.GetHint(list)}\", {list.ActualHeight} px high");
            }
        }
    }
}
