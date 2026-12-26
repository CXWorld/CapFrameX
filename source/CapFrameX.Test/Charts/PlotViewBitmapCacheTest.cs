using CapFrameX.View.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Windows;
using System.Windows.Media;

namespace CapFrameX.Test.Charts
{
    /// <summary>
    /// The drawn chart is kept as a bitmap. Without it, moving the label with the values under the
    /// cursor made WPF draw every line of the chart again, half a second per move on a dense capture.
    /// </summary>
    [STATestClass]
    public class PlotViewBitmapCacheTest
    {
        private class TestPlotView : PlotViewCustomZoom
        {
            public FrameworkElement CreatePresenter() => CreatePlotPresenter();

            public void ChangeDpi(double scale)
                => OnDpiChanged(new DpiScale(1, 1), new DpiScale(scale, scale));
        }

        [TestMethod]
        public void TheChartIsCachedInTheResolutionOfTheDisplay()
        {
            var view = new TestPlotView();
            var presenter = view.CreatePresenter();

            Assert.AreEqual(VisualTreeHelper.GetDpi(view).DpiScaleX, ((BitmapCache)presenter.CacheMode).RenderAtScale);

            view.ChangeDpi(1.75);

            Assert.AreEqual(1.75, ((BitmapCache)presenter.CacheMode).RenderAtScale);
        }
    }
}
