using System.Linq;
using System.Windows;
using System.Windows.Controls;
using MaterialDesignThemes.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The small title of a list starts above the first letter of its value, like that of a text field.
    /// Material Design puts it further to the left. The title is animated, so its offset is checked here
    /// and not where it ends up.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class FloatingTitleTest
    {
        [TestMethod]
        [DataRow("AggregationView.xaml")]
        [DataRow("CaptureView.xaml")]
        [DataRow("ComparisonView.xaml")]
        [DataRow("DataView.xaml")]
        [DataRow("SensorView.xaml")]
        public void EveryList_ShiftsItsTitle(string view)
        {
            var page = RenderedView.Load(view, 1070, 780);
            var lists = RenderedView.Descendants<ComboBox>(page).Where(list => HintAssist.GetHint(list) != null).ToList();
            Assert.IsNotEmpty(lists);

            foreach (var list in lists)
                Assert.AreEqual(new Point(0, -12), HintAssist.GetFloatingOffset(list), $"{view}, \"{HintAssist.GetHint(list)}\"");
        }
    }
}
