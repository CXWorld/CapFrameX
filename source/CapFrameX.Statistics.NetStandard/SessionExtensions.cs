using CapFrameX.Data.Session.Classes;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Statistics.NetStandard.Contracts;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CapFrameX.Statistics.NetStandard
{
    public static class SessionExtensions
    {
        /// <summary>
        /// Width in milliseconds of a bin of the frametime and display time distributions.
        /// </summary>
        public const double DistributionBinWidth = 0.1;

		private static IList<double> FilterDataWithinTimeWindow(IList<double> startTimes, IList<double> data,
            double startTime, double endTime, FrametimeStatisticProvider statisticProvider = null,
            ERemoveOutlierMethod removeOutlierMethod = ERemoveOutlierMethod.None,
            Func<double, bool> isValidValue = null)
		{
            int count = Math.Min(startTimes.Count, data.Count);
            var filteredData = new List<double>(count);
            var valueValidator = isValidValue ?? IsValidTimingValue;

            for (int i = 0; i < count; i++)
            {
                double time = startTimes[i];
                double value = data[i];
                if (time >= startTime && time <= endTime && valueValidator(value))
                    filteredData.Add(value);
            }

            return statisticProvider == null
                ? filteredData
                : statisticProvider.GetOutlierAdjustedSequence(filteredData, removeOutlierMethod);
		}

		private static IList<Point> FilterDataPointsWithinTimeWindow(IList<double> startTimes, IList<double> data,
            double startTime, double endTime, FrametimeStatisticProvider statisticProvider = null,
            ERemoveOutlierMethod removeOutlierMethod = ERemoveOutlierMethod.None,
            Func<double, bool> isValidValue = null)
		{
            int count = Math.Min(startTimes.Count, data.Count);
            var filteredPoints = new List<Point>(count);
            var valueValidator = isValidValue ?? IsValidTimingValue;

            for (int i = 0; i < count; i++)
            {
                double time = startTimes[i];
                double value = data[i];
                if (time >= startTime && time <= endTime && valueValidator(value))
                    filteredPoints.Add(new Point(time, value));
            }

            if (removeOutlierMethod == ERemoveOutlierMethod.None || filteredPoints.Count == 0)
                return filteredPoints;

            var adjustedValues = statisticProvider.GetOutlierAdjustedSequence(
                filteredPoints.Select(point => point.Y).ToArray(), removeOutlierMethod);
            var remainingValueCounts = adjustedValues
                .GroupBy(value => value)
                .ToDictionary(group => group.Key, group => group.Count());
            var adjustedPoints = new List<Point>(adjustedValues.Count);

            foreach (Point point in filteredPoints)
            {
                int remainingCount;
                if (remainingValueCounts.TryGetValue(point.Y, out remainingCount) && remainingCount > 0)
                {
                    adjustedPoints.Add(point);
                    remainingValueCounts[point.Y] = remainingCount - 1;
                }
            }

            return adjustedPoints;
		}

        private static bool IsValidTimingValue(double value)
        {
            return value > 0 && !double.IsNaN(value) && !double.IsInfinity(value);
        }

        internal static bool IsValidActiveTimeValue(double value)
        {
            return value >= 0 && !double.IsNaN(value) && !double.IsInfinity(value);
        }

		public static IList<double> GetFrametimeTimeWindow(this ISession session, double startTime, double endTime,
            IFrametimeStatisticProviderOptions options, ERemoveOutlierMethod eRemoveOutlierMethod = ERemoveOutlierMethod.None)
        {
            var frametimeStatisticProvider = new FrametimeStatisticProvider(options);
            var frameStartTimes = session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).ToArray();
            var frametimes = session.Runs.SelectMany(r => r.CaptureData.MsBetweenPresents).ToArray();

            return FilterDataWithinTimeWindow(frameStartTimes, frametimes, startTime, endTime,
                frametimeStatisticProvider, eRemoveOutlierMethod);
        }

        public static IList<double> GetDisplayChangeTimeWindow(this ISession session, double startTime, double endTime,
            IFrametimeStatisticProviderOptions options, ERemoveOutlierMethod eRemoveOutlierMethod = ERemoveOutlierMethod.None)
        {
            var frametimeStatisticProvider = new FrametimeStatisticProvider(options);
            var dispalyStartTimes = session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).ToArray();
            var displayChangeTimes = session.Runs.SelectMany(r => r.CaptureData.MsBetweenDisplayChange).ToArray();

            return FilterDataWithinTimeWindow(dispalyStartTimes, displayChangeTimes, startTime, endTime,
                frametimeStatisticProvider, eRemoveOutlierMethod);
        }

        public static IList<double> GetGpuActiveTimeTimeWindow(this ISession session, double startTime, double endTime,
			IFrametimeStatisticProviderOptions options, ERemoveOutlierMethod eRemoveOutlierMethod = ERemoveOutlierMethod.None)
		{
			var frametimeStatisticProvider = new FrametimeStatisticProvider(options);
			var frameStartTimes = session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).ToArray();
            var gpuActiveTimes = session.Runs.SelectMany(r => r.CaptureData.GpuActive).ToArray();

			return FilterDataWithinTimeWindow(frameStartTimes, gpuActiveTimes, startTime, endTime,
                frametimeStatisticProvider, eRemoveOutlierMethod, IsValidActiveTimeValue);
		}

        public static IList<double> GetAnimationErrorTimeWindow(this ISession session, double startTime, double endTime)
        {
            var frameStartTimes = session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).ToArray();
            var animationErrors = session.Runs.SelectMany(r => r.CaptureData.AnimationError).ToArray();

            return frameStartTimes.Zip(animationErrors, (t, y) => new { t, y })
                .Where(pair => pair.t >= startTime && pair.t <= endTime
                    && !double.IsNaN(pair.y) && !double.IsInfinity(pair.y))
                .Select(pair => pair.y)
                .ToList();
        }

        public static IList<Point> GetFrametimePointsTimeWindow(this ISession session, double startTime, double endTime,
            IFrametimeStatisticProviderOptions options, ERemoveOutlierMethod eRemoveOutlierMethod = ERemoveOutlierMethod.None)
        {
            var frametimeStatisticProvider = new FrametimeStatisticProvider(options);
			var frameStartTimes = session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).ToArray();
			var frametimes = session.Runs.SelectMany(r => r.CaptureData.MsBetweenPresents).ToArray();

			return FilterDataPointsWithinTimeWindow(frameStartTimes, frametimes, startTime, endTime,
                frametimeStatisticProvider, eRemoveOutlierMethod);
        }

        public static IList<Point> GetDisplayChangeTimePointsTimeWindow(this ISession session, double startTime, double endTime,
            IFrametimeStatisticProviderOptions options, ERemoveOutlierMethod eRemoveOutlierMethod = ERemoveOutlierMethod.None)
        {
            var frametimeStatisticProvider = new FrametimeStatisticProvider(options);
            var displayStartTimes = session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).ToArray();
            var displayChangeTimes = session.Runs.SelectMany(r => r.CaptureData.MsBetweenDisplayChange).ToArray();

            return FilterDataPointsWithinTimeWindow(displayStartTimes, displayChangeTimes, startTime, endTime,
                frametimeStatisticProvider, eRemoveOutlierMethod);
        }

        public static IList<Point> GetGpuActiveTimePointsTimeWindow(this ISession session, double startTime, double endTime,
			IFrametimeStatisticProviderOptions options, ERemoveOutlierMethod eRemoveOutlierMethod = ERemoveOutlierMethod.None)
		{
			var frametimeStatisticProvider = new FrametimeStatisticProvider(options);
			var frameStartTimes = session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).ToArray();
			var gpuActiveTimes = session.Runs.SelectMany(r => r.CaptureData.GpuActive).ToArray();

			return FilterDataPointsWithinTimeWindow(frameStartTimes, gpuActiveTimes, startTime, endTime,
                frametimeStatisticProvider, eRemoveOutlierMethod, IsValidActiveTimeValue);
		}

        public static IList<Point> GetCpuActiveTimePointsTimeWindow(this ISession session, double startTime, double endTime,
            IFrametimeStatisticProviderOptions options, ERemoveOutlierMethod eRemoveOutlierMethod = ERemoveOutlierMethod.None)
        {
            var frametimeStatisticProvider = new FrametimeStatisticProvider(options);
            var frameStartTimes = session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).ToArray();

            var cpuActiveTimes = session.Runs.SelectMany(r => r.CaptureData.CpuActive).ToArray();

            return FilterDataPointsWithinTimeWindow(frameStartTimes, cpuActiveTimes, startTime, endTime,
                frametimeStatisticProvider, eRemoveOutlierMethod, IsValidActiveTimeValue);
        }

		public static IList<Point> GetFrametimePoints(this ISession session)
        {
            if (!session.Runs.Any())
                return null;

            var frametimesPointsWindow = new List<Point>();
            var frametimes = session.Runs.SelectMany(r => r.CaptureData.MsBetweenPresents).ToArray();
            var frameStartTimes = session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).ToArray();
            if (frametimes.Any() && frameStartTimes.Any())
            {
                for (int i = 0; i < frametimes.Count(); i++)
                {
                    frametimesPointsWindow.Add(new Point(frameStartTimes[i], frametimes[i]));
                }
            }

            return frametimesPointsWindow;
        }

        public static IList<Point> GetPmdPowerPoints(this ISession session, string hardware)
        {
            if (!session.Runs.Any())
                return null;

            var pmdPowerPoints = new List<Point>();
            IEnumerable<ISessionRun> powerValuesFiltered = null;

            if (hardware == "CPU")
                powerValuesFiltered = session.Runs.Where(r => r.PmdCpuPower != null && r.PmdCpuPower.Length > 0);
            else if (hardware == "GPU")
                powerValuesFiltered = session.Runs.Where(r => r.PmdGpuPower != null && r.PmdGpuPower.Length > 0);

            if (powerValuesFiltered == null || !powerValuesFiltered.Any())
                return null;

            float[] powerValues = null;

            if (hardware == "CPU")
                powerValues = powerValuesFiltered.SelectMany(r => r.PmdCpuPower).ToArray();
            else if (hardware == "GPU")
                powerValues = powerValuesFiltered.SelectMany(r => r.PmdGpuPower).ToArray();

            if (powerValues == null)
                return null;

            var startTimes = powerValues.Select((x, i) => 1E-03 * i * session.Runs.First().SampleTime).ToArray();

            if (powerValues.Any() && startTimes.Any())
            {
                for (int i = 0; i < Math.Min(powerValues.Length, startTimes.Length); i++)
                {
                    pmdPowerPoints.Add(new Point(startTimes[i], powerValues[i]));
                }
            }

            return pmdPowerPoints;
        }

        public static IList<Point> GetAveragePmdPowerPoints(this ISession session, string hardware)
        {
            if (!session.Runs.Any())
                return null;

            var pmdPowerPoints = new List<Point>();
            IEnumerable<ISessionRun> powerValuesFiltered = null;

            if (hardware == "CPU")
                powerValuesFiltered = session.Runs.Where(r => r.PmdCpuPower != null && r.PmdCpuPower.Length > 0);
            else if (hardware == "GPU")
                powerValuesFiltered = session.Runs.Where(r => r.PmdGpuPower != null && r.PmdGpuPower.Length > 0);


            if (powerValuesFiltered == null || !powerValuesFiltered.Any())
                return null;

            float[] powerValues = null;

            if (hardware == "CPU")
                powerValues = powerValuesFiltered.SelectMany(r => r.PmdCpuPower).ToArray();
            else if (hardware == "GPU")
                powerValues = powerValuesFiltered.SelectMany(r => r.PmdGpuPower).ToArray();

            if (powerValues == null)
                return null;

            var startTimes = powerValues.Select((x, i) => 1E-03 * i * session.Runs.First().SampleTime).ToArray();
            var frametimeStatisticProvider = new FrametimeStatisticProvider(null);

            var avgPowerValues = frametimeStatisticProvider.GetTimeBasedMovingAverage(powerValues.Select(x => (double)x).ToList(), 2000d);

            if (avgPowerValues.Any() && startTimes.Any())
            {
                for (int i = 0; i < Math.Min(avgPowerValues.Count, startTimes.Length); i++)
                {
                    pmdPowerPoints.Add(new Point(startTimes[i], avgPowerValues[i]));
                }
            }

            return pmdPowerPoints;
        }

        public static IList<Point> GetSensorPowerPoints(this ISession session, string hardware, bool useTBP = false)
        {
            if (!session.Runs.Any() || !session.Runs.Where(r => r.SensorData2 != null).Any())
                return null;

            var list = new List<Point>();

            // Search for Measure Times
            var filteredTimes = session.Runs.Where(r => r.SensorData2.MeasureTime.Values != null && r.SensorData2.MeasureTime.Values.Count > 0);
            if (filteredTimes == null || !filteredTimes.Any())
                return null;

            // Get Measure Times
            var times = filteredTimes.SelectMany(r => r.SensorData2.MeasureTime.Values).ToArray();

            // Search for Power Values
            IEnumerable<ISessionRun> powerValuesFiltered = null;
            if (hardware == "CPU")
                powerValuesFiltered = session.Runs.Where(r => r.SensorData2.CpuPower != null && r.SensorData2.CpuPower.Length > 0);
            else if (hardware == "GPU")
            {
                if (useTBP)
                {
                    powerValuesFiltered = session.Runs.Where(r => r.SensorData2.GpuTBPSim != null && r.SensorData2.GpuTBPSim.Length > 0);

                    if (powerValuesFiltered == null || !powerValuesFiltered.Any())
                        powerValuesFiltered = session.Runs.Where(r => r.SensorData2.GpuPower != null && r.SensorData2.GpuPower.Length > 0);
                }
                else
                    powerValuesFiltered = session.Runs.Where(r => r.SensorData2.GpuPower != null && r.SensorData2.GpuPower.Length > 0);
            }


            if (powerValuesFiltered == null || !powerValuesFiltered.Any())
                return null;

            //Get Power Values
            int[] powers = null;
            if (hardware == "CPU")
                powers = session.Runs.SelectMany(r => r.SensorData2.CpuPower).ToArray();
            else if (hardware == "GPU")
            {
                if (useTBP)
                {
                    powers = session.Runs.SelectMany(r => r.SensorData2.GpuTBPSim).ToArray();
                    if (powers == null || !powers.Any())
                        powers = session.Runs.SelectMany(r => r.SensorData2.GpuPower).ToArray();
                }
                else
                    powers = session.Runs.SelectMany(r => r.SensorData2.GpuPower).ToArray();
            }


            if (powers == null || !powers.Any())
                return null;

            if (powers.Any())
            {
                for (int i = 0; i < Math.Min(times.Length, powers.Length); i++)
                {
                    list.Add(new Point(times[i], powers[i]));
                }
            }

            return list;
        }

        /// <summary>
        /// Source: https://github.com/GameTechDev/PresentMon
        /// Formular: LatencyMs =~ MsBetweenPresents + MsUntilDisplayed - previous(MsInPresentAPI)
        /// </summary>
        /// <returns></returns>

        public static IList<double> CalculateInputLagTimes(this ISession session, EInputLagType type)
        {
            var inputLagTimes = new List<double>();

            foreach (var run in session.Runs)
            {
                var frameTimes = run.CaptureData.MsBetweenPresents.ToArray();
                var appMissed = run.CaptureData.Dropped.ToArray();
                var untilDisplayedTimes = run.CaptureData.MsUntilDisplayed.ToArray();
                var inPresentAPITimes = run.CaptureData.MsInPresentAPI.ToArray();
                var currentRunInputLagTimes = new List<double>();

                var count = frameTimes.Count();
                var prevDisplayedFrameInputLagTime = double.NaN;
                var i = 0;
                while (i < count)
                {
                    var droppedFramesInputLagTime = 0.0;
                    while (i < count && appMissed[i])
                    {
                        droppedFramesInputLagTime += frameTimes[i];
                        ++i;
                    }

                    if (i < count)
                    {
                        var displayedFrameInputLagTime = frameTimes[i] + untilDisplayedTimes[i];

                        var upperBoundInputLagTime = prevDisplayedFrameInputLagTime + droppedFramesInputLagTime + displayedFrameInputLagTime;
                        var lowerBoundInputLagTime = double.IsNaN(upperBoundInputLagTime) ? double.NaN : untilDisplayedTimes[i];

                        if (type == EInputLagType.Expected)
                            currentRunInputLagTimes.Add(0.5 * (lowerBoundInputLagTime + upperBoundInputLagTime));
                        else if (type == EInputLagType.UpperBound)
                            currentRunInputLagTimes.Add(upperBoundInputLagTime);
                        else if (type == EInputLagType.LowerBound)
                            currentRunInputLagTimes.Add(lowerBoundInputLagTime);

                        prevDisplayedFrameInputLagTime = i > 0 ? frameTimes[i] - inPresentAPITimes[i - 1] : double.NaN;
                        ++i;
                    }
                }

                inputLagTimes.AddRange(currentRunInputLagTimes);
            }

            return inputLagTimes;
        }

        public static double GetSyncRangePercentage(this ISession session, int syncRangeLower, int syncRangeUpper)
        {
            var displayTimes = session.Runs.SelectMany(r => r.CaptureData.MsBetweenDisplayChange);
            if (!displayTimes.Any())
            {
                return 0d;
            }

            bool IsInRange(double value)
            {
                int hz = (int)Math.Round(value, 0, MidpointRounding.AwayFromZero);

                if (hz >= syncRangeLower && hz <= syncRangeUpper)
                    return true;
                else
                    return false;
            };

            return displayTimes.Select(time => 1000d / time)
                .Count(hz => IsInRange(hz)) / (double)displayTimes.Count();
        }

        public static IList<Point> GetGPULoadPointTimeWindow(this ISession session)
        {
            var list = new List<Point>();

            if (session.Runs.Any(r => r.SensorData2 == null))
                return list;

            var times = session.Runs.SelectMany(r => r.SensorData2.MeasureTime.Values).ToArray();
            var loads = session.Runs.SelectMany(r => r.SensorData2.GpuUsage).ToArray();
            int count = Math.Min(times.Count(), loads.Count());

            if (loads.Any())
            {
                for (int i = 0; i < count; i++)
                {
                    list.Add(new Point(times[i], loads[i]));
                }
            }

            return list;
        }

        public static IList<Point> GetCPULoadPointTimeWindow(this ISession session)
        {
            var list = new List<Point>();

            if (session.Runs.Any(r => r.SensorData2 == null))
                return list;

            var times = session.Runs.SelectMany(r => r.SensorData2.MeasureTime.Values).ToArray();
            var loads = session.Runs.SelectMany(r => r.SensorData2.CpuUsage).ToArray();
            int count = Math.Min(times.Count(), loads.Count());

            if (loads.Any())
            {
                for (int i = 0; i < count; i++)
                {
                    list.Add(new Point(times[i], loads[i]));
                }
            }

            return list;
        }

        public static IList<Point> GetCPUMaxThreadLoadPointTimeWindow(this ISession session)
        {
            var list = new List<Point>();

            if (session.Runs.Any(r => r.SensorData2 == null))
                return list;

            var times = session.Runs.SelectMany(r => r.SensorData2.MeasureTime.Values).ToArray();
            var loads = session.Runs.SelectMany(r => r.SensorData2.CpuMaxThreadUsage).ToArray();
            int count = Math.Min(times.Count(), loads.Count());

            if (loads.Any())
            {
                for (int i = 0; i < count; i++)
                {
                    list.Add(new Point(times[i], loads[i]));
                }
            }

            return list;
        }

        public static IList<Point> GetGpuPowerLimitPointTimeWindow(this ISession session)
        {
            var list = new List<Point>();

            if (session.Runs.Any(r => r.SensorData2 == null))
                return list;

            var times = session.Runs.SelectMany(r => r.SensorData2.MeasureTime.Values).ToArray();
            var limits = session.Runs.SelectMany(r => r.SensorData2.GPUPowerLimit).Select(limit => limit * 100).ToArray();
            int count = Math.Min(times.Count(), limits.Count());

            if (limits.Any())
            {
                for (int i = 0; i < count; i++)
                {
                    list.Add(new Point(times[i], limits[i]));
                }
            }

            return list;
        }

        public static IList<Point> GetPcLatencyPointTimeWindow(this ISession session)
        {
            var list = new List<Point>();

            if (session.Runs.Any(r => r.SensorData2 == null))
                return list;

            var times = session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).ToArray();
            var latencies = session.Runs.SelectMany(r => r.CaptureData.PcLatency).ToArray();
            int count = Math.Min(times.Count(), latencies.Count());

            if (latencies.Any())
            {
                for (int i = 0; i < count; i++)
                {
                    list.Add(new Point(times[i], latencies[i]));
                }
            }

            return list;
        }

        public static IList<Point> GetAnimationErrorPointTimeWindow(this ISession session)
        {
            var list = new List<Point>();

            var times = session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).ToArray();
            var animationErrors = session.Runs.SelectMany(r => r.CaptureData.AnimationError).ToArray();
            int count = Math.Min(times.Count(), animationErrors.Count());

            if (animationErrors.Any())
            {
                for (int i = 0; i < count; i++)
                {
                    list.Add(new Point(times[i], animationErrors[i]));
                }
            }

            return list;
        }

        public static IList<Point> GetFpsPointsTimeWindow(this ISession session, double startTime, double endTime,
            IFrametimeStatisticProviderOptions options, ERemoveOutlierMethod eRemoveOutlierMethod = ERemoveOutlierMethod.None,
            EFilterMode filterMode = EFilterMode.None)
        {
            IList<Point> fpsPoints = null;

            switch (filterMode)
            {
                case EFilterMode.TimeIntervalAverage:
                    var intervalFrametimePoints = session.GetFrametimePointsTimeWindow(0, endTime, options, eRemoveOutlierMethod);
                    var timeIntervalAverageFilter = new IntervalTimeAverageFilter(options.IntervalAverageWindowTime);
                    var timeIntervalAveragePoints = timeIntervalAverageFilter
                        .ProcessSamples(intervalFrametimePoints, startTime, endTime, session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).Last());
                    fpsPoints = timeIntervalAveragePoints.Select(pnt => new Point(pnt.X, 1000 / pnt.Y)).ToList();
                    break;
                default:
                    var frametimePoints = session.GetFrametimePointsTimeWindow(startTime, endTime, options, eRemoveOutlierMethod);
                    fpsPoints = frametimePoints.Select(pnt => new Point(pnt.X, 1000 / pnt.Y)).ToList();
                    break;
            }

            return fpsPoints;
        }

        public static IList<Point> GetDisplayFpsPointsTimeWindow(this ISession session, double startTime, double endTime,
            IFrametimeStatisticProviderOptions options, ERemoveOutlierMethod eRemoveOutlierMethod = ERemoveOutlierMethod.None,
            EFilterMode filterMode = EFilterMode.None)
        {
            IList<Point> displayFpsPoints = null;

            switch (filterMode)
            {
                case EFilterMode.TimeIntervalAverage:
                    var intervalDisplayChangeTimePoints = session.GetDisplayChangeTimePointsTimeWindow(0, endTime, options, eRemoveOutlierMethod);
                    var timeIntervalAverageFilter = new IntervalTimeAverageFilter(options.IntervalAverageWindowTime);
                    var timeIntervalAveragePoints = timeIntervalAverageFilter
                        .ProcessSamples(intervalDisplayChangeTimePoints, startTime, endTime, session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).Last());
                    displayFpsPoints = timeIntervalAveragePoints.Select(pnt => new Point(pnt.X, 1000 / pnt.Y)).ToList();
                    break;
                default:
                    var displayChangeTimePoints = session.GetDisplayChangeTimePointsTimeWindow(startTime, endTime, options, eRemoveOutlierMethod);
                    displayFpsPoints = displayChangeTimePoints.Select(pnt => new Point(pnt.X, 1000 / pnt.Y)).ToList();
                    break;
            }

            return displayFpsPoints;
        }

        public static IList<Point> GetGpuActiveFpsPointsTimeWindow(this ISession session, double startTime, double endTime,
			IFrametimeStatisticProviderOptions options, ERemoveOutlierMethod eRemoveOutlierMethod = ERemoveOutlierMethod.None,
			EFilterMode filterMode = EFilterMode.None)
		{
			IList<Point> fpsPoints = null;

			switch (filterMode)
			{
				case EFilterMode.TimeIntervalAverage:
                    var intervalGpuActiveTimePoints = session.GetGpuActiveTimePointsTimeWindow(0, endTime, options, eRemoveOutlierMethod);
                    var timeIntervalAverageFilter = new IntervalTimeAverageFilter(options.IntervalAverageWindowTime);
					var timeIntervalAveragePoints = timeIntervalAverageFilter
						.ProcessSamples(intervalGpuActiveTimePoints, startTime, endTime, session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).Last());
					fpsPoints = timeIntervalAveragePoints.Select(pnt => new Point(pnt.X, 1000 / pnt.Y)).ToList();
					break;
				default:
                    var gpuActiveTimePoints = session.GetGpuActiveTimePointsTimeWindow(startTime, endTime, options, eRemoveOutlierMethod);
                    fpsPoints = gpuActiveTimePoints.Select(pnt => new Point(pnt.X, 1000 / pnt.Y)).ToList();
					break;
			}

			return fpsPoints;
		}

		public static bool HasValidSensorData(this ISession session)
        {
            return session.Runs.All(run => run.SensorData2 != null && run.SensorData2.MeasureTime.Values.Any());
        }

        public static string GetPresentationMode(this IEnumerable<ISessionRun> runs)
        {
            var presentModes = runs.SelectMany(r => r.CaptureData.PresentMode);
            var orderedByFrequency = presentModes.GroupBy(x => x).OrderByDescending(x => x.Count()).Select(x => x.Key);
            var presentMode = (EPresentMode)orderedByFrequency.First();
            switch (presentMode)
            {
                case EPresentMode.HardwareLegacyFlip:
                case EPresentMode.HardwareLegacyCopyToFrontBuffer:
                    return "Fullscreen Exclusive";
                case EPresentMode.HardwareComposedIndependentFlip:
                case EPresentMode.HardwareIndependentFlip:
                    return "Fullscreen Optimized or Borderless";
                case EPresentMode.ComposedFlip:
                case EPresentMode.ComposedCopyWithGPUGDI:
                    return "Windowed or Borderless";
                default:
                    return "Unknown";
            }
        }

        // A matched PCL frame without warp markers cannot prove the game setting was off.
        public static string GetFrameWarpStatus(this IEnumerable<ISessionRun> runs)
        {
            bool? detected = null;
            foreach (var run in runs)
            {
                var samples = run.CaptureData?.FrameWarpDetected;
                if (samples == null)
                    continue;

                foreach (var sample in samples)
                {
                    if (!sample.HasValue)
                        continue;
                    if (detected.HasValue && detected != sample)
                        return "Mixed";
                    detected = sample;
                }
            }

            return detected.HasValue ? (detected.Value ? "Detected" : "Not detected") : null;
        }

        /// <summary>
        /// Display layer (PresentMon's LayerIndex) the frames were shown on, or null when the capture
        /// carries no layer data. Several layers are listed with their share, the most frequent first.
        /// </summary>
        public static string GetDisplayLayer(this IEnumerable<ISessionRun> runs)
        {
            var layers = runs
                .SelectMany(r => r.CaptureData.LayerIndex ?? Enumerable.Empty<int>())
                .Where(layer => layer >= 0)
                .ToList();
            if (!layers.Any())
                return null;

            var byFrequency = layers
                .GroupBy(layer => layer)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key)
                .ToList();
            if (byFrequency.Count == 1)
                return $"Layer {byFrequency[0].Key}";

            return string.Join(", ", byFrequency.Select(group =>
                $"Layer {group.Key} ({(int)Math.Round(100d * group.Count() / layers.Count, MidpointRounding.AwayFromZero)}%)"));
        }

        public static double GetGpuActiveDeviationPercentage(this ISession session, double startTime, double endTime,
            IFrametimeStatisticProviderOptions options, ERemoveOutlierMethod eRemoveOutlierMethod = ERemoveOutlierMethod.None)
        {
            return GetGpuActiveDeviationPercentage(GetFrametimeTimeWindow(session, startTime, endTime, options),
                GetGpuActiveTimeTimeWindow(session, startTime, endTime, options));
        }

        /// <param name="frametimes">The frame times of the window, without outlier removal.</param>
        /// <param name="gpuActiveTimes">The GPU active times of the window, without outlier removal.</param>
        public static double GetGpuActiveDeviationPercentage(IList<double> frametimes, IList<double> gpuActiveTimes)
        {
            var frametimesAverage = frametimes.Average();
            var gpuActiveTimesAverage = gpuActiveTimes.Average();

            return Math.Round(Math.Abs((gpuActiveTimesAverage - frametimesAverage) / frametimesAverage  * 100), MidpointRounding.AwayFromZero);
        }

        public static IList<Point> GetFrametimeDistributionPoints(this ISession session, double startTime, double endTime,
            IFrametimeStatisticProviderOptions options, ERemoveOutlierMethod eRemoveOutlierMethod = ERemoveOutlierMethod.None)
        {
            var frameStartTimes = session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).ToArray();
            var frametimes = session.Runs.SelectMany(r => r.CaptureData.MsBetweenPresents).ToArray();

            return GetTimingDistributionPoints(frameStartTimes, frametimes, startTime, endTime,
                options, eRemoveOutlierMethod);
        }

        public static IList<Point> GetDisplayTimeDistributionPoints(this ISession session, double startTime, double endTime,
            IFrametimeStatisticProviderOptions options, ERemoveOutlierMethod eRemoveOutlierMethod = ERemoveOutlierMethod.None)
        {
            var frameStartTimes = session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).ToArray();
            var displayTimes = session.Runs.SelectMany(r => r.CaptureData.MsBetweenDisplayChange).ToArray();

            return GetTimingDistributionPoints(frameStartTimes, displayTimes, startTime, endTime,
                options, eRemoveOutlierMethod);
        }

        private static IList<Point> GetTimingDistributionPoints(IList<double> frameStartTimes,
            IList<double> timingValues, double startTime, double endTime,
            IFrametimeStatisticProviderOptions options, ERemoveOutlierMethod eRemoveOutlierMethod)
        {
            var statisticProvider = new FrametimeStatisticProvider(options);
            var filteredFrameTimes = FilterDataWithinTimeWindow(frameStartTimes, timingValues,
                startTime, endTime, statisticProvider, eRemoveOutlierMethod);

            if (filteredFrameTimes.Count == 0)
                return new List<Point>();

            // Bin increments
            const double increments = DistributionBinWidth;

            // Sum per bin in one pass; bin k covers [k * increments, (k + 1) * increments).
            // Creating every bin up to the maximum and rescanning all values for each one
            // froze the UI for minutes on a capture with a 22.7 s stall. The rounding absorbs
            // the representation error of the division (0.3 / 0.1 = 2.9999999999999996).
            var binSums = new SortedDictionary<long, double>();
            double totalSum = 0;

            foreach (var value in filteredFrameTimes)
            {
                long binIndex = (long)Math.Floor(Math.Round(value / increments, 9));
                binSums.TryGetValue(binIndex, out double binSum);
                binSums[binIndex] = binSum + value;
                totalSum += value;
            }

            // Distribution list (X = bin threshold, Y = percentage)
            List<Point> frametimeDistribution = new List<Point>(binSums.Count);

            foreach (var bin in binSums)
            {
                double end = Math.Round((bin.Key + 1) * increments, 10);
                double percentage = (bin.Value / totalSum) * 100;
                frametimeDistribution.Add(new Point(end, percentage));
            }

            return frametimeDistribution;
        }
    }
}
