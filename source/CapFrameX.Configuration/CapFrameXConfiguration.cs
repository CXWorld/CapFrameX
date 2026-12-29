using CapFrameX.Contracts.Configuration;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using LibreHardwareMonitor.Hardware.Simulation;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Runtime.CompilerServices;

namespace CapFrameX.Configuration
{
    public class CapFrameXConfiguration : IAppConfiguration
    {
        private readonly ISettingsStorage _settingsStorage;
        private readonly ISubject<(string key, object value)> _onValueChanged = new Subject<(string key, object value)>();
        private readonly object _overlayRendererLock = new object();
        private volatile EOverlayRenderer _overlayRenderer;
        private volatile bool _overlayRendererStored;
        public IObservable<(string key, object value)> OnValueChanged => _onValueChanged.AsObservable();

        // Directories
        public string ObservedDirectory
        {
            get => GetFolder(@"MyDocuments\CapFrameX\Captures");
            set => SetFolder(value);
        }

        public string CaptureRootDirectory
        {
            get => GetFolder(@"MyDocuments\CapFrameX\Captures");
            set => SetFolder(value);
        }

        public string ScreenshotDirectory
        {
            get => GetFolder(@"MyDocuments\CapFrameX\Screenshots");
            set => SetFolder(value);
        }

        public string CloudDownloadDirectory
        {
            get => GetFolder(@"MyDocuments\CapFrameX\Captures\Cloud");
            set => SetFolder(value);
        }


        // General Settings
        public int MovingAverageWindowSize
        {
            get => Get<int>(100);
            set => Set(value);
        }

        public int IntervalAverageWindowTime
        {
            get => Get<int>(500);
            set => Set(value);
        }

        public int FpsValuesRoundingDigits
        {
            get => Get<int>(1);
            set => Set(value);
        }

        public string HardwareInfoSource
        {
            get => Get<string>("Auto");
            set => Set(value);
        }

        public string UiLanguage
        {
            get => Get<string>("en");
            set => Set(value);
        }

        public string OverlayLanguage
        {
            get => Get<string>("en");
            set => Set(value);
        }

        public string CustomCpuDescription
        {
            get => Get<string>("CPU");
            set => Set(value);
        }

        public string CustomGpuDescription
        {
            get => Get<string>("GPU");
            set => Set(value);
        }

        public string CustomRamDescription
        {
            get => Get<string>("RAM");
            set => Set(value);
        }

        public string CustomMainboardDescription
        {
            get => Get<string>("Mainboard");
            set => Set(value);
        }

        public bool StartMinimized
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool MinimizeToTray
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool Autostart
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool IsGpuAccelerationActive
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public int HorizontalGraphExportRes
        {
            get => Get<int>(1200);
            set => Set(value);
        }

        public int VerticalGraphExportRes
        {
            get => Get<int>(600);
            set => Set(value);
        }

        public string GraphicsAdapter
        {
            get => Get<string>("Auto");
            set => Set(value);
        }

        public bool UseDarkMode
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public DateTime LastAppNotificationTimestamp
        {
            get => Get<DateTime>(DateTime.MinValue);
            set => Set(value);
        }

        public bool AppNotificationsActive
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool AutoUpdateCheckActive
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public string WebservicePort
        {
            get => Get<string>("1337");
            set => Set(value);
        }

        public bool UseTBPSim
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool BenchlabUpdateCharts
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool PoweneticsUpdateCharts
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool BenchlabAutoStartPmd
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UseDisplayChangeMetrics
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UsePcLatency
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        // PresentMon rejects anything that is not a power of two, and a rejected argument keeps
        // the capture service from starting at all - so an unknown value falls back to the default.
        public int PresentMonCircularBufferSize
        {
            get => PresentMonCircularBuffer.Normalize(Get<int>(PresentMonCircularBuffer.DefaultSize));
            set => Set(PresentMonCircularBuffer.Normalize(value));
        }

        public bool UseAdlFallback
        {
            get => Get<bool>(false);
            set => Set(value);
        }


        public string PingURL
        {
            get => Get<string>("google.com");
            set => Set(value);
        }

