using CapFrameX.Capture.Contracts;
using CapFrameX.PresentMonInterface;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;

namespace CapFrameX.Test.Mocks
{
    /// <summary>
    /// Mock implementation of ICaptureService for unit testing.
    /// Generates realistic frame timing data with configurable scenarios.
    /// </summary>
    public class MockCaptureService : ICaptureService, IDisposable
    {
        // The columns of the real service with PC latency tracking. The consumers of the rows read some of them
        // through the fixed indices of PresentMonCaptureService, so a layout of its own gave them other columns.
        private static readonly string[] Columns = PresentMonCaptureService.COLUMN_HEADER_WITH_PC_LATENCY.Split(',');

        public static readonly int ApplicationName_INDEX = Array.IndexOf(Columns, "Application");
        public static readonly int ProcessID_INDEX = Array.IndexOf(Columns, "ProcessID");
        public static readonly int SwapChainAddress_INDEX = Array.IndexOf(Columns, "SwapChainAddress");
        public static readonly int PresentRuntime_INDEX = Array.IndexOf(Columns, "PresentRuntime");
        public static readonly int SyncInterval_INDEX = Array.IndexOf(Columns, "SyncInterval");
        public static readonly int PresentFlags_INDEX = Array.IndexOf(Columns, "PresentFlags");
        public static readonly int VidPnSourceId_INDEX = Array.IndexOf(Columns, "VidPnSourceId");
        public static readonly int LayerIndex_INDEX = Array.IndexOf(Columns, "LayerIndex");
        public static readonly int AllowsTearing_INDEX = Array.IndexOf(Columns, "AllowsTearing");
        public static readonly int PresentMode_INDEX = Array.IndexOf(Columns, "PresentMode");
        public static readonly int FrameType_INDEX = Array.IndexOf(Columns, "FrameType");
        public static readonly int TimeInSeconds_INDEX = Array.IndexOf(Columns, "TimeInSeconds");
        public static readonly int MsBetweenSimulationStart_INDEX = Array.IndexOf(Columns, "MsBetweenSimulationStart");
        public static readonly int MsBetweenPresents_INDEX = Array.IndexOf(Columns, "MsBetweenPresents");
        public static readonly int MsBetweenDisplayChange_INDEX = Array.IndexOf(Columns, "MsBetweenDisplayChange");
        public static readonly int MsInPresentAPI_INDEX = Array.IndexOf(Columns, "MsInPresentAPI");
        public static readonly int MsRenderPresentLatency_INDEX = Array.IndexOf(Columns, "MsRenderPresentLatency");
        public static readonly int MsUntilDisplayed_INDEX = Array.IndexOf(Columns, "MsUntilDisplayed");
        public static readonly int MsPCLatency_INDEX = Array.IndexOf(Columns, "MsPCLatency");
        public static readonly int StartTimeInMs_INDEX = Array.IndexOf(Columns, "CPUStartQPCTimeInMs");
        public static readonly int MsBetweenAppStart_INDEX = Array.IndexOf(Columns, "MsBetweenAppStart");
        public static readonly int CpuBusy_INDEX = Array.IndexOf(Columns, "MsCPUBusy");
        public static readonly int MsCpuWait_INDEX = Array.IndexOf(Columns, "MsCPUWait");
        public static readonly int MsGpuLatency_INDEX = Array.IndexOf(Columns, "MsGPULatency");
        public static readonly int MsGpuTime_INDEX = Array.IndexOf(Columns, "MsGPUTime");
        public static readonly int GpuBusy_INDEX = Array.IndexOf(Columns, "MsGPUBusy");
        public static readonly int MsGpuWait_INDEX = Array.IndexOf(Columns, "MsGPUWait");
        public static readonly int MsAnimationError_INDEX = Array.IndexOf(Columns, "MsAnimationError");
        public static readonly int AnimationTime_INDEX = Array.IndexOf(Columns, "AnimationTime");
        public static readonly int MsFlipDelay_INDEX = Array.IndexOf(Columns, "MsFlipDelay");
        public static readonly int MsInstrumentedLatency_INDEX = Array.IndexOf(Columns, "MsInstrumentedLatency");
        public static readonly int PresentId_INDEX = Array.IndexOf(Columns, "PresentId");
        public static readonly int FrameWarpDetected_INDEX = Array.IndexOf(Columns, "PCLFrameWarpDetected");

