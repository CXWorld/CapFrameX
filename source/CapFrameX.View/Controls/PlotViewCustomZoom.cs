using OxyPlot;
using OxyPlot.Wpf;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace CapFrameX.View.Controls
{
    public class PlotViewCustomZoom : PlotView
    {
        private FrameworkElement _plotPresenter;

        public PlotViewCustomZoom() : base()
        {
            Controller = new PlotController();

            var zoomWheel = new DelegatePlotCommand<OxyMouseWheelEventArgs>((view, controller, args) => HandleZoomByWheel(view, args));
            Controller.BindMouseWheel(OxyModifierKeys.None, zoomWheel);

            var zoomWheelCtrl = new DelegatePlotCommand<OxyMouseWheelEventArgs>((view, controller, args) => HandleZoomByWheelAndCtrl(view, args));
            Controller.BindMouseWheel(OxyModifierKeys.Control, zoomWheelCtrl);

            var zoomWheelShift = new DelegatePlotCommand<OxyMouseWheelEventArgs>((view, controller, args) => HandleZoomByWheelAndShift(view, args));
            Controller.BindMouseWheel(OxyModifierKeys.Shift, zoomWheelShift);

            var customPanAt = new DelegatePlotCommand<OxyMouseDownEventArgs>((view, controller, args) => controller.AddMouseManipulator(view, new CustomPanManipulator(view, EAxisDescription.XY), args));
            Controller.BindMouseDown(OxyMouseButton.Right, OxyModifierKeys.None, customPanAt);

            var customPanAtCtrl = new DelegatePlotCommand<OxyMouseDownEventArgs>((view, controller, args) => controller.AddMouseManipulator(view, new CustomPanManipulator(view, EAxisDescription.Y), args));
            Controller.BindMouseDown(OxyMouseButton.Right, OxyModifierKeys.Control, customPanAtCtrl);

            var customPanAtShift = new DelegatePlotCommand<OxyMouseDownEventArgs>((view, controller, args) => controller.AddMouseManipulator(view, new CustomPanManipulator(view, EAxisDescription.X), args));
            Controller.BindMouseDown(OxyMouseButton.Right, OxyModifierKeys.Shift, customPanAtShift);

            MouseDoubleClick += new MouseButtonEventHandler(OnMouseDoubleClick);
        }

        /// <summary>
        /// The chart is kept as a bitmap until it changes. Without it WPF draws every line again for
        /// each move of the label with the values under the cursor, which took half a second with 7000
        /// frame times.
        /// </summary>
        protected override FrameworkElement CreatePlotPresenter()
        {
            _plotPresenter = base.CreatePlotPresenter();
            CacheAsBitmap(VisualTreeHelper.GetDpi(this));
            return _plotPresenter;
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            CacheAsBitmap(newDpi);
        }

        private void CacheAsBitmap(DpiScale dpi)
        {
            if (_plotPresenter != null)
                _plotPresenter.CacheMode = new BitmapCache(dpi.DpiScaleX) { SnapsToDevicePixels = true };
        }

        private void HandleZoomByWheel(IPlotView view, OxyMouseWheelEventArgs args, double factor = 1)
        {
            var m = new CustomZoomStepManipulator(view, EAxisDescription.XY) { Step = args.Delta * 0.001 * factor };
            m.Started(args);
        }

        private void HandleZoomByWheelAndShift(IPlotView view, OxyMouseWheelEventArgs args, double factor = 1)
        {
            var m = new CustomZoomStepManipulator(view, EAxisDescription.X) { Step = args.Delta * 0.001 * factor };
            m.Started(args);
        }

        private void HandleZoomByWheelAndCtrl(IPlotView view, OxyMouseWheelEventArgs args, double factor = 1)
        {
            var m = new CustomZoomStepManipulator(view, EAxisDescription.Y) { Step = args.Delta * 0.001 * factor };
            m.Started(args);
        }

        private void OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            ResetAllAxes();
        }
    }
}