        public bool SuppressFrameViewServiceWarning
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public string DeclinedPortableVulkanLayerSignature
        {
            get => Get<string>(string.Empty);
            set => Set(value);
        }

        public bool McpEnabled
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public string McpAccessToken
        {
            get => Get<string>(string.Empty);
            set => Set(value);
        }

        public bool WebserviceAllowRemoteAccess
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        // Record List Settings

        public bool FixedExpanderPosition
        {
            get => Get<bool>(false);
            set => Set(value);
        }
        public string RecordingListSortMemberPath
        {
            get => Get<string>("GameName");
            set => Set(value);
        }

        public string RecordingListSortDirection
        {
            get => Get<string>("Ascending");
            set => Set(value);
        }

        public bool IsRecordInfoExpanded
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public int[] RecordListHeaderOrder
        {
            get => Get<int[]>(Enumerable.Range(0, 7).ToArray());
            set => Set(value);
        }

        public bool RecordListGroupByGame
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public string[] RecordListCollapsedGames
        {
            get => Get<string[]>([]);
            set => Set(value);
        }

        public bool RecordListShowCreationTime
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool RecordListShowComment
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool RecordListShowIsAggregated
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool RecordListShowCpuName
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool RecordListShowGpuName
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool RecordListShowRamName
        {
            get => Get<bool>(true);
            set => Set(value);
        }


        // Capture Settings
        public string CaptureHotKey
        {
            get => Get<string>("F11");
            set => Set(value);
        }

        public double CaptureTime
        {
            get => Get<double>(20d);
            set => Set(value);
        }

        public bool UseGlobalCaptureTime
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public double CaptureDelay
        {
            get => Get<double>(0d);
            set => Set(value);
        }

        public string HotkeySoundMode
        {
            get => Get<string>("Voice");
            set => Set(value);
        }

        public double VoiceSoundLevel
        {
            get => Get<double>(0.25);
            set => Set(value);
        }

        public double SimpleSoundLevel
        {
            get => Get<double>(0.25);
            set => Set(value);
        }

        public string CaptureFileMode
        {
            get => Get<string>("Json");
            set => Set(value);
        }


        // Analysis Settings
        public bool AnalysisShowCpuLoad
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool AnalysisShowCpuMaxThreadLoad
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool AnalysisShowGpuLoad
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool AnalysisShowGpuPowerLimit
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool AnalysisShowPcLatency
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool AnalysisShowAnimationError
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool AnalysisShowGpuActiveChart
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool AnalysisShowCpuActiveChart
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public double StutteringFactor
        {
            get => Get<double>(2.5);
            set => Set(value);
        }

        public double StutteringThreshold
        {
            get => Get<double>(25d);
            set => Set(value);
        }