        public string ColumnHeader => PresentMonCaptureService.COLUMN_HEADER_WITH_PC_LATENCY;

        private readonly Subject<string[]> _frameDataSubject;
        private readonly BehaviorSubject<bool> _captureServiceRunning = new BehaviorSubject<bool>(false);
        private readonly Random _random;
        private readonly List<MockProcess> _processes;
        private readonly object _lock = new object();

        private Timer _emissionTimer;
        private List<string[]> _heldRows;
        private bool _isRunning;
        private double _currentTimeInSeconds;
        private double _currentQpcTimeMs;
        private SimulationScenario _scenario;

        // State for realistic MsBetweenDisplayChange simulation
        private double _pendingDisplayDebt;  // Accumulated display time debt from stutters
        private double _lastFrameWasStutter;
        private const double DISPLAY_REFRESH_60HZ = 16.6667;
        private const double DISPLAY_REFRESH_144HZ = 6.9444;

        public Dictionary<string, int> ParameterNameIndexMapping { get; }
        public IObservable<string[]> FrameDataStream => _frameDataSubject.AsObservable();
        public Subject<bool> IsCaptureModeActiveStream { get; }

        public bool IsCaptureServiceRunning => _captureServiceRunning.Value;

        public IObservable<bool> CaptureServiceRunningStream => _captureServiceRunning.AsObservable();

        // ICaptureService dynamic index properties
        int ICaptureService.CPUStartQPCTimeInMs_Index => StartTimeInMs_INDEX;
        int ICaptureService.CpuBusy_Index => CpuBusy_INDEX;
        int ICaptureService.GpuBusy_Index => GpuBusy_INDEX;
        int ICaptureService.AnimationError_Index => MsAnimationError_INDEX;
        int ICaptureService.MsPcLatency_Index => MsPCLatency_INDEX;
        int ICaptureService.FrameWarpDetected_Index => FrameWarpDetected_INDEX;
        int ICaptureService.EtwBufferFillPct_Index => -1;
        int ICaptureService.EtwBuffersInUse_Index => -1;
        int ICaptureService.EtwTotalBuffers_Index => -1;
        int ICaptureService.EtwEventsLost_Index => -1;
        int ICaptureService.EtwBuffersLost_Index => -1;
        int ICaptureService.ValidLineLength => Columns.Length;

        /// <summary>
        /// Current simulation scenario. Can be changed during capture.
        /// </summary>
        public SimulationScenario Scenario
        {
            get => _scenario;
            set => _scenario = value;
        }

        /// <summary>
        /// Interval in milliseconds between frame emissions.
        /// Set to 0 for immediate emission (useful for synchronous tests).
        /// </summary>
        public int EmissionIntervalMs { get; set; } = 16;

        /// <summary>
        /// Stamp frames with the current QPC time instead of a timeline starting at 0. CaptureManager
        /// compares frame times with the QPC time of the capture start, so tests of the capture
        /// window need frames on that clock.
        /// </summary>
        public bool UseRealQpcTime { get; set; }

        /// <summary>
        /// Creates a new MockCaptureService with a specific random seed for reproducible tests.
        /// </summary>
        public MockCaptureService(int? seed = null)
        {
            _random = seed.HasValue ? new Random(seed.Value) : new Random();
            _frameDataSubject = new Subject<string[]>();
            IsCaptureModeActiveStream = new Subject<bool>();
            _processes = new List<MockProcess>();
            _scenario = SimulationScenario.Stable60Fps;

            ParameterNameIndexMapping = new Dictionary<string, int>
            {
                { "ApplicationName", ApplicationName_INDEX },
                { "ProcessID", ProcessID_INDEX },
                { "MsBetweenPresents", MsBetweenPresents_INDEX },
                { "MsBetweenDisplayChange", MsBetweenDisplayChange_INDEX },
                { "MsPCLatency", MsPCLatency_INDEX },
                { "CPUStartQPCTimeInMs", StartTimeInMs_INDEX },
                { "MsCPUBusy", CpuBusy_INDEX },
                { "MsGPUBusy", GpuBusy_INDEX }
            };
        }

