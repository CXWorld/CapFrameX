using CapFrameX.Capture.Contracts;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.PMD;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.PMD.Benchlab;
using CapFrameX.PMD.Powenetics;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;
using Prism.Events;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Reactive.Disposables;
using System.Threading;

namespace CapFrameX.PresentMonInterface
{
    public class OnlineMetricService : IOnlineMetricService
    {
        private const int LIST_CAPACITY = 30000;
        private const int PMD_BUFFER_CAPACITY = 3000;
        private const double FIVE_SECONDS_INTERVAL_LENGTH = 5.0;
        private const double ANIMATION_ERROR_INTERVAL_LENGTH = 0.5;
        // A target that presented nothing for longer starts new metric windows.
        private const double PAUSE_SECONDS = 2.0;

        private readonly object _currentProcessLock = new object();

        private readonly IStatisticProvider _frametimeStatisticProvider;
        private readonly ICaptureService _captureService;
        private readonly IEventAggregator _eventAggregator;
        private readonly IOverlayEntryCore _overlayEntryCore;
        private readonly IPoweneticsService _poweneticsService;
        private readonly IBenchlabService _benchlabService;
        private readonly IAppConfiguration _appConfiguration;
        private readonly TimeProvider _timeProvider;

        private readonly object _lockRealtimeMetric = new object();
        private readonly object _lock5SecondsMetric = new object();
        private readonly object _lock1SecondMetric = new object();
        private readonly object _lockAnimationErrorMetric = new object();
        private readonly object _lockPmdMetrics = new object();

        // Circular buffers for realtime metrics (avoid RemoveRange memory shifting)
        private CircularBuffer<double> _frametimesRealtimeSeconds;
        private CircularBuffer<double> _displayedtimesRealtimeSeconds;
        private CircularBuffer<double> _gpuActiveTimesRealtimeSeconds;
        private CircularBuffer<double> _cpuActiveTimesRealtimeSeconds;
        private CircularBuffer<double> _measuretimesRealtimeSeconds;

        // Circular buffers for 5-second window metrics
        private CircularBuffer<double> _frametimes5Seconds;
        private CircularBuffer<double> _displaytimes5Seconds;
        private CircularBuffer<double> _measuretimes5Seconds;

        // Circular buffers for 1-second window metrics
        private CircularBuffer<double> _pcLatency1Second;
        private CircularBuffer<string> _presentModes1Second;
        private CircularBuffer<bool?> _frameWarp1Second;
        private CircularBuffer<double> _measuretimes1Second;
        // Every row splits into new strings. Consecutive equal modes share the stored instance, so
        // the window does not keep a copy of the same text per present alive.
        private string _lastPresentMode;
        private readonly List<(string Mode, int Count)> _presentModeVotes = new List<(string, int)>(4);

        // Circular buffers for 250ms animation error window metrics
        private CircularBuffer<double> _animationError500Ms;
        private CircularBuffer<double> _measuretimes500Ms;

        // PMD buffers (kept as lists since they're cleared after consumption)
        private List<PoweneticsChannel[]> _channelDataBuffer = new List<PoweneticsChannel[]>(PMD_BUFFER_CAPACITY);
        private List<SensorSample> _sensorDataBuffer = new List<SensorSample>(PMD_BUFFER_CAPACITY);

        // Reusable list buffers to avoid allocations during metric calculations
        private List<double> _reusableListBufferA;
        private List<double> _reusableListBufferB;

        // One sorted copy of the realtime window serves the online FPS metrics of one overlay
        // refresh (OnlineFpsWindow). Recomputed once rows arrived and FPS_WINDOW_REUSE_MS passed,
        // or after a reset: the metrics of one refresh are asked for within a few milliseconds,
        // while rows keep arriving at the game's frame rate.
        private const long FPS_WINDOW_REUSE_MS = 100;
        private readonly OnlineFpsWindow _frametimeWindow = new OnlineFpsWindow();
        private readonly OnlineFpsWindow _displaytimeWindow = new OnlineFpsWindow();
        private long _realtimeVersion; // _lockRealtimeMetric: changes with every row and reset
        private long _realtimeEpoch;   // _lockRealtimeMetric: changes with every reset

        // The rows of every presenting process arrive on the PresentMon reader thread. Only the
        // target's go on to the metric thread, filtered by its PID column (no parsing), and only
        // while a metric is shown: evaluated at most every REALTIME_DEMAND_CHECK_MS.
        private const long REALTIME_DEMAND_CHECK_MS = 250;
        private string _currentProcessIdText;
        private bool _realtimeDemand;
        private bool _realtimeDemandChecked;
        private long _realtimeDemandCheckedAtMs;
        // The five-second path is protected by a different lock and therefore
        // must not share the realtime path's mutable scratch buffer.
        private List<double> _reusableListBuffer5Seconds;

        // Window length for aggregating PMD samples before they reach the overlay metrics.
        private const int PMD_METRIC_BUFFER_MS = 50;

        // Disposable resources
        private IDisposable _frameDataSubscription;
        private IDisposable _poweneticsSubscription;
        private IDisposable _benchlabSubscription;
        private IDisposable _poweneticsStatusSubscription;
        private IDisposable _benchlabStatusSubscription;
        private IScheduler _frameDataScheduler;
        private EventLoopScheduler _poweneticsScheduler;
        private EventLoopScheduler _benchlabScheduler;
        // Guards attach/detach of the PMD data subscriptions: the status streams deliver on the
        // device threads, so both sides can race.
        private readonly object _pmdStreamLock = new object();
        private bool _disposed;
        private int _telemetryConsumers;
        private long _lastFrameTimestampTicks;
        private OnlinePmdMetrics _latestPmdTelemetry;

        private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

        // Monotonic, for intervals only.
        private long NowMs => (long)_timeProvider.GetElapsedTime(0).TotalMilliseconds;

        public DateTime LastFrameTimestampUtc
            => new DateTime(Interlocked.Read(ref _lastFrameTimestampTicks), DateTimeKind.Utc);