        public bool UseSingleRecordMaxStatisticParameter
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UseSingleRecord99QuantileStatisticParameter
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UseSingleRecordP95QuantileStatisticParameter
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool UseSingleRecordAverageStatisticParameter
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool UseSingleRecordGpuActiveAverageStatisticParameter
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UseSingleRecordMedianStatisticParameter
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UseSingleRecordP5QuantileStatisticParameter
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool UseSingleRecordP1QuantileStatisticParameter
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool UseSingleRecordGpuActiveP1QuantileStatisticParameter
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UseSingleRecordP0Dot1QuantileStatisticParameter
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool UseSingleRecordP0Dot2QuantileStatisticParameter
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool UseSingleRecordP1LowAverageStatisticParameter
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool UseSingleRecordGpuActiveP1LowAverageStatisticParameter
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UseSingleRecordP0Dot1LowAverageStatisticParameter
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool UseSingleRecordP1LowIntegralStatisticParameter
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UseSingleRecordP0Dot1LowIntegralStatisticParameter
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UseSingleRecordMinStatisticParameter
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UseSingleRecordAdaptiveSTDStatisticParameter
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UseSingleRecordCpuFpsPerWattParameter
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UseSingleRecordGpuFpsPerWattParameter
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UseSingleRecordAnimationErrorAverageStatisticParameter
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UseSingleRecordAnimationErrorP99StatisticParameter
        {
            // Opt-in like the Average variant: this metric only renders in frametime (ms) mode,
            // so a default of true makes an unselected row appear when switching units.
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool ShowOutlierWarning
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool ShowThresholdTimes
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool AreThresholdsReversed
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool AreThresholdValuesAbsolute
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool AnalysisRangeSliderRealTime
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        // Aggregation Settings
        public string SecondMetricAggregation
        {
            get => Get<string>("P1");
            set => Set(value);
        }

        public string ThirdMetricAggregation
        {
            get => Get<string>("P0dot2");
            set => Set(value);
        }

        public string RelatedMetricAggregation
        {
            get => Get<string>("Second");
            set => Set(value);
        }

        public int OutlierPercentageAggregation
        {
            get => Get<int>(3);
            set => Set(value);
        }


        // Overlay Settings
        public int OverlayEntryConfigurationFile
        {
            get => Get<int>(0);
            set => Set(value);
        }

        public int SelectedOverlayTemplate
        {
            get => Get<int>(0);
            set => Set(value);
        }

        public string OverlayHotKey
        {
            get => Get<string>("Alt+O");
            set => Set(value);
        }

        public string OverlayConfigHotKey
        {
            get => Get<string>("Alt+C");
            set => Set(value);
        }

        public string OverlayPositionHotkey
        {
            get => Get<string>("Alt+P");
            set => Set(value);
        }

        public string OverlayModeHotkey
        {
            get => Get<string>(string.Empty);
            set => Set(value);
        }

        public string ThreadAffinityHotkey
        {
            get => Get<string>("Control+A");
            set => Set(value);
        }

        public string ResetMetricsHotkey
        {
            get => Get<string>("Alt+M");
            set => Set(value);
        }

        public int OSDRefreshPeriod
        {
            get => Get<int>(1000);
            set => Set(value);
        }

        public int MetricInterval
        {
            get => Get<int>(20);
            set => Set(value);
        }

        public bool AutoDisableOverlay
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool UseThreadAffinity
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool OSDCustomPosition
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public int OSDPositionX
        {
            get => Get<int>(0);
            set => Set(value);
        }
        public int OSDPositionY
        {
            get => Get<int>(0);
            set => Set(value);
        }

        public bool ToggleGlobalRTSSOSD
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool UseRunHistory
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public string ResetHistoryHotkey
        {
            get => Get<string>("Alt+R");
            set => Set(value);
        }

        public string RunHistorySecondMetric
        {
            get => Get<string>("P1");
            set => Set(value);
        }

        public string RunHistoryThirdMetric
        {
            get => Get<string>("P0dot2");
            set => Set(value);
        }

        public int SelectedHistoryRuns
        {
            get => Get<int>(3);
            set => Set(value);
        }

        public bool IsOverlayActive
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool UseAggregation
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool SaveAggregationOnly
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public string OutlierHandling
        {
            get => Get<string>("Replace");
            set => Set(value);
        }

        public string RelatedMetricOverlay
        {
            get => Get<string>("Second");
            set => Set(value);
        }

        public int OutlierPercentageOverlay
        {
            get => Get<int>(3);
            set => Set(value);
        }

        public bool HideOverlay
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public EOverlayRenderer OverlayRenderer
        {
            get => ReadOverlayRenderer();
            set => SelectOverlayRenderer(_ => value);
        }

        public bool EnableHookFreeOverlay
        {
            get => OverlayRendererSelection.EnablesHookFreeOverlay(ReadOverlayRenderer());
            set => SelectOverlayRenderer(current => OverlayRendererSelection.WithHookFreeOverlay(current, value));
        }

        public string HookFreeDisplayDeviceName
        {
            get => Get<string>(string.Empty);
            set => Set(value ?? string.Empty);
        }

        public int HookFreeRefreshRate
        {
            get => NormalizeHookFreeRefreshRate(Get<int>(10));
            set => Set(NormalizeHookFreeRefreshRate(value));
        }

        private static int NormalizeHookFreeRefreshRate(int value)
        {
            return value == 1 || value == 2 || value == 5 ||
                value == 10 || value == 20 || value == 30 ||
                value == 60 || value == 120
                ? value
                : 10;
        }

        public bool EnableHookOverlay
        {
            get => OverlayRendererSelection.EnablesHookOverlay(ReadOverlayRenderer());
            set => SelectOverlayRenderer(current => OverlayRendererSelection.WithHookOverlay(current, value));
        }

        public bool HookOverlayUsePresentMonFrametimes
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool ShareOverlayCompatibilityProfiles
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public int OsdReplayBufferSize
        {
            get => Get<int>(2500);
            set => Set(Math.Max(500, Math.Min(10000, value)));
        }

        public int OsdBackgroundOpacity
        {
            get => Get<int>(97);
            set => Set(Math.Max(0, Math.Min(100, value)));
        }

        // Clamped to the range the metrics shared memory can carry: the hook receives the zoom as
        // a single byte in the header flags, so anything outside 50..200 could not be published.
        public int OsdZoom
        {
            get => Get<int>(100);
            set => Set(Math.Max(50, Math.Min(200, value)));
        }

        public bool OsdScaleWithResolution
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public const string DefaultOsdFontFamily = "Segoe UI";

        public string OsdFontFamily
        {
            get => Get<string>(DefaultOsdFontFamily);
            set => Set(string.IsNullOrWhiteSpace(value) ? DefaultOsdFontFamily : value.Trim());
        }

        public bool OsdBoldText
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool OsdFramelessGraphs
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool OsdTextOutline
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public const string DefaultOsdTextOutlineColor = "FF000000";

        public string OsdTextOutlineColor
        {
            get => Get<string>(DefaultOsdTextOutlineColor);
            set => Set(value);
        }

        public int OsdTextOutlineWidth
        {
            get => Get<int>(1);
            set => Set(value);
        }

        public string ActiveOverlayDesignProfileId
        {
            get => Get<string>(null);
            set => Set(string.IsNullOrWhiteSpace(value) ? null : value);
        }

        public string LastOverlayDesignProfileId
        {
            get => Get<string>(null);
            set => Set(string.IsNullOrWhiteSpace(value) ? null : value);
        }

        // 0..4 = cfx_osd_anchor. The native reader rejects anything outside that range and keeps
        // the previous placement, so clamping here is what makes a bad value visible as "no move".
        public int OsdAnchor
        {
            get => Get<int>(0);
            set => Set(Math.Max(0, Math.Min(OsdAnchorPositionCycle.PositionCount - 1, value)));
        }

        public int OsdMarginX
        {
            get => Get<int>(30);
            set => Set(Math.Max(0, Math.Min(2000, value)));
        }

        public int OsdMarginY
        {
            get => Get<int>(30);
            set => Set(Math.Max(0, Math.Min(2000, value)));
        }

        public bool OsdPixelOrbitEnabled
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public int OsdPixelOrbitInterval
        {
            get => Get<int>(OsdPixelOrbit.DefaultIntervalSeconds);
            set => Set(OsdPixelOrbit.ClampInterval(value));
        }

        public int OsdPixelOrbitRadius
        {
            get => Get<int>(OsdPixelOrbit.DefaultRadius);
            set => Set(OsdPixelOrbit.ClampRadius(value));
        }

        public bool UseOsdValueSmoothing
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public bool ShowSystemTimeSeconds
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        // Comparison Settings
        public string ComparisonFirstMetric
        {
            get => Get<string>("Average");
            set => Set(value);
        }

        public string ComparisonSecondMetric
        {
            get => Get<string>("P1");
            set => Set(value);
        }

        public string ComparisonThirdMetric
        {
            get => Get<string>("P0dot2");
            set => Set(value);
        }
        public string ComparisonContext
        {
            get => Get<string>("CPU");
            set => Set(value);
        }
        public string SecondComparisonContext
        {
            get => Get<string>("GPU");
            set => Set(value);
        }

        public string FirstMetricBarColor
        {
            get => Get<string>("#0271F9");
            set => Set(value);
        }
        public string SecondMetricBarColor
        {
            get => Get<string>("#7B8794");
            set => Set(value);
        }
        public string ThirdMetricBarColor
        {
            get => Get<string>("#00B8D9");
            set => Set(value);
        }
        public bool ComparisonRangeSliderRealTime
        {
            get => Get<bool>(false);
            set => Set(value);
        }
        public List<string> ComparisonLineGraphColors
        {
            get => Get<List<string>>(LineGraphColors("#FFF000B4"));
            set
            {
                _settingsStorage.SetValue(LineGraphColorsChosen, true);
                Set(value);
            }
        }

        private const string LineGraphColorsChosen = "ComparisonLineGraphColorsChosen";

        private static List<string> LineGraphColors(string last) =>
        [
            "#FF76B900", "#FFED1C24", "#FF0071C5", "#FFF17D20",
            "#FFFFB400", "#FF6400A0", "#FF9865EB", "#FF00FFFF",
            "#FFA0522D", "#FF0000CD", last
        ];

        // The last color was black, which the dark theme hides. The defaults are stored at the first
        // start, so the settings of everyone who never changed a color hold them. A black the user chose stays.
        private void ReplaceFormerLineGraphColors()
        {
            if (!TryGetStoredValue(LineGraphColorsChosen, out bool _)
                && TryGetStoredValue(nameof(ComparisonLineGraphColors), out List<string> stored)
                && stored?.SequenceEqual(LineGraphColors("#FF000000")) == true)
                _settingsStorage.SetValue(nameof(ComparisonLineGraphColors), LineGraphColors("#FFF000B4"));
        }


        // Sensor Settings
        public bool UseSensorLogging
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        public SimulationConfiguration HardwareSimulationConfiguration
        {
            get => Get<SimulationConfiguration>(new SimulationConfiguration());
            set => Set(value ?? new SimulationConfiguration());
        }

        public int SensorLoggingRefreshPeriod
        {
            get => Get<int>(250);
            set => Set(value);
        }

        public string SensorReportEvaluationMethod
        {
            get => Get<string>("Aggregate");
            set => Set(value);
        }


        // Report Settings
        public bool ReportShowAverageRow
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool ReportUsePMDValues
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public IReportDataGridColumnSettings ReportDataGridColumnSettings
        {
            get => Get<ReportDataGridColumnSettings>(new ReportDataGridColumnSettings());
            set => Set(value.Clone());
        }


        // Sync Settings
        public int InputLagOffset
        {
            get => Get<int>(10);
            set => Set(value);
        }

        public string SyncRangeLower
        {
            get => Get<string>(40.ToString());
            set => Set(value);
        }

        public string SyncRangeUpper
        {
            get => Get<string>(120.ToString());
            set => Set(value);
        }


        // Cloud Settings
        public bool ShareProcessListEntries
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public bool AutoUpdateProcessList
        {
            get => Get<bool>(true);
            set => Set(value);
        }

        // RTSS Frametimes
        public bool CaptureRTSSFrameTimes
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        // PMD Service
        public bool UseVirtualMode
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        public int DownSamplingSize
        {
            get => Get<int>(10);
            set => Set(value);
        }

        public int PmdChartRefreshPeriod
        {
            get => Get<int>(100);
            set => Set(value);
        }

        public int PmdMetricRefreshPeriod
        {
            get => Get<int>(500);
            set => Set(value);
        }

        public string DownSamplingMode
        {
            get => Get<string>("Average");
            set => Set(value);
        }

        public int ChartDownSamplingSize
        {
            get => Get<int>(4);
            set => Set(value);
        }

        public bool UsePmdDataLogging
        {
            get => Get<bool>(false);
            set => Set(value);
        }

        // General Management
        T Get<T>(T defaultValue, [CallerMemberName] string key = null)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException(key);
            }