        /// <summary>
        /// Adds a mock process to simulate capturing.
        /// </summary>
        public void AddProcess(string name, int processId, string swapChainAddress = "0x00000001")
        {
            lock (_lock)
            {
                _processes.Add(new MockProcess
                {
                    Name = name,
                    ProcessId = processId,
                    SwapChainAddress = swapChainAddress
                });
            }
        }

        /// <summary>
        /// Removes a mock process from simulation.
        /// </summary>
        public void RemoveProcess(int processId)
        {
            lock (_lock)
            {
                _processes.RemoveAll(p => p.ProcessId == processId);
            }
        }

        public bool StartCaptureService(IServiceStartInfo startinfo)
        {
            if (_isRunning) return false;

            _isRunning = true;
            _currentTimeInSeconds = 0;
            _currentQpcTimeMs = 0;
            _pendingDisplayDebt = 0;
            _lastFrameWasStutter = 0;

            // Emit header first
            EmitHeader();
            _captureServiceRunning.OnNext(true);

            if (EmissionIntervalMs > 0)
            {
                _emissionTimer = new Timer(
                    _ => EmitFrameData(),
                    null,
                    EmissionIntervalMs,
                    EmissionIntervalMs);
            }

            IsCaptureModeActiveStream.OnNext(true);
            return true;
        }

        public bool StopCaptureService()
        {
            if (!_isRunning) return false;

            _isRunning = false;
            _emissionTimer?.Dispose();
            _emissionTimer = null;

            _captureServiceRunning.OnNext(false);
            IsCaptureModeActiveStream.OnNext(false);
            return true;
        }

        public IEnumerable<(string, int)> GetAllFilteredProcesses(HashSet<string> filter)
        {
            lock (_lock)
            {
                return _processes
                    .Where(p => !filter.Contains(p.Name))
                    .Select(p => (p.Name, p.ProcessId))
                    .ToList();
            }
        }

        /// <summary>
        /// Present statistics returned by <see cref="GetProcessActivity"/>; empty unless a test
        /// sets them, like a capture service that measures nothing.
        /// </summary>
        public List<CaptureProcessActivity> ProcessActivity { get; } = new List<CaptureProcessActivity>();

        /// <summary>
        /// Calls of <see cref="GetProcessActivity"/>, i.e. runs of the automatic target selection.
        /// </summary>
        public int ProcessActivityRequests { get; private set; }

        public IReadOnlyList<CaptureProcessActivity> GetProcessActivity()
        {
            lock (_lock)
            {
                ProcessActivityRequests++;
                return ProcessActivity.ToArray();
            }
        }

        /// <summary>
        /// Manually emit a single frame of data for synchronous testing.
        /// </summary>
        public void EmitSingleFrame()
        {
            EmitFrameData();
        }