        public IDisposable AcquireTelemetry()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(OnlineMetricService));
            Interlocked.Increment(ref _telemetryConsumers);
            return Disposable.Create(() => Interlocked.Decrement(ref _telemetryConsumers));
        }

        public OnlinePmdMetrics GetPmdTelemetrySnapshot()
        {
            lock (_lockPmdMetrics)
            {
                var current = _latestPmdTelemetry;
                if (current == null || UtcNow - current.TimestampUtc > TimeSpan.FromSeconds(2))
                    return null;

                return new OnlinePmdMetrics
                {
                    TimestampUtc = current.TimestampUtc,
                    GpuPowerCurrent = current.GpuPowerCurrent,
                    CpuPowerCurrent = current.CpuPowerCurrent,
                    SystemPowerCurrent = current.SystemPowerCurrent
                };
            }
        }

        public OnlineFrameTelemetrySnapshot GetFrameTelemetrySnapshot()
        {
            lock (_currentProcessLock)
            lock (_lockRealtimeMetric)
            {
                var timestamp = LastFrameTimestampUtc;
                var age = UtcNow - timestamp;
                if (timestamp == DateTime.MinValue || age < TimeSpan.Zero || age > OnlineFrameTelemetrySnapshot.HoldTime
                    || _measuretimesRealtimeSeconds == null || _measuretimesRealtimeSeconds.Count == 0) return null;
                double newest = _measuretimesRealtimeSeconds.PeekLast();
                if (!double.IsFinite(newest)) return null;
                double frameSum = 0, displaySum = 0;
                int frameCount = 0, displayCount = 0;
                for (int i = _measuretimesRealtimeSeconds.Count - 1; i >= 0; i--)
                {
                    if (newest - _measuretimesRealtimeSeconds[i] > 0.5) break;
                    double ft = _frametimesRealtimeSeconds[i], dt = _displayedtimesRealtimeSeconds[i];
                    if (ft > 0 && ft < 10000 && double.IsFinite(ft)) { frameSum += ft; frameCount++; }
                    if (dt > 0 && dt < 10000 && double.IsFinite(dt)) { displaySum += dt; displayCount++; }
                }
                double frametime = frameCount > 0 ? frameSum / frameCount : double.NaN;
                return new OnlineFrameTelemetrySnapshot
                {
                    TimestampUtc = timestamp, Frametime = frametime, Framerate = 1000 / frametime,
                    ProcessName = _currentProcess, Runtime = _currentRuntime,
                    DisplayTime = displayCount > 0 ? displaySum / displayCount : double.NaN
                };
            }
        }

        private string _currentProcess;
        private string _currentRuntime;
        private int _currentProcessId;

        private int MetricInterval => _appConfiguration.MetricInterval == 0 ? 20 : _appConfiguration.MetricInterval;

        public OnlineMetricService(IStatisticProvider frametimeStatisticProvider,
            ICaptureService captureServive,
            IEventAggregator eventAggregator,
            IOverlayEntryCore oerlayEntryCore,
            IPoweneticsService poweneticsService,
            IBenchlabService benchlabService,
            IAppConfiguration appConfiguration)
            : this(frametimeStatisticProvider, captureServive, eventAggregator, oerlayEntryCore, poweneticsService,
                  benchlabService, appConfiguration, TimeProvider.System)
        {
        }

        /// <summary>
        /// For tests: the clock the metrics judge the age of the rows by, and the scheduler the rows are
        /// evaluated on (a thread of its own without one).
        /// </summary>
        internal OnlineMetricService(IStatisticProvider frametimeStatisticProvider,
            ICaptureService captureServive,
            IEventAggregator eventAggregator,
            IOverlayEntryCore oerlayEntryCore,
            IPoweneticsService poweneticsService,
            IBenchlabService benchlabService,
            IAppConfiguration appConfiguration,
            TimeProvider timeProvider,
            IScheduler frameDataScheduler = null)
        {
            _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
            _frameDataScheduler = frameDataScheduler;
            _captureService = captureServive;
            _eventAggregator = eventAggregator;
            _overlayEntryCore = oerlayEntryCore;
            _poweneticsService = poweneticsService;
            _benchlabService = benchlabService;
            _appConfiguration = appConfiguration;

            _frametimeStatisticProvider = frametimeStatisticProvider;

            // Initialize reusable buffers
            _reusableListBufferA = new List<double>(LIST_CAPACITY);
            _reusableListBufferB = new List<double>(LIST_CAPACITY);
            _reusableListBuffer5Seconds = new List<double>(LIST_CAPACITY);

            SubscribeToUpdateSession();
            ConnectOnlineMetricDataStream();
            ResetMetrics();
        }

        private void SubscribeToUpdateSession()
        {
            _eventAggregator
                .GetEvent<PubSubEvent<ViewMessages.CurrentProcessToCapture>>()
                .Subscribe(msg =>
                {
                    lock (_currentProcessLock)
                    {
                        if (_currentProcess != msg.Process || _currentProcessId != msg.ProcessId)
                        {
                            ResetMetrics();
                        }

                        _currentProcess = msg.Process;
                        _currentProcessId = msg.ProcessId;
                        Volatile.Write(ref _currentProcessIdText, msg.ProcessId > 0
                            ? msg.ProcessId.ToString(CultureInfo.InvariantCulture) : null);
                    }
                });
        }

        // PresentMon reader thread: whether a row belongs to the selected process, by its PID column
        // as PresentMon writes it. UpdateOnlineMetrics checks name and PID again under the lock.
        internal bool IsRowOfCurrentProcess(string[] lineSplit)
        {
            string pid = Volatile.Read(ref _currentProcessIdText);
            return pid != null && lineSplit != null &&
                lineSplit.Length > PresentMonCaptureService.ProcessID_INDEX &&
                string.Equals(lineSplit[PresentMonCaptureService.ProcessID_INDEX], pid, StringComparison.Ordinal);
        }

        // Metric thread: EvaluateRealtimeMetrics looks up 16 entries; per row that was 16 lookups.
        // The first row always evaluates (a timestamp sentinel such as long.MinValue overflows in
        // the subtraction and never comes due).
        internal bool RealtimeMetricsDemanded()
        {
            if (Volatile.Read(ref _telemetryConsumers) > 0) return true;
            long now = NowMs;
            if (!_realtimeDemandChecked || now - _realtimeDemandCheckedAtMs >= REALTIME_DEMAND_CHECK_MS)
            {
                _realtimeDemand = EvaluateRealtimeMetrics();
                _realtimeDemandCheckedAtMs = now;
                _realtimeDemandChecked = true;
            }
            return _realtimeDemand;
        }

        // process.Replace(".exe", "") == name, without allocating a string per row.
        internal static bool EqualsWithoutExe(string column, string name)
        {
            if (column == null || name == null) return false;
            int c = 0, n = 0;
            while (c < column.Length)
            {
                if (c + 4 <= column.Length && string.CompareOrdinal(column, c, ".exe", 0, 4) == 0)
                {
                    c += 4;
                    continue;
                }
                if (n >= name.Length || column[c] != name[n]) return false;
                ++c;
                ++n;
            }
            return n == name.Length;
        }

        private void ConnectOnlineMetricDataStream()
        {
            // Create schedulers that we can dispose later. The two PMD ones are created on demand
            // in AttachPoweneticsStream/AttachBenchlabStream instead: each EventLoopScheduler owns
            // a dedicated thread, and without a device there is nothing for it to serve.
            _frameDataScheduler ??= new EventLoopScheduler();

            _frameDataSubscription = _captureService
                .FrameDataStream
                .Skip(1)
                .Where(IsRowOfCurrentProcess)
                .ObserveOn(_frameDataScheduler)
                .Where(x => RealtimeMetricsDemanded())
                .Subscribe(UpdateOnlineMetrics);

            ConnectPmdDataStreams();

        }

        /// <summary>
        /// Attaches the PMD data streams only while a device actually reports itself.
        /// <para>
        /// The subscriptions used to be created unconditionally in the constructor, and that is
        /// expensive on a machine without PMD hardware: <c>Buffer(TimeSpan)</c> is TIME driven, so
        /// its periodic Rx timer belongs to the SUBSCRIPTION rather than to the data flow. It keeps
        /// closing empty 50 ms windows even when no element ever arrives and the
        /// <see cref="EvaluatePmdMetrics"/> gate in front of it discards everything. Measured with
        /// no device connected: two such timers produced ~40 wake-ups per second, which cascaded
        /// through the Rx scheduler into the .NET timer queue and on into the WPF dispatcher —
        /// ~218 UI thread wake-ups per second whose cost is context switches and contention on the
        /// window manager's global lock, not computation. It showed up as periodic CPU spikes while
        /// the application sat idle.
        /// </para>
        /// Each attach also owns an <see cref="EventLoopScheduler"/>, i.e. a dedicated thread, so
        /// both are created here and released again on detach.
        /// </summary>
        private void ConnectPmdDataStreams()
        {
            _poweneticsStatusSubscription = _poweneticsService.PmdStatusStream
                .DistinctUntilChanged()
                .Subscribe(status =>
                {
                    if (status == EPmdDriverStatus.Connected) AttachPoweneticsStream();
                    else DetachPoweneticsStream();
                });

            _benchlabStatusSubscription = _benchlabService.PmdServiceStatusStream
                .DistinctUntilChanged()
                .Subscribe(status =>
                {
                    if (status == EPmdServiceStatus.Running) AttachBenchlabStream();
                    else DetachBenchlabStream();
                });

            // Both status streams are plain Subjects and replay nothing, so a device that was
            // already up before this service was constructed would never be picked up.
            if (_poweneticsService.IsServiceRunning) AttachPoweneticsStream();
            if (_benchlabService.IsServiceRunning) AttachBenchlabStream();
        }

        private void AttachPoweneticsStream()
        {
            lock (_pmdStreamLock)
            {
                if (_disposed || _poweneticsSubscription != null) return;
                _poweneticsScheduler = new EventLoopScheduler();
                _poweneticsSubscription = _poweneticsService.PmdChannelStream
                    .ObserveOn(_poweneticsScheduler)
                    .Where(_ => EvaluatePmdMetrics())
                    .Buffer(TimeSpan.FromMilliseconds(PMD_METRIC_BUFFER_MS))
                    .Subscribe(metricsData => UpdatePmdMetrics(metricsData));
            }
        }

        private void DetachPoweneticsStream()
        {
            lock (_pmdStreamLock)
            {
                _poweneticsSubscription?.Dispose();
                _poweneticsSubscription = null;
                _poweneticsScheduler?.Dispose();
                _poweneticsScheduler = null;
            }
        }

        private void AttachBenchlabStream()
        {
            lock (_pmdStreamLock)
            {
                if (_disposed || _benchlabSubscription != null) return;
                _benchlabScheduler = new EventLoopScheduler();
                _benchlabSubscription = _benchlabService.PmdSensorStream
                    .ObserveOn(_benchlabScheduler)
                    .Where(_ => EvaluatePmdMetrics())
                    .Buffer(TimeSpan.FromMilliseconds(PMD_METRIC_BUFFER_MS))
                    .Subscribe(metricsData => UpdatePmdMetrics(metricsData));
            }
        }

        private void DetachBenchlabStream()
        {
            lock (_pmdStreamLock)
            {
                _benchlabSubscription?.Dispose();
                _benchlabSubscription = null;
                _benchlabScheduler?.Dispose();
                _benchlabScheduler = null;
            }
        }

        private bool EvaluateRealtimeMetrics()
        {
            if (Volatile.Read(ref _telemetryConsumers) > 0) return true;
            try
            {
                return IsShown("OnlineAverage")
                    || IsShown("OnlineP1")
                    || IsShown("OnlineP0dot1")
                    || IsShown("OnlineP0dot2")
                    || IsShown("Online1PercentLow")
                    || IsShown("Online0dot1PercentLow")
                    || IsShown("Online0dot2PercentLow")
                    || IsShown("OnlineStutteringPercentage")
                    || IsShown("OnlineGpuActiveTimeAverage")
                    || IsShown("OnlineCpuActiveTimeAverage")
                    || IsShown("OnlineFrameTimeAverage")
                    || IsShown("OnlineGpuActiveTimePercentageDeviation")
                    || IsShown("OnlinePcLatency")
                    || IsShown("OnlineAnimationError")
                    || IsShown("OnlinePresentMode")
                    || IsShown("OnlineFrameWarp");
            }
            catch { return true; }
        }

        // An entry whose feature is switched off keeps the user's choice in ShowOnOverlay.
        private bool IsShown(string identifier)
            => _overlayEntryCore.GetRealtimeMetricEntry(identifier) is { IsEntryEnabled: true, ShowOnOverlay: true };

        private bool EvaluatePmdMetrics()
        {
            if (Volatile.Read(ref _telemetryConsumers) > 0) return true;
            try
            {
                return (_overlayEntryCore.GetRealtimeMetricEntry("PmdGpuPowerCurrent")?.ShowOnOverlay ?? false)
                    || (_overlayEntryCore.GetRealtimeMetricEntry("PmdCpuPowerCurrent")?.ShowOnOverlay ?? false)
                    || (_overlayEntryCore.GetRealtimeMetricEntry("PmdSystemPowerCurrent")?.ShowOnOverlay ?? false);

            }
            // Fail open, like EvaluateRealtimeMetrics: the entry store may not be populated yet
            // during startup, and dropping samples then would silently blank the overlay metrics.
            catch { return true; }
        }

        private void UpdateOnlineMetrics(string[] lineSplit)
        {
            string process;
            try
            {
                process = lineSplit[PresentMonCaptureService.ApplicationName_INDEX];
            }
            catch { return; }

            lock (_currentProcessLock)
            {
                if (!EqualsWithoutExe(process, _currentProcess))
                    return;
                process = _currentProcess;
            }

            if (!int.TryParse(lineSplit[PresentMonCaptureService.ProcessID_INDEX], out int processId))
            {
                ResetMetrics();
                return;
            }

            lock (_currentProcessLock)
            {
                if (_currentProcessId != processId)
                    return;
            }

            // Get dynamic indices based on configuration
            int startTimeIndex = _captureService.CPUStartQPCTimeInMs_Index;
            int gpuBusyIndex = _captureService.GpuBusy_Index;
            int cpuBusyIndex = _captureService.CpuBusy_Index;

            if (!double.TryParse(lineSplit[startTimeIndex], NumberStyles.Any, CultureInfo.InvariantCulture, out double startTime))
            {
                ResetMetrics();
                return;
            }

            // Convert start time to seconds
            startTime *= 1E-03;


            if (!double.TryParse(lineSplit[PresentMonCaptureService.MsBetweenPresents_INDEX], NumberStyles.Any, CultureInfo.InvariantCulture, out double frameTime))
            {
                ResetMetrics();
                return;
            }

            double displayedTime = 0;
            if (_appConfiguration.UseDisplayChangeMetrics || Volatile.Read(ref _telemetryConsumers) > 0)
            {
                if (!double.TryParse(lineSplit[PresentMonCaptureService.MsBetweenDisplayChange_INDEX], NumberStyles.Any, CultureInfo.InvariantCulture, out displayedTime))
                {
                    // Don't reset metrics if display change time is not available
                    displayedTime = double.NaN;
                }
            }

            if (!double.TryParse(lineSplit[gpuBusyIndex], NumberStyles.Any, CultureInfo.InvariantCulture, out double gpuActiveTime))
            {
                ResetMetrics();
                return;
            }

            if (!double.TryParse(lineSplit[cpuBusyIndex], NumberStyles.Any, CultureInfo.InvariantCulture, out double cpuActiveTime))
            {
                ResetMetrics();
                return;
            }

            double pcLatency = double.NaN;
            // Dynamic index: the running PresentMon session only carries the MsPCLatency column
            // when it was started with PC latency tracking — after a live config toggle the
            // session lags behind the config until the capture service restarts.
            int pcLatencyIndex = _captureService.MsPcLatency_Index;
            if (_appConfiguration.UsePcLatency && pcLatencyIndex >= 0 && pcLatencyIndex < lineSplit.Length)
            {
                if (!double.TryParse(lineSplit[pcLatencyIndex], NumberStyles.Any, CultureInfo.InvariantCulture, out pcLatency))
                {
                    // Don't reset metrics if PC latency if not available
                    pcLatency = double.NaN;
                }
            }

            // Written with the PC latency columns: 1 for a frame with warp markers, 0 for a matched
            // frame without them, NA for a frame PresentMon matched to no PCL markers.
            bool? frameWarp = null;
            int frameWarpIndex = _captureService.FrameWarpDetected_Index;
            if (_appConfiguration.UsePcLatency && frameWarpIndex >= 0 && frameWarpIndex < lineSplit.Length)
            {
                frameWarp = lineSplit[frameWarpIndex]?.Trim() switch
                {
                    "1" => true,
                    "0" => false,
                    _ => (bool?)null
                };
            }

            double animationError = double.NaN;
            int animationErrorIndex = _captureService.AnimationError_Index;
            if (animationErrorIndex >= 0 && animationErrorIndex < lineSplit.Length)
            {
                if (!double.TryParse(lineSplit[animationErrorIndex], NumberStyles.Any, CultureInfo.InvariantCulture, out animationError))
                {
                    // Don't reset metrics if animation error is not available
                    animationError = double.NaN;
                }
            }

            string presentMode = lineSplit.Length > PresentMonCaptureService.PresentMode_INDEX
                ? lineSplit[PresentMonCaptureService.PresentMode_INDEX]?.Trim() : null;
            if (string.IsNullOrEmpty(presentMode) || presentMode == "<error>")
                presentMode = null;

            // Selection can change while a row is being parsed. Commit only while the same
            // process is still selected, serialized with the selection's buffer reset.
            lock (_currentProcessLock)
            {
                if (_currentProcess != process || _currentProcessId != processId) return;
                if (FollowsPause(startTime))
                    ResetMetrics();

                try
                {
                    lock (_lockRealtimeMetric)
                    {
                        string runtime = lineSplit.Length > PresentMonCaptureService.PresentRuntime_INDEX
                            ? lineSplit[PresentMonCaptureService.PresentRuntime_INDEX]?.Trim() : null;
                        if (!string.IsNullOrWhiteSpace(runtime) && runtime != "<error>") _currentRuntime = runtime;
                        // n seconds window - using circular buffer for O(1) add and efficient removal
                        _measuretimesRealtimeSeconds.Add(startTime);
                        _frametimesRealtimeSeconds.Add(frameTime);
                        _displayedtimesRealtimeSeconds.Add(displayedTime);
                        _gpuActiveTimesRealtimeSeconds.Add(gpuActiveTime);
                        _cpuActiveTimesRealtimeSeconds.Add(cpuActiveTime);
                        ++_realtimeVersion;

                        // Remove old entries that exceed the metric interval
                        int metricInterval = MetricInterval;
                        if (_measuretimesRealtimeSeconds.Count > 0 &&
                            startTime - _measuretimesRealtimeSeconds.PeekFirst() > metricInterval)
                        {
                            while (_measuretimesRealtimeSeconds.Count > 0 &&
                                startTime - _measuretimesRealtimeSeconds.PeekFirst() > metricInterval)
                            {
                                _measuretimesRealtimeSeconds.RemoveFirst();
                                _frametimesRealtimeSeconds.RemoveFirst();
                                _displayedtimesRealtimeSeconds.RemoveFirst();
                                _gpuActiveTimesRealtimeSeconds.RemoveFirst();
                                _cpuActiveTimesRealtimeSeconds.RemoveFirst(); ;
                            }
                        }
                    }

                    lock (_lock1SecondMetric)
                    {
                        // 1 second window - using circular buffer for O(1) add and efficient removal
                        if (string.Equals(presentMode, _lastPresentMode, StringComparison.Ordinal))
                            presentMode = _lastPresentMode;
                        else if (presentMode != null)
                            _lastPresentMode = presentMode;
                        _measuretimes1Second.Add(startTime);
                        _pcLatency1Second.Add(pcLatency);
                        _presentModes1Second.Add(presentMode);
                        _frameWarp1Second.Add(frameWarp);

                        // Remove old entries that exceed the 1 second interval
                        if (_measuretimes1Second.Count > 0 &&
                            startTime - _measuretimes1Second.PeekFirst() > 1.0)
                        {
                            while (_measuretimes1Second.Count > 0 &&
                                startTime - _measuretimes1Second.PeekFirst() > 1.0)
                            {
                                _measuretimes1Second.RemoveFirst();
                                _pcLatency1Second.RemoveFirst();
                                _presentModes1Second.RemoveFirst();
                                _frameWarp1Second.RemoveFirst();
                            }
                        }
                    }

                    lock (_lock5SecondsMetric)
                    {
                        // 5 seconds window - using circular buffer for O(1) add and efficient removal
                        _measuretimes5Seconds.Add(startTime);
                        _frametimes5Seconds.Add(frameTime);
                        _displaytimes5Seconds.Add(displayedTime);

                        // Remove old entries that exceed the 5 second interval
                        if (_measuretimes5Seconds.Count > 0 &&
                            startTime - _measuretimes5Seconds.PeekFirst() > FIVE_SECONDS_INTERVAL_LENGTH)
                        {
                            while (_measuretimes5Seconds.Count > 0 &&
                                startTime - _measuretimes5Seconds.PeekFirst() > FIVE_SECONDS_INTERVAL_LENGTH)
                            {
                                _measuretimes5Seconds.RemoveFirst();
                                _frametimes5Seconds.RemoveFirst();
                                _displaytimes5Seconds.RemoveFirst();
                            }
                        }
                    }

                    lock (_lockAnimationErrorMetric)
                    {
                        // 250ms window - using circular buffer for O(1) add and efficient removal
                        _measuretimes500Ms.Add(startTime);
                        _animationError500Ms.Add(animationError);

                        // Remove old entries that exceed the 250ms interval
                        if (_measuretimes500Ms.Count > 0 &&
                            startTime - _measuretimes500Ms.PeekFirst() > ANIMATION_ERROR_INTERVAL_LENGTH)
                        {
                            while (_measuretimes500Ms.Count > 0 &&
                                startTime - _measuretimes500Ms.PeekFirst() > ANIMATION_ERROR_INTERVAL_LENGTH)
                            {
                                _measuretimes500Ms.RemoveFirst();
                                _animationError500Ms.RemoveFirst();
                            }
                        }
                    }
                }
                catch { ResetMetrics(); return; }

                Interlocked.Exchange(ref _lastFrameTimestampTicks, UtcNow.Ticks);
            }
        }

        // By the time of the frames, not of their arrival: PresentMon can hold back the rows of a steady game for
        // seconds (OnlineFrameTelemetrySnapshot.HoldTime), and the averages then started over.
        private bool FollowsPause(double startTime)
        {
            lock (_lockRealtimeMetric)
            {
                return _measuretimesRealtimeSeconds.Count > 0
                    && startTime - _measuretimesRealtimeSeconds.PeekLast() > PAUSE_SECONDS;
            }
        }

        private void UpdatePmdMetrics(IList<PoweneticsChannel[]> metricsData)
        {
            lock (_lockPmdMetrics)
            {
                if (metricsData.Count > 0)
                {
                    _latestPmdTelemetry = new OnlinePmdMetrics
                    {
                        TimestampUtc = UtcNow,
                        GpuPowerCurrent = GetPmdCurrentPowerByIndexGroup(metricsData, PoweneticsChannelExtensions.GPUPowerIndexGroup),
                        CpuPowerCurrent = GetPmdCurrentPowerByIndexGroup(metricsData, PoweneticsChannelExtensions.EPSPowerIndexGroup),
                        SystemPowerCurrent = GetPmdCurrentPowerByIndexGroup(metricsData, PoweneticsChannelExtensions.SystemPowerIndexGroup)
                    };
                }

                // check for max capacity to avoid memory issues
                if (_channelDataBuffer.Count + metricsData.Count > PMD_BUFFER_CAPACITY)
                {
                    int itemsToRemove = (_channelDataBuffer.Count + metricsData.Count) - PMD_BUFFER_CAPACITY;
                    _channelDataBuffer.RemoveRange(0, itemsToRemove);
                }

                _channelDataBuffer.AddRange(metricsData);
            }
        }

        private void UpdatePmdMetrics(IList<SensorSample> metricsData)
        {
            lock (_lockPmdMetrics)
            {
                if (metricsData.Count > 0)
                {
                    _latestPmdTelemetry = new OnlinePmdMetrics
                    {
                        TimestampUtc = UtcNow,
                        GpuPowerCurrent = GetPmdCurrentPowerByIndex(metricsData, _benchlabService.GpuPowerSensorIndex),
                        CpuPowerCurrent = GetPmdCurrentPowerByIndex(metricsData, _benchlabService.CpuPowerSensorIndex),
                        SystemPowerCurrent = GetPmdCurrentPowerByIndex(metricsData, _benchlabService.SytemPowerSensorIndex)
                    };
                }

                // check for max capacity to avoid memory issues
                if (_sensorDataBuffer.Count + metricsData.Count > PMD_BUFFER_CAPACITY)
                {
                    int itemsToRemove = (_sensorDataBuffer.Count + metricsData.Count) - PMD_BUFFER_CAPACITY;
                    _sensorDataBuffer.RemoveRange(0, itemsToRemove);
                }

                _sensorDataBuffer.AddRange(metricsData);
            }
        }

        private void ResetMetrics()
        {
            Interlocked.Exchange(ref _lastFrameTimestampTicks, 0);
            lock (_lockRealtimeMetric)
            {
                _currentRuntime = null;
                ++_realtimeVersion;
                ++_realtimeEpoch;
                int capacity = (int)(LIST_CAPACITY * MetricInterval / 20d);

                _frametimesRealtimeSeconds = new CircularBuffer<double>(capacity);
                _displayedtimesRealtimeSeconds = new CircularBuffer<double>(capacity);
                _measuretimesRealtimeSeconds = new CircularBuffer<double>(capacity);
                _gpuActiveTimesRealtimeSeconds = new CircularBuffer<double>(capacity);
                _cpuActiveTimesRealtimeSeconds = new CircularBuffer<double>(capacity);
            }

            lock (_lock1SecondMetric)
            {
                int capacity1Second = LIST_CAPACITY / 20;
                _measuretimes1Second = new CircularBuffer<double>(capacity1Second);
                _pcLatency1Second = new CircularBuffer<double>(capacity1Second);
                _presentModes1Second = new CircularBuffer<string>(capacity1Second);
                _frameWarp1Second = new CircularBuffer<bool?>(capacity1Second);
                _lastPresentMode = null;
            }

            lock (_lock5SecondsMetric)
            {
                int capacity5Seconds = LIST_CAPACITY / 4;

                _frametimes5Seconds = new CircularBuffer<double>(capacity5Seconds);
                _displaytimes5Seconds = new CircularBuffer<double>(capacity5Seconds);
                _measuretimes5Seconds = new CircularBuffer<double>(capacity5Seconds);
            }

            lock (_lockAnimationErrorMetric)
            {
                // 500ms at high framerate (e.g., 500fps = 250 frames per 500ms)
                int capacity500Ms = 600;

                _animationError500Ms = new CircularBuffer<double>(capacity500Ms);
                _measuretimes500Ms = new CircularBuffer<double>(capacity500Ms);
            }
        }

        public double GetOnlineFpsMetricValue(EMetric metric)
        {
            lock (_lockRealtimeMetric)
            {
                // Use frame times when calculating average fps
                var useDisplayTimes = _appConfiguration.UseDisplayChangeMetrics && metric != EMetric.Average;
                var buffer = useDisplayTimes
                    ? _displayedtimesRealtimeSeconds : _frametimesRealtimeSeconds;

                if (buffer == null || buffer.Count == 0)
                    return double.NaN;

                if (OnlineFpsWindow.Supports(metric))
                {
                    var window = CurrentFpsWindow(useDisplayTimes);
                    if (window.Count == 0 && useDisplayTimes)
                        window = CurrentFpsWindow(false);
                    // The provider rounds with the same setting (IFrametimeStatisticProviderOptions
                    // is the application configuration).
                    return window.Count == 0 ? double.NaN : window.Get(metric, _appConfiguration.FpsValuesRoundingDigits);
                }

                var samples = CopyValidTimings(buffer, _reusableListBufferA);
                if (samples.Count == 0 && useDisplayTimes)
                    samples = CopyValidTimings(_frametimesRealtimeSeconds, _reusableListBufferA);

                if (samples.Count == 0)
                    return double.NaN;

                return _frametimeStatisticProvider
                    .GetFpsMetricValue(samples, metric);
            }
        }

        // _lockRealtimeMetric held. The sorted window of one overlay refresh (OnlineFpsWindow).
        private OnlineFpsWindow CurrentFpsWindow(bool displayTimes)
        {
            var window = displayTimes ? _displaytimeWindow : _frametimeWindow;
            long now = NowMs;
            bool current = window.Epoch == _realtimeEpoch &&
                (window.Version == _realtimeVersion || now - window.LoadedAtMs < FPS_WINDOW_REUSE_MS);
            if (!current)
            {
                window.Load(displayTimes ? _displayedtimesRealtimeSeconds : _frametimesRealtimeSeconds);
                window.Version = _realtimeVersion;
                window.Epoch = _realtimeEpoch;
                window.LoadedAtMs = now;
            }
            return window;
        }

        public double GetOnlineFrameTimeMetricValue(EMetric metric)
        {
            lock (_lockRealtimeMetric)
            {
                if (_frametimesRealtimeSeconds == null || _frametimesRealtimeSeconds.Count == 0)
                    return double.NaN;

                var samples = _frametimesRealtimeSeconds.ToList(_reusableListBufferA);

                return _frametimeStatisticProvider
                    .GetFrametimeMetricValue(samples, metric);
            }
        }

        public double GetOnlineGpuActiveTimeMetricValue(EMetric metric)
        {
            lock (_lockRealtimeMetric)
            {
                if (_gpuActiveTimesRealtimeSeconds == null || _gpuActiveTimesRealtimeSeconds.Count == 0)
                    return double.NaN;

                var samples = _gpuActiveTimesRealtimeSeconds.ToList(_reusableListBufferA);

                return _frametimeStatisticProvider
                    .GetFrametimeMetricValue(samples, metric);
            }
        }

        public double GetOnlineCpuActiveTimeMetricValue(EMetric metric)
        {
            lock (_lockRealtimeMetric)
            {
                if (_cpuActiveTimesRealtimeSeconds == null || _cpuActiveTimesRealtimeSeconds.Count == 0)
                    return double.NaN;

                var samples = _cpuActiveTimesRealtimeSeconds.ToList(_reusableListBufferA);

                return _frametimeStatisticProvider
                    .GetFrametimeMetricValue(samples, metric);
            }
        }

        public double GetOnlineGpuActiveTimeDeviationMetricValue()
        {
            lock (_lockRealtimeMetric)
            {
                if (_frametimesRealtimeSeconds == null || _frametimesRealtimeSeconds.Count == 0 ||
                    _gpuActiveTimesRealtimeSeconds == null || _gpuActiveTimesRealtimeSeconds.Count == 0)
                    return double.NaN;

                var frametimeSamples = _frametimesRealtimeSeconds.ToList(_reusableListBufferA);
                var gpuActiveSamples = _gpuActiveTimesRealtimeSeconds.ToList(_reusableListBufferB);

                var frameTimeAverage = _frametimeStatisticProvider
                    .GetFrametimeMetricValue(frametimeSamples, EMetric.Average);
                var gpuActiveTimeAverage = _frametimeStatisticProvider
                    .GetFrametimeMetricValue(gpuActiveSamples, EMetric.GpuActiveAverage);

                return Math.Round(Math.Abs((gpuActiveTimeAverage - frameTimeAverage) / frameTimeAverage * 100), MidpointRounding.AwayFromZero);
            }
        }

        public double GetOnlineStutteringPercentageValue()
        {
            lock (_lock5SecondsMetric)
            {
                var useDisplayTimes = _appConfiguration.UseDisplayChangeMetrics;
                var buffer = useDisplayTimes ? _displaytimes5Seconds : _frametimes5Seconds;

                if (buffer == null || buffer.Count == 0)
                    return double.NaN;

                var samples = CopyValidTimings(buffer, _reusableListBuffer5Seconds);
                if (samples.Count == 0 && useDisplayTimes)
                    samples = CopyValidTimings(_frametimes5Seconds, _reusableListBuffer5Seconds);

                if (samples.Count == 0)
                    return double.NaN;

                return _frametimeStatisticProvider
                    .GetOnlineStutteringTimePercentage(samples, _appConfiguration.StutteringFactor);
            }
        }

        private static List<double> CopyValidTimings(IEnumerable<double> source, List<double> target)
        {
            target.Clear();
            if (source == null)
                return target;

            foreach (double timing in source)
            {
                if (timing > 0 && !double.IsNaN(timing) && !double.IsInfinity(timing))
                    target.Add(timing);
            }

            return target;
        }

        public double GetOnlinePcLatencyAverageValue()
        {
            lock (_lock1SecondMetric)
            {
                // Return NaN if no valid pc latency samples are available
                if (_pcLatency1Second == null || _pcLatency1Second.Count == 0)
                    return double.NaN;

                var validSamples = _pcLatency1Second.Where(s => !double.IsNaN(s) && s > 0).ToList();

                // Allow 60% invalid values before returning NaN
                if (validSamples.Count < _pcLatency1Second.Count * 0.4)
                    return double.NaN;

                return _frametimeStatisticProvider
                    .GetFrametimeMetricValue(validSamples, EMetric.Average);
            }
        }

        public double GetOnlineAnimationErrorValue()
        {
            lock (_lockAnimationErrorMetric)
            {
                // Return NaN if no valid animation error samples are available
                if (_animationError500Ms == null || _animationError500Ms.Count == 0)
                    return double.NaN;

                double maxAbsValue = 0d;
                double resultValue = double.NaN;

                foreach (var sample in _animationError500Ms)
                {
                    if (double.IsNaN(sample))
                        continue;

                    double absValue = Math.Abs(sample);
                    if (absValue >= maxAbsValue)
                    {
                        maxAbsValue = absValue;
                        resultValue = sample;
                    }
                }

                // Clamp to ±1000ms (1 second) to avoid extreme outliers
                if (!double.IsNaN(resultValue))
                {
                    resultValue = Math.Max(-1000d, Math.Min(1000d, resultValue));
                }

                return resultValue;
            }
        }

        // The one-second window keeps the last second the target presented, also long after it stopped.
        private bool TargetPresentedRecently()
        {
            long lastFrameTicks = Interlocked.Read(ref _lastFrameTimestampTicks);
            return lastFrameTicks != 0 && UtcNow.Ticks - lastFrameTicks <= OnlineFrameTelemetrySnapshot.HoldTime.Ticks;
        }

        public bool? GetOnlineFrameWarpDetected()
        {
            if (!TargetPresentedRecently())
                return null;

            lock (_lock1SecondMetric)
            {
                if (_frameWarp1Second == null)
                    return null;

                // One frame with warp markers proves that the game warps, frames without them prove
                // nothing: a single marker decides the second, so mixed frames do not make it flicker.
                bool? detected = null;
                foreach (var sample in _frameWarp1Second)
                {
                    if (sample == true)
                        return true;
                    if (sample.HasValue)
                        detected = false;
                }

                return detected;
            }
        }

        public string GetOnlinePresentMode()
        {
            if (!TargetPresentedRecently())
                return null;

            lock (_lock1SecondMetric)
            {
                if (_presentModes1Second == null)
                    return null;

                // The most frequent mode, not the latest: a second swapchain of the target or a
                // single composed frame must not make the entry flicker. Counted from the newest
                // present, so a tie goes to the mode the target presents with now. "Unknown" (a
                // present PresentMon could not classify) only shows when nothing else was seen.
                _presentModeVotes.Clear();
                bool sawUnknown = false;
                for (int i = _presentModes1Second.Count - 1; i >= 0; i--)
                {
                    string mode = _presentModes1Second[i];
                    if (mode == null)
                        continue;
                    if (mode == "Unknown")
                    {
                        sawUnknown = true;
                        continue;
                    }

                    int vote = 0;
                    while (vote < _presentModeVotes.Count && !string.Equals(_presentModeVotes[vote].Mode, mode, StringComparison.Ordinal))
                        vote++;
                    if (vote == _presentModeVotes.Count)
                        _presentModeVotes.Add((mode, 1));
                    else
                        _presentModeVotes[vote] = (mode, _presentModeVotes[vote].Count + 1);
                }

                // Votes are in the order of their newest present: the first of the highest wins.
                int best = -1;
                for (int vote = 0; vote < _presentModeVotes.Count; vote++)
                    if (best < 0 || _presentModeVotes[vote].Count > _presentModeVotes[best].Count)
                        best = vote;

                return best >= 0 ? _presentModeVotes[best].Mode : sawUnknown ? "Unknown" : null;
            }
        }

        public OnlinePmdMetrics GetPmdMetricsPowerCurrent()
        {
            OnlinePmdMetrics pmdMetrics;

            lock (_lockPmdMetrics)
            {
                if (_channelDataBuffer.Any())
                {
                    pmdMetrics = new OnlinePmdMetrics()
                    {
                        GpuPowerCurrent = GetPmdCurrentPowerByIndexGroup(_channelDataBuffer, PoweneticsChannelExtensions.GPUPowerIndexGroup),
                        CpuPowerCurrent = GetPmdCurrentPowerByIndexGroup(_channelDataBuffer, PoweneticsChannelExtensions.EPSPowerIndexGroup),
                        SystemPowerCurrent = GetPmdCurrentPowerByIndexGroup(_channelDataBuffer, PoweneticsChannelExtensions.SystemPowerIndexGroup),
                    };
                    _channelDataBuffer = new List<PoweneticsChannel[]>(PMD_BUFFER_CAPACITY);
                }
                else if (_sensorDataBuffer.Any())
                {
                    pmdMetrics = new OnlinePmdMetrics()
                    {
                        GpuPowerCurrent = GetPmdCurrentPowerByIndex(_sensorDataBuffer, _benchlabService.GpuPowerSensorIndex),
                        CpuPowerCurrent = GetPmdCurrentPowerByIndex(_sensorDataBuffer, _benchlabService.CpuPowerSensorIndex),
                        SystemPowerCurrent = GetPmdCurrentPowerByIndex(_sensorDataBuffer, _benchlabService.SytemPowerSensorIndex),
                    };
                    _sensorDataBuffer = new List<SensorSample>(PMD_BUFFER_CAPACITY);
                }
                else
                {
                    pmdMetrics = new OnlinePmdMetrics();
                }
            }

            return pmdMetrics;
        }

        private float GetPmdCurrentPowerByIndexGroup(IList<PoweneticsChannel[]> channelData, int[] indexGroup)
        {
            if (channelData == null || channelData.Count == 0 || indexGroup == null || indexGroup.Length == 0
                || channelData.Any(channels => channels == null || indexGroup.Any(index => index < 0 || index >= channels.Length)))
                return float.NaN;

            double sum = 0;

            foreach (var channel in channelData)
            {
                var currentChannlesSumPower = indexGroup.Sum(index => channel[index].Value);
                sum += currentChannlesSumPower;
            }

            return (float)(sum / channelData.Count);
        }

        private float GetPmdCurrentPowerByIndex(IList<SensorSample> sensorData, int index)
        {
            if (sensorData == null || sensorData.Count == 0 || index < 0
                || sensorData.Any(sample => sample?.Sensors == null || index >= sample.Sensors.Count))
                return float.NaN;

            double sum = 0;
            foreach (var sample in sensorData)
            {
                var currentChannlesSumPower = sample.Sensors[index].Value;
                sum += currentChannlesSumPower;
            }
            return (float)(sum / sensorData.Count);
        }

        public void ResetRealtimeMetrics() => ResetMetrics();

        public void SetMetricInterval() => ResetMetrics();

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
                return;

            if (disposing)
            {
                // Stop reacting to device status BEFORE tearing the data streams down, otherwise a
                // status event arriving mid-teardown could re-attach what we just released.
                _poweneticsStatusSubscription?.Dispose();
                _benchlabStatusSubscription?.Dispose();

                // Dispose subscriptions
                _frameDataSubscription?.Dispose();
                DetachPoweneticsStream();
                DetachBenchlabStream();

                // Dispose schedulers (EventLoopScheduler implements IDisposable). The two PMD
                // schedulers are owned by the detach methods above.
                (_frameDataScheduler as IDisposable)?.Dispose();

                // Clear buffers
                lock (_lockRealtimeMetric)
                {
                    _frametimesRealtimeSeconds?.Clear();
                    _displayedtimesRealtimeSeconds?.Clear();
                    _gpuActiveTimesRealtimeSeconds?.Clear();
                    _cpuActiveTimesRealtimeSeconds?.Clear();
                    _measuretimesRealtimeSeconds?.Clear();
                    _reusableListBufferA?.Clear();
                    _reusableListBufferB?.Clear();
                }

                lock (_lock5SecondsMetric)
                {
                    _frametimes5Seconds?.Clear();
                    _displaytimes5Seconds?.Clear();
                    _measuretimes5Seconds?.Clear();
                    _reusableListBuffer5Seconds?.Clear();
                }

                lock (_lock1SecondMetric)
                {
                    _pcLatency1Second?.Clear();
                    _measuretimes1Second?.Clear();
                }

                lock (_lockAnimationErrorMetric)
                {
                    _animationError500Ms?.Clear();
                    _measuretimes500Ms?.Clear();
                }

                lock (_lockPmdMetrics)
                {
                    _channelDataBuffer?.Clear();
                    _sensorDataBuffer?.Clear();
                }
            }

            _disposed = true;
        }
    }
}