            try
            {
                return _settingsStorage.GetValue<T>(key);
            }
            catch (KeyNotFoundException)
            {
                Set(defaultValue, key);
                return defaultValue;
            }
        }

        void Set<T>(T value, [CallerMemberName] string key = null)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException(key);
            }
            _settingsStorage.SetValue(key, value);
            _onValueChanged.OnNext((key, value));
        }

        private string GetFolder(string defaultValue, [CallerMemberName] string key = null)
        {
            string stored = Get(defaultValue, key);
            return PortableModeDetector.IsPortableMode
                ? PortableFolderSetting.FromStored(stored, AppDomain.CurrentDomain.BaseDirectory)
                : stored;
        }

        private void SetFolder(string folder, [CallerMemberName] string key = null)
        {
            _settingsStorage.SetValue(key, PortableModeDetector.IsPortableMode
                ? PortableFolderSetting.ToStored(folder, AppDomain.CurrentDomain.BaseDirectory)
                : folder);
            _onValueChanged.OnNext((key, folder));
        }

        // Up to 1.9.3 a selected folder was stored with its full path.
        private void StoreFoldersRelative()
        {
            foreach (string key in new[] { nameof(ObservedDirectory), nameof(CaptureRootDirectory), nameof(ScreenshotDirectory), nameof(CloudDownloadDirectory) })
            {
                if (TryGetStoredValue(key, out string stored))
                    _settingsStorage.SetValue(key, PortableFolderSetting.ToStored(stored, AppDomain.CurrentDomain.BaseDirectory));
            }
        }

        // Overlay renderer: the renderer is stored together with both flag mirrors, and the
        // changes are raised only once all three are written. Every subscriber therefore reads
        // the final selection, whichever key it watches; the two flags used to be written one
        // after the other and briefly selected both renderers or none.
        private void SelectOverlayRenderer(Func<EOverlayRenderer, EOverlayRenderer> select)
        {
            EOverlayRenderer previous;
            EOverlayRenderer next;
            lock (_overlayRendererLock)
            {
                previous = _overlayRenderer;
                next = select(previous);
                if (!Enum.IsDefined(typeof(EOverlayRenderer), next))
                    throw new ArgumentOutOfRangeException(nameof(OverlayRenderer), next, "Unknown overlay renderer.");
                if (next == previous)
                    return;

                StoreOverlayRenderer(next);
                _overlayRenderer = next;
                _overlayRendererStored = true;
            }

            _onValueChanged.OnNext((nameof(OverlayRenderer), next));
            bool hook = OverlayRendererSelection.EnablesHookOverlay(next);
            if (hook != OverlayRendererSelection.EnablesHookOverlay(previous))
                _onValueChanged.OnNext((nameof(EnableHookOverlay), hook));
            bool hookFree = OverlayRendererSelection.EnablesHookFreeOverlay(next);
            if (hookFree != OverlayRendererSelection.EnablesHookFreeOverlay(previous))
                _onValueChanged.OnNext((nameof(EnableHookFreeOverlay), hookFree));
        }

        // Like every other setting, the loaded selection is written on its first read, not while
        // loading: then a migrated or reconciled renderer reaches the file, and the flags with it.
        private EOverlayRenderer ReadOverlayRenderer()
        {
            if (!_overlayRendererStored)
            {
                lock (_overlayRendererLock)
                {
                    if (!_overlayRendererStored)
                    {
                        StoreOverlayRenderer(_overlayRenderer);
                        _overlayRendererStored = true;
                    }
                }
            }

            return _overlayRenderer;
        }

        private void StoreOverlayRenderer(EOverlayRenderer renderer)
        {
            _settingsStorage.SetValue(nameof(OverlayRenderer), renderer.ToString());
            _settingsStorage.SetValue(nameof(EnableHookOverlay), OverlayRendererSelection.EnablesHookOverlay(renderer));
            _settingsStorage.SetValue(nameof(EnableHookFreeOverlay), OverlayRendererSelection.EnablesHookFreeOverlay(renderer));
        }

        // Settings written before the renderer setting existed only hold the flags. A stored
        // renderer is kept unless an older build changed the flags since (after a rollback).
        private EOverlayRenderer LoadOverlayRenderer()
        {
            EOverlayRenderer? storedRenderer = null;
            if (TryGetStoredValue(nameof(OverlayRenderer), out string text)
                && Enum.TryParse(text, ignoreCase: true, out EOverlayRenderer parsed)
                && Enum.IsDefined(typeof(EOverlayRenderer), parsed))
                storedRenderer = parsed;

            return OverlayRendererSelection.Reconcile(storedRenderer,
                TryGetStoredValue(nameof(EnableHookOverlay), out bool hook) ? hook : (bool?)null,
                TryGetStoredValue(nameof(EnableHookFreeOverlay), out bool hookFree) ? hookFree : (bool?)null);
        }

        private bool TryGetStoredValue<T>(string key, out T value)
        {
            try
            {
                value = _settingsStorage.GetValue<T>(key);
                return true;
            }
            catch (KeyNotFoundException)
            {
            }
            catch (Exception error) when (error is InvalidOperationException or JsonException)
            {
                // A hand-edited value of the wrong type counts as missing.
            }

            value = default;
            return false;
        }

        public CapFrameXConfiguration(ILogger<CapFrameXConfiguration> logger, ISettingsStorage settingsStorage)
        {
            _settingsStorage = settingsStorage;
            _settingsStorage.Load().Wait();

            if (PortableModeDetector.IsPortableMode)
                StoreFoldersRelative();
            ReplaceFormerLineGraphColors();

            _overlayRenderer = LoadOverlayRenderer();
        }
    }

    public class ReportDataGridColumnSettings : IReportDataGridColumnSettings
    {
        public bool ReportShowCreationDate { get; set; } = true;
        public bool ReportShowCreationTime { get; set; } = true;
        public bool ReportShowNumberOfSamples { get; set; }
        public bool ReportShowRecordTime { get; set; }
        public bool ReportShowCpuName { get; set; }
        public bool ReportShowGpuName { get; set; }
        public bool ReportShowRamName { get; set; }
        public bool ReportShowComment { get; set; } = true;
        public bool ReportShowMaxFPS { get; set; } = true;
        public bool ReportShowP99FPS { get; set; } = true;
        public bool ReportShowP95FS { get; set; } = true;
        public bool ReportShowMedianFPS { get; set; } = true;
        public bool ReportShowAverageFPS { get; set; } = true;
        public bool ReportShowGpuActiveTimeAverage { get; set; } = false;
        public bool ReportShowP5FPS { get; set; } = true;
        public bool ReportShowP1FPS { get; set; } = true;
        public bool ReportShowGpuActiveP1FPS { get; set; } = false;
        public bool ReportShowP0Dot2FPS { get; set; } = true;
        public bool ReportShowP0Dot1FPS { get; set; } = true;
        public bool ReportShowP1LowAverageFPS { get; set; } = true;
        public bool ReportShowGpuActiveP1LowAverageFPS { get; set; } = false;
        public bool ReportShowP0Dot1LowAverageFPS { get; set; } = true;
        public bool ReportShowP1LowIntegralFPS { get; set; } = true;
        public bool ReportShowP0Dot1LowIntegralFPS { get; set; } = true;
        public bool ReportShowMinFPS { get; set; } = true;
        public bool ReportShowAnimationErrorP99 { get; set; } = true;
        public bool ReportShowAnimationErrorAverage { get; set; } = false;
        public bool ReportShowAdaptiveSTD { get; set; } = true;
        public bool ReportShowCpuFpsPerWatt { get; set; } = true;
        public bool ReportShowGpuFpsPerWatt { get; set; } = true;
        public bool ReportShowAppLatency { get; set; } = false;
        public bool ReportShowGpuActiveTimeDeviation { get; set; } = false;
        public bool ReportShowCpuMaxUsage { get; set; } = false;
        public bool ReportShowCpuPower { get; set; } = false;
        public bool ReportShowCpuMaxClock { get; set; } = false;
        public bool ReportShowCpuTemp { get; set; } = false;
        public bool ReportShowGpuUsage { get; set; } = false;
        public bool ReportShowGpuPower { get; set; } = false;
        public bool ReportShowGpuTBPSim { get; set; } = false;
        public bool ReportShowGpuClock { get; set; } = false;
        public bool ReportShowGpuTemp { get; set; } = false;

        public IReportDataGridColumnSettings Clone()
        {
            return (ReportDataGridColumnSettings)MemberwiseClone();
        }
    }
}