        /// <summary>
        /// Emit multiple frames synchronously for testing.
        /// </summary>
        public void EmitFrames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                EmitFrameData();
            }
        }

        /// <summary>
        /// Emit a custom frame with specific values.
        /// </summary>
        /// <param name="applicationName">Application name</param>
        /// <param name="processId">Process ID</param>
        /// <param name="msBetweenPresents">Frame time in ms</param>
        /// <param name="msBetweenDisplayChange">Display change time in ms. If null, defaults to msBetweenPresents + small variance.</param>
        /// <param name="cpuBusy">CPU busy time in ms</param>
        /// <param name="gpuBusy">GPU busy time in ms</param>
        public void EmitCustomFrame(string applicationName, int processId, double msBetweenPresents,
            double? msBetweenDisplayChange = null, double cpuBusy = 5.0, double gpuBusy = 10.0,
            string swapChain = "0x00000001")
        {
            double displayChange = msBetweenDisplayChange ?? (msBetweenPresents + _random.NextDouble() * 1.0);
            _currentTimeInSeconds += msBetweenPresents / 1000.0;
            AdvanceQpcTime(msBetweenPresents);

            var frameData = CreateFrameData(applicationName, processId, swapChain,
                msBetweenPresents, displayChange, cpuBusy, gpuBusy);
            Deliver(frameData);
        }

        /// <summary>
        /// Keeps the rows back until <see cref="ReleaseHeldRows"/>. The rows of PresentMon arrive in
        /// waves too, seconds after their frames.
        /// </summary>
        public void HoldRows() => _heldRows = new List<string[]>();

        public void ReleaseHeldRows()
        {
            var rows = _heldRows;
            _heldRows = null;
            rows.ForEach(Deliver);
        }

        private void Deliver(string[] row)
        {
            if (_heldRows != null)
                _heldRows.Add(row);
            else
                _frameDataSubject.OnNext(row);
        }

        private void AdvanceQpcTime(double frameTime)
        {
            _currentQpcTimeMs = UseRealQpcTime
                ? Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency * 1000.0
                : _currentQpcTimeMs + frameTime;
        }

        private void EmitHeader()
        {
            // The real PresentMon emits a CSV header first - we skip it in mock
            // as subscribers typically skip the first line
        }

        private void EmitFrameData()
        {
            if (!_isRunning) return;

            List<MockProcess> currentProcesses;
            lock (_lock)
            {
                currentProcesses = _processes.ToList();
            }

            if (currentProcesses.Count == 0) return;

            foreach (var process in currentProcesses)
            {
                var (frameTime, displayChange, cpuBusy, gpuBusy) = GenerateRealisticMetrics();

                _currentTimeInSeconds += frameTime / 1000.0;
                AdvanceQpcTime(frameTime);

                var frameData = CreateFrameData(
                    process.Name,
                    process.ProcessId,
                    process.SwapChainAddress,
                    frameTime,
                    displayChange,
                    cpuBusy,
                    gpuBusy);

                Deliver(frameData);
            }
        }

        private (double frameTime, double displayChange, double cpuBusy, double gpuBusy) GenerateRealisticMetrics()
        {
            double baseFrameTime;
            double frameTimeVariance;
            double spikeChance;
            double baseCpuBusy;
            double baseGpuBusy;
            bool isStutter = false;

            switch (_scenario)
            {
                case SimulationScenario.Stable60Fps:
                    baseFrameTime = 16.67;   // ~60 FPS
                    frameTimeVariance = 0.5;
                    spikeChance = 0.02;
                    baseCpuBusy = 4.0;
                    baseGpuBusy = 12.0;
                    break;

                case SimulationScenario.Stable144Fps:
                    baseFrameTime = 6.94;    // ~144 FPS
                    frameTimeVariance = 0.3;
                    spikeChance = 0.03;
                    baseCpuBusy = 2.5;
                    baseGpuBusy = 5.5;
                    break;

                case SimulationScenario.Unstable30To60Fps:
                    baseFrameTime = 16.67 + (_random.NextDouble() * 16.67);  // 30-60 FPS
                    frameTimeVariance = 5.0;
                    spikeChance = 0.15;
                    baseCpuBusy = 8.0;
                    baseGpuBusy = 20.0;
                    break;

                case SimulationScenario.GpuBound:
                    baseFrameTime = 20.0;    // ~50 FPS, GPU limited
                    frameTimeVariance = 2.0;
                    spikeChance = 0.05;
                    baseCpuBusy = 3.0;
                    baseGpuBusy = 18.5;      // GPU near frame time = bottleneck
                    break;

                case SimulationScenario.CpuBound:
                    baseFrameTime = 25.0;    // ~40 FPS, CPU limited
                    frameTimeVariance = 3.0;
                    spikeChance = 0.08;
                    baseCpuBusy = 22.0;      // CPU near frame time = bottleneck
                    baseGpuBusy = 8.0;
                    break;

                case SimulationScenario.Stuttering:
                    // Periodic stutters every ~30 frames
                    isStutter = _random.NextDouble() < 0.033;
                    baseFrameTime = isStutter ? 50.0 + (_random.NextDouble() * 100) : 16.67;
                    frameTimeVariance = isStutter ? 20.0 : 1.0;
                    spikeChance = 0.0;
                    baseCpuBusy = isStutter ? 40.0 : 5.0;
                    baseGpuBusy = isStutter ? 45.0 : 12.0;
                    break;

                case SimulationScenario.HighFpsLowLatency:
                    baseFrameTime = 4.17;    // ~240 FPS
                    frameTimeVariance = 0.2;
                    spikeChance = 0.01;
                    baseCpuBusy = 1.5;
                    baseGpuBusy = 3.0;
                    break;

                case SimulationScenario.VSync60:
                    // V-Sync locked at 60, very consistent
                    baseFrameTime = 16.67;
                    frameTimeVariance = 0.1;
                    spikeChance = 0.005;
                    baseCpuBusy = 5.0;
                    baseGpuBusy = 10.0;
                    break;

                default:
                    baseFrameTime = 16.67;
                    frameTimeVariance = 1.0;
                    spikeChance = 0.05;
                    baseCpuBusy = 5.0;
                    baseGpuBusy = 10.0;
                    break;
            }

            // Apply Gaussian-like variance using Box-Muller transform
            double u1 = 1.0 - _random.NextDouble();
            double u2 = 1.0 - _random.NextDouble();
            double gaussian = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);

            double frameTime = baseFrameTime + (gaussian * frameTimeVariance);

            // Random spike simulation (also counts as stutter for display change)
            if (_random.NextDouble() < spikeChance)
            {
                frameTime *= 1.5 + _random.NextDouble();  // 1.5x to 2.5x spike
                isStutter = true;
            }

            // Ensure positive frame time (minimum 1ms)
            frameTime = Math.Max(1.0, frameTime);

            // CPU/GPU busy with some variance
            double cpuBusy = baseCpuBusy + (gaussian * baseCpuBusy * 0.15);
            double gpuBusy = baseGpuBusy + (gaussian * baseGpuBusy * 0.2);

            // Clamp to reasonable ranges
            cpuBusy = Math.Max(0.1, Math.Min(frameTime * 0.95, cpuBusy));
            gpuBusy = Math.Max(0.1, Math.Min(frameTime * 0.98, gpuBusy));

            // Calculate MsBetweenDisplayChange based on scenario
            double displayChange = CalculateDisplayChange(frameTime, isStutter);

            return (frameTime, displayChange, cpuBusy, gpuBusy);
        }

        /// <summary>
        /// Calculates realistic MsBetweenDisplayChange based on frame timing and display behavior.
        /// </summary>
        private double CalculateDisplayChange(double frameTime, bool isStutter)
        {
            double displayChange;

            switch (_scenario)
            {
                case SimulationScenario.VSync60:
                    // V-Sync: Display changes are quantized to refresh intervals
                    // Frames are held until the next vsync, so display change is always ~16.67ms
                    displayChange = DISPLAY_REFRESH_60HZ + (_random.NextDouble() * 0.3 - 0.15);
                    break;

                case SimulationScenario.Stable144Fps:
                    // At 144Hz, display changes quantize to ~6.94ms intervals
                    // But if frame time > refresh, we might skip a vsync
                    if (frameTime <= DISPLAY_REFRESH_144HZ)
                    {
                        displayChange = DISPLAY_REFRESH_144HZ + (_random.NextDouble() * 0.2 - 0.1);
                    }
                    else
                    {
                        // Frame took longer, quantize to next available refresh
                        int refreshPeriods = (int)Math.Ceiling(frameTime / DISPLAY_REFRESH_144HZ);
                        displayChange = refreshPeriods * DISPLAY_REFRESH_144HZ + (_random.NextDouble() * 0.2 - 0.1);
                    }
                    break;

                case SimulationScenario.HighFpsLowLatency:
                    // Low latency mode: display changes track frame times closely
                    // Minimal buffering, frames displayed ASAP
                    displayChange = frameTime + (_random.NextDouble() * 0.5);
                    break;

                case SimulationScenario.Stuttering:
                    if (isStutter)
                    {
                        // During a stutter: frame is delayed significantly
                        // Display change matches the long frame time (frame held on screen)
                        // But also accumulate "debt" - subsequent frames will catch up
                        _pendingDisplayDebt += frameTime - DISPLAY_REFRESH_60HZ;
                        displayChange = frameTime + (_random.NextDouble() * 2.0);
                        _lastFrameWasStutter = frameTime;
                    }
                    else if (_pendingDisplayDebt > 0)
                    {
                        // Recovery frames after stutter: very short display changes
                        // as buffered frames are displayed in quick succession
                        double recovery = Math.Min(_pendingDisplayDebt, DISPLAY_REFRESH_60HZ * 0.7);
                        displayChange = Math.Max(1.0, DISPLAY_REFRESH_60HZ - recovery + (_random.NextDouble() * 1.0));
                        _pendingDisplayDebt -= recovery;
                        if (_pendingDisplayDebt < 1.0) _pendingDisplayDebt = 0;
                    }
                    else
                    {
                        // Normal frame during stuttering scenario
                        displayChange = frameTime + (_random.NextDouble() * 1.5 - 0.5);
                    }
                    break;

                case SimulationScenario.Unstable30To60Fps:
                    // Unstable scenario: display changes have high variance
                    // Sometimes frames queue up, sometimes they're displayed immediately
                    if (_random.NextDouble() < 0.1)
                    {
                        // Occasional frame queue buildup
                        displayChange = frameTime * (0.5 + _random.NextDouble() * 0.3);
                    }
                    else if (_random.NextDouble() < 0.1)
                    {
                        // Occasional display delay
                        displayChange = frameTime * (1.2 + _random.NextDouble() * 0.5);
                    }
                    else
                    {
                        displayChange = frameTime + (_random.NextDouble() * 3.0 - 1.0);
                    }
                    break;

                case SimulationScenario.GpuBound:
                case SimulationScenario.CpuBound:
                    // Bound scenarios: frames often wait for vsync after completion
                    // Display change tends to be slightly higher than frame time
                    double jitter = _random.NextDouble() * 2.0;
                    displayChange = frameTime + jitter;

                    // Occasionally quantize to vsync
                    if (_random.NextDouble() < 0.3)
                    {
                        int vsyncs = (int)Math.Ceiling(frameTime / DISPLAY_REFRESH_60HZ);
                        displayChange = vsyncs * DISPLAY_REFRESH_60HZ + (_random.NextDouble() * 0.5);
                    }
                    break;

                case SimulationScenario.Stable60Fps:
                default:
                    // Stable scenario: display change closely tracks frame time
                    // Small variance from compositor/display pipeline
                    displayChange = frameTime + (_random.NextDouble() * 1.0 - 0.3);
                    break;
            }

            // Ensure minimum display change (can't be negative or zero)
            return Math.Max(0.5, displayChange);
        }

        private string[] CreateFrameData(string appName, int processId, string swapChain,
            double msBetweenPresents, double msBetweenDisplayChange, double cpuBusy, double gpuBusy)
        {
            var data = new string[Columns.Length];

            // Fill all fields with realistic values
            data[ApplicationName_INDEX] = appName;
            data[ProcessID_INDEX] = processId.ToString(CultureInfo.InvariantCulture);
            data[SwapChainAddress_INDEX] = swapChain;
            data[PresentRuntime_INDEX] = "DXGI";
            data[SyncInterval_INDEX] = "1";
            data[PresentFlags_INDEX] = "0";
            data[VidPnSourceId_INDEX] = "0";
            data[LayerIndex_INDEX] = "0";
            data[AllowsTearing_INDEX] = "1";
            data[PresentMode_INDEX] = "Hardware: Independent Flip";
            data[FrameType_INDEX] = "Application";
            data[TimeInSeconds_INDEX] = _currentTimeInSeconds.ToString("F6", CultureInfo.InvariantCulture);
            data[MsBetweenSimulationStart_INDEX] = msBetweenPresents.ToString("F4", CultureInfo.InvariantCulture);
            data[MsBetweenPresents_INDEX] = msBetweenPresents.ToString("F4", CultureInfo.InvariantCulture);
            data[MsBetweenDisplayChange_INDEX] = msBetweenDisplayChange.ToString("F4", CultureInfo.InvariantCulture);
            data[MsInPresentAPI_INDEX] = (0.1 + _random.NextDouble() * 0.3).ToString("F4", CultureInfo.InvariantCulture);
            data[MsRenderPresentLatency_INDEX] = (msBetweenPresents * 0.8).ToString("F4", CultureInfo.InvariantCulture);
            data[MsUntilDisplayed_INDEX] = (msBetweenPresents * 1.2).ToString("F4", CultureInfo.InvariantCulture);
            data[MsPCLatency_INDEX] = (msBetweenPresents * 2.5 + _random.NextDouble() * 5).ToString("F4", CultureInfo.InvariantCulture);
            data[StartTimeInMs_INDEX] = _currentQpcTimeMs.ToString("F4", CultureInfo.InvariantCulture);
            data[MsBetweenAppStart_INDEX] = msBetweenPresents.ToString("F4", CultureInfo.InvariantCulture);
            data[CpuBusy_INDEX] = cpuBusy.ToString("F4", CultureInfo.InvariantCulture);
            data[MsCpuWait_INDEX] = Math.Max(0, msBetweenPresents - cpuBusy).ToString("F4", CultureInfo.InvariantCulture);
            data[MsGpuLatency_INDEX] = (gpuBusy * 0.3).ToString("F4", CultureInfo.InvariantCulture);
            data[MsGpuTime_INDEX] = gpuBusy.ToString("F4", CultureInfo.InvariantCulture);
            data[GpuBusy_INDEX] = gpuBusy.ToString("F4", CultureInfo.InvariantCulture);
            data[MsGpuWait_INDEX] = Math.Max(0, msBetweenPresents - gpuBusy).ToString("F4", CultureInfo.InvariantCulture);
            data[MsAnimationError_INDEX] = "0.0000";
            data[AnimationTime_INDEX] = "0";
            data[MsFlipDelay_INDEX] = (0.1 + _random.NextDouble() * 0.2).ToString("F4", CultureInfo.InvariantCulture);
            data[MsInstrumentedLatency_INDEX] = "0.0000";
            data[PresentId_INDEX] = "0";
            data[FrameWarpDetected_INDEX] = "NA";

            return data;
        }

        public void Dispose()
        {
            StopCaptureService();
            _frameDataSubject?.Dispose();
            _captureServiceRunning?.Dispose();
            IsCaptureModeActiveStream?.Dispose();
        }

        private class MockProcess
        {
            public string Name { get; set; }
            public int ProcessId { get; set; }
            public string SwapChainAddress { get; set; }
        }
    }

    /// <summary>
    /// Predefined simulation scenarios for realistic frame timing patterns.
    /// </summary>
    public enum SimulationScenario
    {
        /// <summary>
        /// Stable 60 FPS with minimal variance (~16.67ms frame time).
        /// </summary>
        Stable60Fps,

        /// <summary>
        /// Stable 144 FPS gaming scenario (~6.94ms frame time).
        /// </summary>
        Stable144Fps,

        /// <summary>
        /// Unstable performance ranging from 30-60 FPS with high variance.
        /// </summary>
        Unstable30To60Fps,

        /// <summary>
        /// GPU-bound scenario where GPU busy time approaches frame time.
        /// </summary>
        GpuBound,

        /// <summary>
        /// CPU-bound scenario where CPU busy time approaches frame time.
        /// </summary>
        CpuBound,

        /// <summary>
        /// Periodic stuttering with occasional long frames.
        /// </summary>
        Stuttering,

        /// <summary>
        /// High FPS (240) with low latency, typical of esports games.
        /// </summary>
        HighFpsLowLatency,

        /// <summary>
        /// V-Sync locked at 60 FPS with very consistent frame delivery.
        /// </summary>
        VSync60
    }
}
