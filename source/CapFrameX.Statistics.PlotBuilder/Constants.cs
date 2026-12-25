using OxyPlot;

namespace CapFrameX.Statistics.PlotBuilder
{
	public static class Constants
	{
		public readonly static OxyColor FrametimeMovingAverageColor = OxyColor.FromArgb(200, 139, 106, 96);

		public readonly static OxyColor FrametimeColor = OxyColor.FromRgb(34, 151, 243);

        public readonly static OxyColor GpuActiveTimeColor = OxyColor.FromRgb(254, 201, 27);

        public readonly static OxyColor CpuActiveTimeColor = OxyColor.FromRgb(144, 80, 234);

        public readonly static OxyColor AnimationErrorColor = OxyColor.FromRgb(255, 127, 192);

        public readonly static OxyColor PcLatencyColor = OxyColor.FromRgb(0, 163, 163);

        public readonly static OxyColor FpsAverageColor = OxyColor.FromArgb(100, 50, 190, 50);

        public readonly static OxyColor FpsColor = OxyColor.FromRgb(34, 151, 243);

        // "Average" in the chart of raw and average FPS
        public readonly static OxyColor FilteredFpsColor = OxyColor.FromRgb(200, 60, 200);

        public readonly static OxyColor GpuActiveFpsColor = OxyColor.FromRgb(254, 201, 27);

        public readonly static OxyColor PmdColor = OxyColor.FromRgb(34, 151, 243);

		public readonly static OxyColor PmdMovingAverageColor = OxyColor.FromRgb(126, 0, 131);

		public readonly static OxyColor SensorColor = OxyColor.FromRgb(241, 125, 32);
	}
}
