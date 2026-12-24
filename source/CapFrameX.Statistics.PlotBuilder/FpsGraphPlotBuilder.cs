using CapFrameX.Data.Session.Contracts;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;
using CapFrameX.Statistics.PlotBuilder.Contracts;
using OxyPlot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CapFrameX.Statistics.PlotBuilder
{
    public class FpsGraphPlotBuilder : PlotBuilder
    {
        public FpsGraphPlotBuilder(IFrametimeStatisticProviderOptions options, IStatisticProvider frametimeStatisticProvider) : base(options, frametimeStatisticProvider) { }

        public void BuildPlotmodel(ISession session, IPlotSettings plotSettings, double startTime, double endTime, ERemoveOutlierMethod eRemoveOutlinerMethod, EFilterMode filterMode, Action<PlotModel> onFinishAction = null)
        {
            var plotModel = PlotModel;
            Reset(false);

            if (session == null)
            {
                plotModel.InvalidatePlot(true);
                return;
            }

            plotModel.Axes.Add(AxisDefinitions[EPlotAxis.XAXIS]);
            plotModel.Axes.Add(AxisDefinitions[EPlotAxis.YAXISFPS]);

            var frametimes = session.GetFrametimeTimeWindow(startTime, endTime, _frametimeStatisticProviderOptions, eRemoveOutlinerMethod);
            double average = frametimes.Count * 1000 / frametimes.Sum();
            double yMin, yMax;

            plotModel.Series.Clear();

            var rawFpsPoints = session.GetFpsPointsTimeWindow(startTime, endTime, _frametimeStatisticProviderOptions, eRemoveOutlinerMethod, EFilterMode.None);
            IList<Point> gpuActiveFpsPoints = new List<Point>();

            if (filterMode is EFilterMode.RawPlusAverage)
            {
                var avgFpsPoints = session.GetFpsPointsTimeWindow(startTime, endTime, _frametimeStatisticProviderOptions, eRemoveOutlinerMethod, EFilterMode.TimeIntervalAverage);

                //if (plotSettings.ShowGpuActiveCharts)
                //    gpuActiveFpsPoints = session.GetGpuActiveFpsPointsTimeWindow(startTime, endTime, _frametimeStatisticProviderOptions, eRemoveOutlinerMethod, filterMode);

                SetRawFPS(plotModel, rawFpsPoints);
                SetLoadCharts(plotModel, plotSettings, session);
                SetFpsChart(plotModel, avgFpsPoints, rawFpsPoints, gpuActiveFpsPoints, average, 3, OxyColor.FromRgb(241, 125, 32), filterMode, plotSettings);

                yMin = rawFpsPoints.Min(pnt => pnt.Y);
                yMax = rawFpsPoints.Max(pnt => pnt.Y);
            }
            else
            {
                // Without a filter these are the raw points built above.
                var fpsPoints = filterMode == EFilterMode.None ? rawFpsPoints
                    : session.GetFpsPointsTimeWindow(startTime, endTime, _frametimeStatisticProviderOptions, eRemoveOutlinerMethod, filterMode);

                //if (plotSettings.ShowGpuActiveCharts)
                //    gpuActiveFpsPoints = session.GetGpuActiveFpsPointsTimeWindow(startTime, endTime, _frametimeStatisticProviderOptions, eRemoveOutlinerMethod, filterMode);

                if (filterMode == EFilterMode.TimeIntervalAverage)
                    SetLoadCharts(plotModel, plotSettings, session);

                SetFpsChart(plotModel, fpsPoints, rawFpsPoints, gpuActiveFpsPoints, average, filterMode is EFilterMode.None ? 1.5 : 3, Constants.FpsColor, filterMode, plotSettings);


                if (filterMode is EFilterMode.None)
                    SetLoadCharts(plotModel, plotSettings, session);

                yMin = fpsPoints.Min(pnt => pnt.Y);
                yMax = fpsPoints.Max(pnt => pnt.Y);

                //if (plotSettings.ShowGpuActiveCharts)
                //{
                //    yMin = Math.Min(fpsPoints.Min(pnt => pnt.Y), gpuActiveFpsPoints.Min(pnt => pnt.Y));
                //    yMax = Math.Max(fpsPoints.Max(pnt => pnt.Y), gpuActiveFpsPoints.Max(pnt => pnt.Y));
                //}
                //else
                //{
                //    yMin = fpsPoints.Min(pnt => pnt.Y);
                //    yMax = fpsPoints.Max(pnt => pnt.Y);
                //}
            }

            if (plotSettings.ShowThresholds)
            {
                SetThresholdChart(plotModel, plotSettings, rawFpsPoints);
                yMin = Math.Min(plotSettings.LowFPSThreshold, yMin);
            }

            UpdateYAxisMinMaxBorders(yMin, yMax, average);
            SetAggregationSeparators(session, plotModel, plotSettings.ShowAggregationSeparators);

            onFinishAction?.Invoke(plotModel);
            plotModel.InvalidatePlot(true);
        }

        private void SetLoadCharts(PlotModel plotModel, IPlotSettings plotSettings, ISession session)
        {
            if (plotSettings.IsAnyPercentageGraphVisible && session.HasValidSensorData())
            {
                plotModel.Axes.Add(AxisDefinitions[EPlotAxis.YAXISPERCENTAGE]);

                if (plotSettings.ShowGpuLoad)
                    SetGPULoadChart(plotModel, session.GetGPULoadPointTimeWindow());
                if (plotSettings.ShowCpuLoad)
                    SetCPULoadChart(plotModel, session.GetCPULoadPointTimeWindow());
                if (plotSettings.ShowCpuMaxThreadLoad)
                    SetCPUMaxThreadLoadChart(plotModel, session.GetCPUMaxThreadLoadPointTimeWindow());
                if (plotSettings.ShowGpuPowerLimit)
                    SetGpuPowerLimitChart(plotModel, session.GetGpuPowerLimitPointTimeWindow());
            }
        }

        private void SetFpsChart(PlotModel plotModel, IList<Point> fpsPoints, IList<Point> rawfpsPoints, IList<Point> gpuActiveFpsPoints, double average, double stroke, OxyColor color, EFilterMode filtermode, IPlotSettings plotSettings)
        {
            if (fpsPoints == null || !fpsPoints.Any())
                return;

            var fpsDataPoints = fpsPoints.Select(pnt => new DataPoint(pnt.X, pnt.Y));
            var gpuActiveFpsDataPoints = gpuActiveFpsPoints.Select(pnt => new DataPoint(pnt.X, pnt.Y));

            // Filter mode = Raw+Average -> filtered average FPS
            // Filter mode = None -> Raw inverted frametimes
            var fpsSeries = new LineSeries
            {
                Title = "FPS",
                StrokeThickness = stroke,
                LegendStrokeThickness = 4,
                Color = color,
                EdgeRenderingMode = filtermode == EFilterMode.None ? EdgeRenderingMode.PreferSpeed : EdgeRenderingMode.PreferGeometricAccuracy,
                InterpolationAlgorithm = filtermode == EFilterMode.None ? null : InterpolationAlgorithms.CanonicalSpline
            };

            //var gpuActiveFpsSeries = new LineSeries
            //{
            //    Title = "GPU-Busy FPS",
            //    StrokeThickness = stroke,
            //    LegendStrokeThickness = 4,
            //    Color = Constants.GpuActiveFpsColor,
            //    EdgeRenderingMode = filtermode == EFilterMode.None ? EdgeRenderingMode.PreferSpeed : EdgeRenderingMode.PreferGeometricAccuracy,
            //    InterpolationAlgorithm = filtermode == EFilterMode.None ? null : InterpolationAlgorithms.CanonicalSpline
            //};


            fpsSeries.Points.AddRange(fpsDataPoints);
            plotModel.Series.Add(fpsSeries);


            //if (plotSettings.ShowGpuActiveCharts)
            //{
            //    gpuActiveFpsSeries.Points.AddRange(gpuActiveFpsDataPoints);
            //    plotModel.Series.Add(gpuActiveFpsSeries);
            //}

            var averageSeries = new LineSeries
            {
                Title = Translate("Average FPS"),
                StrokeThickness = 2,
                LegendStrokeThickness = 4,
                Color = OxyColor.FromAColor(200, Constants.FpsAverageColor)
            };

            averageSeries.Points.Add(new DataPoint(fpsPoints.First().X, average));
            averageSeries.Points.Add(new DataPoint(fpsPoints.Last().X, average));
            plotModel.Series.Add(averageSeries);


            UpdateAxis(EPlotAxis.XAXIS, (axis) =>
            {
                axis.Minimum = rawfpsPoints.First().X;
                axis.Maximum = rawfpsPoints.Last().X;
            }, false);
        }

        private void SetRawFPS(PlotModel plotModel, IList<Point> fpsPoints)
        {
            // Only used when filter mode = Raw+Average
            var fpsSeries = new LineSeries
            {
                Title = Translate("Raw FPS"),
                StrokeThickness = 1.5,
                LegendStrokeThickness = 4,
                Color = OxyColor.FromAColor(200, Constants.FpsColor),
                EdgeRenderingMode = EdgeRenderingMode.PreferSpeed
            };
            var points = fpsPoints.Select(pnt => new DataPoint(pnt.X, pnt.Y));
            fpsSeries.Points.AddRange(points);
            plotModel.Series.Add(fpsSeries);
        }

        private void SetThresholdChart(PlotModel plotModel, IPlotSettings plotSettings, IList<Point> fpspoints)
        {
            var lowFPSSeries = new LineSeries
            {
                Title = Translate("Low FPS"),
                StrokeThickness = 3,
                LegendStrokeThickness = 4,
                LineStyle = LineStyle.LongDash,
                Color = OxyColor.FromAColor(180, OxyColor.FromRgb(255, 180, 0)),
                EdgeRenderingMode = EdgeRenderingMode.PreferSpeed
            };

            lowFPSSeries.Points.Add(new DataPoint(fpspoints.First().X, plotSettings.LowFPSThreshold));
            lowFPSSeries.Points.Add(new DataPoint(fpspoints.Last().X, plotSettings.LowFPSThreshold));
            plotModel.Series.Add(lowFPSSeries);
        }

        private void UpdateYAxisMinMaxBorders(double yMin, double yMax, double average)
        {
            UpdateAxis(EPlotAxis.YAXISFPS, (axis) =>
            {
                var axisMinimum = yMin - (yMax - yMin) / 6;
                var axisMaximum = yMax + (yMax - yMin) / 6;

                // min range of y-axis
                if (average - axisMinimum < 5)
                    axis.Minimum = average - 5;
                else
                    axis.Minimum = axisMinimum;

                if (axis.Minimum < 0)
                    axis.Minimum = 0;

                if (axisMaximum - average < 5)
                    axis.Maximum = average + 5;
                else
                    axis.Maximum = axisMaximum;
            }, false);
        }

    }
}
