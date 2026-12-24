using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Data;
using CapFrameX.Data;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.Extensions;
using CapFrameX.Extensions.NetStandard;
using CapFrameX.MVVM.Dialogs;
using CapFrameX.Sensor.Reporting;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;
using CapFrameX.Statistics.PlotBuilder.Contracts;
using CapFrameX.ViewModel.SubModels;
using GongSolutions.Wpf.DragDrop;
using LiveCharts;
using LiveCharts.Defaults;
using LiveCharts.Wpf;
using Microsoft.Extensions.Logging;
using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using OxyPlot.Legends;
using Prism.Commands;
using Prism.Events;
using Prism.Mvvm;
using Prism.Navigation.Regions;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Media;
using ComparisonCollection = System.Collections.ObjectModel
    .ObservableCollection<CapFrameX.ViewModel.ComparisonRecordInfoWrapper>;
using DragDropEffects = System.Windows.DragDropEffects;
using FontWeights = OxyPlot.FontWeights;
using IDropTarget = GongSolutions.Wpf.DragDrop.IDropTarget;
using Point = CapFrameX.Statistics.NetStandard.Point;

namespace CapFrameX.ViewModel
{
    public partial class ComparisonViewModel : BindableBase, INavigationAware, IDropTarget
    {
        private static readonly int PART_LENGTH = 42;

        private readonly IStatisticProvider _frametimeStatisticProvider;
        private readonly IFrametimeAnalyzer _frametimeAnalyzer;
        private readonly IEventAggregator _eventAggregator;
        private readonly IAppConfiguration _appConfiguration;
        private readonly RecordManager _recordManager;
        private readonly ILogger<ComparisonViewModel> _logger;

        private const double BARCHART_FACTOR_ONE_METRIC = 1.6;
        private const double BARCHART_FACTOR_TWO_METRICS = 1.1;

        private PlotModel _comparisonFrametimesModel;
        private PlotModel _comparisonFpsModel;
        private PlotModel _comparisonDistributionModel;
        private SeriesCollection _comparisonRowChartSeriesCollection;
        private SeriesCollection _comparisonRowChartSeriesCollectionLegend;
        private SeriesCollection _varianceStatisticCollection;
        private string[] _comparisonRowChartLabels;
        private Func<double, string> _percentageFormatter;
        private SeriesCollection _comparisonLShapeCollection;
        private string _comparisonItemControlHeight = "300";
        private string _columnChartYAxisTitle = CxLang.T("ComparisonViewModel_FPS");
        private ComparisonColorManager _comparisonColorManager = new ComparisonColorManager();
        private bool _useEventMessages;
        private string _remainingRecordingTime;
        private double _firstSeconds;
        private double _lastSeconds;
        private bool _isContextLegendActive = true;
        private double _maxRecordingTime;
        private bool _doUpdateCharts = true;
        private double _barChartHeight;
        private double _varianceChartHeight;
        private bool _hasComparisonItems;
        private TabItem _selectedChartItem;
        private bool _isSortModeAscending = false;
        private string _selectedSortMetric = "First Metric";
        private Func<double, string> _comparisonColumnChartFormatter;
        private bool _colorPickerVisibility;
        private EMetric _selectedFirstMetric = EMetric.Average;
        private EMetric _selectedSecondMetric = EMetric.P1;
        private EMetric _selectedThirdMetric = EMetric.P0dot2;
        private EComparisonContext _selectedComparisonContext = EComparisonContext.DateTime;
        private EComparisonContext _selectedSecondComparisonContext = EComparisonContext.None;
        private string _currentGameName;
        private bool _hasUniqueGameNames;
        private bool _useComparisonGrouping;
        private bool _useComparisonRelativeMode;
        private bool _isRangeSliderActive;
        private bool _messageDialogContentIsOpen;
        private MessageDialog _messageDialogContent;
        private string _messageText;
        private int _barMaxValue;
        private int _barMinValue;
        private double _legendFontSizeFactor = 1.0;
        private double _varianceBarMinValue;
        private bool _varianceAutoScaling;
        private bool _showCustomTitle;
        private string _selectedChartView = "Frametimes";
        private EFilterMode _selectedFilterMode;
        private string _lShapeYaxisLabel = CxLang.T("DataViewModel_FrametimesMs") + Environment.NewLine + " ";
        private bool _showGpuActiveLineCharts;
        private bool _isDistributionChartDirty = true;
        private bool _isFpsChartDirty = true;
        private bool _isFrametimeChartDirty = true;
        private bool _useDisplayChangeSamplesForComparison;
        // Kept as a key (LocalizedText) so the text follows a UI language change.
        private LocalizedText _comparisonMetricSourceDescription = new LocalizedText("ComparisonViewModel_SourcePresents");
        private bool _isComparisonMetricSourceFallback;
        private readonly CoalescedUpdate _rangeSliderUpdate;

        public Array FirstMetricItems => Enum.GetValues(typeof(EMetric))
            .Cast<EMetric>().Where(metric => metric != EMetric.None && metric != EMetric.GpuActiveAverage && metric != EMetric.GpuActiveOnePercentLowAverage && metric != EMetric.GpuActiveP1)
            .ToArray();

        public Array SecondMetricItems => Enum.GetValues(typeof(EMetric))
            .Cast<EMetric>().Where(metric => metric != EMetric.GpuActiveAverage && metric != EMetric.GpuActiveOnePercentLowAverage && metric != EMetric.GpuActiveP1)
            .ToArray();
        public Array ThirdMetricItems => Enum.GetValues(typeof(EMetric))
            .Cast<EMetric>().Where(metric => metric != EMetric.GpuActiveAverage && metric != EMetric.GpuActiveOnePercentLowAverage && metric != EMetric.GpuActiveP1)
            .ToArray();

        public Array ComparisonContextItems => Enum.GetValues(typeof(EComparisonContext))
            .Cast<EComparisonContext>()
            .ToArray();

        public Array FilterModes => Enum.GetValues(typeof(EFilterMode))
            .Cast<EFilterMode>()
            .Where(filter => filter != EFilterMode.RawPlusAverage)
            .ToArray();

        public ISubject<Unit> ResetLShapeChart = new Subject<Unit>();


        public Func<double, string> PercentageFormatter
        {
            get { return _percentageFormatter; }
            set
            {
                _percentageFormatter = value;
                RaisePropertyChanged();
            }
        }

        public ComparisonColorManager ComparisonColorManager
            => _comparisonColorManager;

        public IEventAggregator EventAggregator
            => _eventAggregator;

        public EMetric SelectedFirstMetric
        {
            get { return _selectedFirstMetric; }
            set
            {
                _appConfiguration.ComparisonFirstMetric =
                    value.ConvertToString();
                _selectedFirstMetric = value;
                RaisePropertyChanged();
                OnMetricChanged();
            }
        }

        public EMetric SelectedSecondMetric
        {
            get { return _selectedSecondMetric; }
            set
            {
                _appConfiguration.ComparisonSecondMetric =
                    value.ConvertToString();
                _selectedSecondMetric = value;
                RaisePropertyChanged();
                OnMetricChanged();
            }
        }
        public EMetric SelectedThirdMetric
        {
            get { return _selectedThirdMetric; }
            set
            {
                _appConfiguration.ComparisonThirdMetric =
                    value.ConvertToString();
                _selectedThirdMetric = value;
                RaisePropertyChanged();
                OnMetricChanged();
            }
        }

        public EComparisonContext SelectedComparisonContext
        {
            get { return _selectedComparisonContext; }
            set
            {
                _appConfiguration.ComparisonContext =
                    value.ConvertToString();
                _selectedComparisonContext = value;
                RaisePropertyChanged();
                OnComparisonContextChanged();
            }
        }

        public EComparisonContext SelectedSecondComparisonContext
        {
            get { return _selectedSecondComparisonContext; }
            set
            {
                _appConfiguration.SecondComparisonContext =
                    value.ConvertToString();
                _selectedSecondComparisonContext = value;
                RaisePropertyChanged();
                OnComparisonContextChanged();
            }
        }

        public Func<double, string> ComparisonColumnChartFormatter
        {
            get { return _comparisonColumnChartFormatter; }
            set
            {
                _comparisonColumnChartFormatter = value;
                RaisePropertyChanged();
            }
        }

        public PlotModel ComparisonFrametimesModel
        {
            get { return _comparisonFrametimesModel; }
            set
            {
                _comparisonFrametimesModel = value;
                RaisePropertyChanged();
            }
        }

        public PlotModel ComparisonFpsModel
        {
            get { return _comparisonFpsModel; }
            set
            {
                _comparisonFpsModel = value;
                RaisePropertyChanged();
            }
        }
        public PlotModel ComparisonDistributionModel
        {
            get { return _comparisonDistributionModel; }
            set
            {
                _comparisonDistributionModel = value;
                RaisePropertyChanged();
            }
        }


        public SeriesCollection ComparisonRowChartSeriesCollection
        {
            get { return _comparisonRowChartSeriesCollection; }
            set
            {
                _comparisonRowChartSeriesCollection = value;
                RaisePropertyChanged();
            }
        }

        public SeriesCollection ComparisonRowChartSeriesCollectionLegend
        {
            get { return _comparisonRowChartSeriesCollectionLegend; }
            set
            {
                _comparisonRowChartSeriesCollectionLegend = value;
                RaisePropertyChanged();
            }
        }

        public SeriesCollection ComparisonLShapeCollection
        {
            get { return _comparisonLShapeCollection; }
            set
            {
                _comparisonLShapeCollection = value;
                RaisePropertyChanged();
            }
        }
        public SeriesCollection VarianceStatisticCollection
        {
            get { return _varianceStatisticCollection; }
            set
            {
                _varianceStatisticCollection = value;
                RaisePropertyChanged();
            }
        }

        public string ComparisonLShapeYAxisLabel
        {
            get { return _lShapeYaxisLabel; }
            set
            {
                _lShapeYaxisLabel = value;
                RaisePropertyChanged();
            }

        }

        public string[] ComparisonRowChartLabels
        {
            get { return _comparisonRowChartLabels; }
            set
            {
                _comparisonRowChartLabels = value;
                RaisePropertyChanged();
            }
        }

        public string ComparisonItemControlHeight
        {
            get { return _comparisonItemControlHeight; }
            set
            {
                _comparisonItemControlHeight = value;
                RaisePropertyChanged();
            }
        }

        public string RemainingRecordingTime
        {
            get { return _remainingRecordingTime; }
            set
            {
                _remainingRecordingTime = value;
                RaisePropertyChanged();
            }
        }

        public string ColumnChartYAxisTitle
        {
            get { return _columnChartYAxisTitle; }
            set
            {
                _columnChartYAxisTitle = value;
                RaisePropertyChanged();
            }
        }

        public string ComparisonMetricSourceDescription => _comparisonMetricSourceDescription.Resolve();

        private void SetComparisonMetricSourceDescription(LocalizedText description)
        {
            _comparisonMetricSourceDescription = description;
            RaisePropertyChanged(nameof(ComparisonMetricSourceDescription));
        }

        public bool IsComparisonMetricSourceFallback
        {
            get { return _isComparisonMetricSourceFallback; }
            private set
            {
                if (_isComparisonMetricSourceFallback == value)
                    return;

                _isComparisonMetricSourceFallback = value;
                RaisePropertyChanged();
            }
        }

        public double BarChartHeight
        {
            get { return _barChartHeight; }
            set
            {
                _barChartHeight = value;
                RaisePropertyChanged();
            }
        }

        public double VarianceChartHeight
        {
            get { return _varianceChartHeight; }
            set
            {
                _varianceChartHeight = value;
                RaisePropertyChanged();
            }
        }

        public bool HasComparisonItems
        {
            get { return _hasComparisonItems; }
            set
            {
                _hasComparisonItems = value;
                RaisePropertyChanged();
            }
        }

        public bool ColorPickerVisibility
        {
            get { return _colorPickerVisibility; }
            set
            {
                _colorPickerVisibility = value;
                RaisePropertyChanged();
            }
        }

        public double MaxRecordingTime
        {
            get { return _maxRecordingTime; }
            set
            {
                _maxRecordingTime = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(MinRangeSliderRange));
            }
        }

        public double MinRangeSliderRange
        {
            get { return MaxRecordingTime * 0.05; }
        }

        public double FirstSeconds
        {
            get { return _firstSeconds; }
            set
            {
                _firstSeconds = value;
                RaisePropertyChanged();
                RemainingRecordingTime = "(" + Math.Round(LastSeconds - _firstSeconds, 2, MidpointRounding.AwayFromZero)
                    .ToString("0.00", CultureInfo.InvariantCulture) + " s)";

                SetChartUpdateFlags();

                if (ComparisonRangeSliderRealTime)
                    _rangeSliderUpdate?.Request();
            }
        }

        public double LastSeconds
        {
            get { return _lastSeconds; }
            set
            {
                _lastSeconds = value;
                RaisePropertyChanged();
                RemainingRecordingTime = "(" + Math.Round(_lastSeconds - FirstSeconds, 2, MidpointRounding.AwayFromZero)
                    .ToString("0.00", CultureInfo.InvariantCulture) + " s)";

                SetChartUpdateFlags();

                if (ComparisonRangeSliderRealTime)
                    _rangeSliderUpdate?.Request();
            }
        }

        public bool IsContextLegendActive
        {
            get { return _isContextLegendActive; }
            set
            {
                _isContextLegendActive = value;

                SetChartUpdateFlags();
                RaisePropertyChanged();
                OnShowContextLegendChanged();
            }
        }

        public TabItem SelectedChartItem
        {
            get { return _selectedChartItem; }
            set
            {
                _selectedChartItem = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(IsBarChartTabActive));
                RaisePropertyChanged(nameof(IsLineChartTabActive));
                RaisePropertyChanged(nameof(IsVarianceChartTabActive));
                RaisePropertyChanged(nameof(IsDistributionTabActive));
                OnChartItemChanged();
                UpdateChartsSafely();

                if (!IsLineChartTabActive && !IsDistributionTabActive)
                {
                    SortComparisonItems();
                }
            }
        }

        public bool IsSortModeAscending
        {
            get { return _isSortModeAscending; }
            set
            {
                _isSortModeAscending = value;
                RaisePropertyChanged();
                OnSortModeChanged();
            }
        }

        public string CurrentGameName
        {
            get { return _currentGameName; }
            set
            {
                _currentGameName = value;
                RaisePropertyChanged();
            }
        }

        public bool HasUniqueGameNames
        {
            get { return _hasUniqueGameNames; }
            set
            {
                _hasUniqueGameNames = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(ShowGameNameTitle));
            }
        }

        public bool ShowGameNameTitle
            => HasUniqueGameNames && !ShowCustomTitle;

        public bool UseComparisonGrouping
        {
            get { return _useComparisonGrouping; }
            set
            {
                _useComparisonGrouping = value;
                RaisePropertyChanged();
                OnComparisonGroupingChanged();
            }
        }

        public bool UseComparisonRelativeMode
        {
            get { return _useComparisonRelativeMode; }
            set
            {
                _useComparisonRelativeMode = value;
                RaisePropertyChanged();
            }
        }

        public bool IsRangeSliderActive
        {
            get { return _isRangeSliderActive; }
            set
            {
                _isRangeSliderActive = value;
                RaisePropertyChanged();
                if (!value)
                    OnRangeSliderChanged();
            }
        }

        public MessageDialog MessageDialogContent
        {
            get { return _messageDialogContent; }
            set
            {
                _messageDialogContent = value;
                RaisePropertyChanged();
            }
        }

        public bool MessageDialogContentIsOpen
        {
            get { return _messageDialogContentIsOpen; }
            set
            {
                _messageDialogContentIsOpen = value;
                RaisePropertyChanged();
            }
        }

        public string MessageText
        {
            get { return _messageText; }
            set
            {
                _messageText = value;
                RaisePropertyChanged();
            }
        }

        public int BarMaxValue
        {
            get { return _barMaxValue; }
            set
            {
                _barMaxValue = value;
                BarMinValue = (int)(-value * 0.05);
                RaisePropertyChanged();
            }
        }

        public int BarMinValue
        {
            get { return _barMinValue; }
            set
            {
                _barMinValue = value;
                RaisePropertyChanged();
            }
        }

        public double VarianceBarMinValue
        {
            get { return _varianceBarMinValue; }
            set
            {
                _varianceBarMinValue = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(VarianceChartSeparators));
            }
        }

        public bool VarianceAutoScaling
        {
            get { return _varianceAutoScaling; }
            set
            {
                _varianceAutoScaling = value;
                RaisePropertyChanged();
                SetVarianceBarMinValues();
            }
        }

        public bool ShowCustomTitle
        {
            get { return _showCustomTitle; }
            set
            {
                _showCustomTitle = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(ShowGameNameTitle));
            }
        }

        public string SelectedChartView
        {
            get { return _selectedChartView; }
            set
            {
                _selectedChartView = value;
                if (value == "Frametimes" || value == "GPU Frametimes")
                    ComparisonLShapeYAxisLabel = CxLang.T("ComparisonViewModel_Frametimes") + Environment.NewLine + " ";
                else
                    ComparisonLShapeYAxisLabel = "FPS" + Environment.NewLine + " ";
                RaisePropertyChanged();
                UpdateChartsSafely();
            }
        }

        public EFilterMode SelectedFilterMode
        {
            get { return _selectedFilterMode; }
            set
            {
                _selectedFilterMode = value;
                RaisePropertyChanged();
                OnFilterModeChanged();
            }
        }

        /// <summary>
        /// Stroke thickness a freshly built frametime series has. Owned here so that the mouse
        /// highlight can restore an absolute value instead of subtracting its own delta again.
        /// </summary>
        internal double FrametimeSeriesStrokeThickness => 1.5;

        internal double FpsSeriesStrokeThickness
            => SelectedFilterMode == EFilterMode.TimeIntervalAverage ? 3 : 1.5;

        internal double DistributionSeriesStrokeThickness => 2;

        public string SelectedSortMetric
        {
            get { return _selectedSortMetric; }
            set
            {
                _selectedSortMetric = value;
                RaisePropertyChanged();
                OnSortModeChanged();
            }
        }

        public bool MetricAndLabelOptionsEnabled => ComparisonRecords.Count > 0;

        public double VarianceChartSeparators
        {
            get
            {
                double steps;

                if (_varianceBarMinValue >= 0.99)
                    steps = 0.001;
                else if (_varianceBarMinValue >= 0.982)
                    steps = 0.002;
                else if (_varianceBarMinValue >= 0.96)
                    steps = 0.005;
                else if (_varianceBarMinValue >= 0.92)
                    steps = 0.01;
                else if (_varianceBarMinValue >= 0.85)
                    steps = 0.02;
                else if (_varianceBarMinValue >= 0.6)
                    steps = 0.05;
                else if (_varianceBarMinValue >= 0.15)
                    steps = 0.1;
                else
                    steps = 0.2;

                return steps;
            }
        }

        public double LegendFontSizeFactor
        {
            get { return _legendFontSizeFactor; }
            set
            {
                _legendFontSizeFactor = value;
                _isFrametimeChartDirty = true;
                _isFpsChartDirty = true;
                _isDistributionChartDirty = true;
                RaisePropertyChanged();
                InitializePlotModels();
                UpdateChartsSafely();
            }
        }

        public bool ShowGpuActiveLineCharts
        {
            get { return _showGpuActiveLineCharts; }
            set
            {
                _showGpuActiveLineCharts = value;
                IsFpsChartDirty = true;
                IsFrametimeChartDirty = true;
                RaisePropertyChanged();
                UpdateChartsSafely();
            }
        }

        public Color FirstMetricBarColor
        {
            get { return (Color)ColorConverter.ConvertFromString(_appConfiguration.FirstMetricBarColor); }
            set
            {
                _appConfiguration.FirstMetricBarColor = value.ToString();
                OnRowSeriesColorChanged();
                RaisePropertyChanged();
            }
        }

        public Color SecondMetricBarColor
        {
            get { return (Color)ColorConverter.ConvertFromString(_appConfiguration.SecondMetricBarColor); }
            set
            {
                _appConfiguration.SecondMetricBarColor = value.ToString(); ;
                OnRowSeriesColorChanged();
                RaisePropertyChanged();
            }
        }

        public Color ThirdMetricBarColor
        {
            get { return (Color)ColorConverter.ConvertFromString(_appConfiguration.ThirdMetricBarColor); }
            set
            {
                _appConfiguration.ThirdMetricBarColor = value.ToString();
                OnRowSeriesColorChanged();
                RaisePropertyChanged();
            }
        }

        public bool ComparisonRangeSliderRealTime
        {
            get { return _appConfiguration.ComparisonRangeSliderRealTime; }
            set
            {
                _appConfiguration.ComparisonRangeSliderRealTime = value;
                RaisePropertyChanged();
            }
        }


        public bool IsBarChartTabActive
        {
            get { return SelectedChartItem?.Tag is EChartTab chart && chart == EChartTab.BarCharts; }
        }

        public bool IsLineChartTabActive
        {
            get { return SelectedChartItem?.Tag is EChartTab chart && chart == EChartTab.LineCharts; }
        }

        public bool IsVarianceChartTabActive
        {
            get { return SelectedChartItem?.Tag is EChartTab chart && chart == EChartTab.Variances; }
        }

        public bool IsDistributionTabActive
        {
            get { return SelectedChartItem?.Tag is EChartTab chart && chart == EChartTab.Distribution; }
        }

        public bool IsDistributionChartDirty
        {
            get { return _isDistributionChartDirty; }
            set
            {
                _isDistributionChartDirty = value;
                RaisePropertyChanged();
            }
        }
        public bool IsFpsChartDirty
        {
            get { return _isFpsChartDirty; }
            set
            {
                _isFpsChartDirty = value;
                RaisePropertyChanged();
            }
        }
        public bool IsFrametimeChartDirty
        {
            get { return _isFrametimeChartDirty; }
            set
            {
                _isFrametimeChartDirty = value;
                RaisePropertyChanged();
            }
        }

        public ObservableCollection<ComparisonColorItems> LineGraphColors { get; set; }

        public ICommand RemoveAllComparisonsCommand { get; }

        public ICommand SaveFrametimePlotAsSVG { get; }

        public ICommand SaveFPSPlotAsSVG { get; }

        public ICommand SaveFrametimePlotAsPNG { get; }

        public ICommand SaveFPSPlotAsPNG { get; }

        public ICommand SaveDistributionPlotAsSVG { get; }

        public ICommand SaveDistributionPlotAsPNG { get; }

        public ComparisonCollection ComparisonRecords { get; private set; }
            = new ComparisonCollection();

        public double BarChartMaxRowHeight { get; private set; } = 25;

        public SortMetricOption[] SortMetricItemsSource { get; } =
        {
            new SortMetricOption("First Metric", CxLang.T("ComparisonViewModel_SortFirstMetric")),
            new SortMetricOption("Second Metric", CxLang.T("ComparisonViewModel_SortSecondMetric")),
            new SortMetricOption("Third Metric", CxLang.T("ComparisonViewModel_SortThirdMetric")),
            new SortMetricOption("Comment Label", CxLang.T("ComparisonViewModel_SortCommentLabel")),
            new SortMetricOption("CPU Label", CxLang.T("ComparisonViewModel_SortCPULabel")),
            new SortMetricOption("GPU Label", CxLang.T("ComparisonViewModel_SortGPULabel"))
        };

        private void RefreshSortMetricNames()
        {
            SortMetricItemsSource[0].DisplayName = CxLang.T("ComparisonViewModel_SortFirstMetric");
            SortMetricItemsSource[1].DisplayName = CxLang.T("ComparisonViewModel_SortSecondMetric");
            SortMetricItemsSource[2].DisplayName = CxLang.T("ComparisonViewModel_SortThirdMetric");
            SortMetricItemsSource[3].DisplayName = CxLang.T("ComparisonViewModel_SortCommentLabel");
            SortMetricItemsSource[4].DisplayName = CxLang.T("ComparisonViewModel_SortCPULabel");
            SortMetricItemsSource[5].DisplayName = CxLang.T("ComparisonViewModel_SortGPULabel");
        }

        public Array LegendFontSizeItemsSource => new[] { 1, 1.5, 2 };

        public ComparisonViewModel(IStatisticProvider frametimeStatisticProvider,
            IFrametimeAnalyzer frametimeAnalyzer,
            IEventAggregator eventAggregator,
            IAppConfiguration appConfiguration,
            RecordManager recordManager,
            ILogger<ComparisonViewModel> logger)
        {
            _frametimeStatisticProvider = frametimeStatisticProvider;
            _frametimeAnalyzer = frametimeAnalyzer;
            _eventAggregator = eventAggregator;
            _appConfiguration = appConfiguration;
            _recordManager = recordManager;
            _logger = logger;

            RemoveAllComparisonsCommand = new DelegateCommand(OnRemoveAllComparisons);
            ComparisonLShapeCollection = new SeriesCollection();
            MessageDialogContent = new MessageDialog();
            SaveFrametimePlotAsSVG = new DelegateCommand(() => OnSavePlotAsImage("frametimes", "svg"));
            SaveFPSPlotAsSVG = new DelegateCommand(() => OnSavePlotAsImage("fps", "svg"));
            SaveDistributionPlotAsSVG = new DelegateCommand(() => OnSavePlotAsImage("distribution", "svg"));
            SaveFrametimePlotAsPNG = new DelegateCommand(() => OnSavePlotAsImage("frametimes", "png"));
            SaveFPSPlotAsPNG = new DelegateCommand(() => OnSavePlotAsImage("fps", "png"));
            SaveDistributionPlotAsPNG = new DelegateCommand(() => OnSavePlotAsImage("distribution", "png"));

            ComparisonColumnChartFormatter = value => value.ToString(string.Format("F{0}",
            _appConfiguration.FpsValuesRoundingDigits), CultureInfo.InvariantCulture);
            PercentageFormatter = value => (100 * value).ToString("0.##", CultureInfo.InvariantCulture) + "%";
            SelectedComparisonContext = _appConfiguration.ComparisonContext.ConvertToEnum<EComparisonContext>();
            SelectedSecondComparisonContext = _appConfiguration.SecondComparisonContext.ConvertToEnum<EComparisonContext>();

            CxLang.Instance.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(CxLang.UiLanguage))
                {
                    RefreshSortMetricNames();
                    RaisePropertyChanged(nameof(ComparisonMetricSourceDescription));
                    UpdateComparisonMetricSourceLabels();
                    UpdateVarianceTitles();
                    ComparisonFrametimesModel?.InvalidatePlot(false);
                    ComparisonFpsModel?.InvalidatePlot(false);
                    ComparisonDistributionModel?.InvalidatePlot(false);
                }
            };

            InitializeMetricsFromConfig();
            SetRowSeries();
            SetVarianceSeries();
            SubscribeToSelectRecord();
            SubscribeToUpdateRecordInfos();
            SubscribeToThemeChanged();
            // Real time range updates redraw at most every 75 ms while the slider is dragged. Throttle
            // only redrew after 75 ms without a change, so a drag drew nothing until it stopped.
            _rangeSliderUpdate = new CoalescedUpdate(TimeSpan.FromMilliseconds(75),
                new System.Reactive.Concurrency.SynchronizationContextScheduler(
                    new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher)),
                UpdateChartsSafely);

            var configurationChanges = _appConfiguration.OnValueChanged;
            if (configurationChanges != null)
            {
                configurationChanges
                    .Where(change => change.key == nameof(IAppConfiguration.UseDisplayChangeMetrics))
                    .ObserveOnDispatcher()
                    .Subscribe(_ =>
                    {
                        SetChartUpdateFlags();
                        UpdateChartsSafely();
                    }, error => _logger?.LogError(error,
                        "The comparison display-metric update subscription stopped unexpectedly."));
            }

            LineGraphColors = new ObservableCollection<ComparisonColorItems>(
                _appConfiguration.ComparisonLineGraphColors
                    .Select(c => new ComparisonColorItems
                    {
                        Color = (Color)ColorConverter.ConvertFromString(c)
                    })
            );

            SetLineGraphColors();
        }

        private void InitializePlotModels()
        {
            // Frametimes
            ComparisonFrametimesModel = new PlotModel
            {
                Culture = CultureInfo.InvariantCulture,
                // Automatic left margin, so long tick labels never push the axis title out.
                PlotMargins = new OxyThickness(double.NaN, 10, 10, 70),
                PlotAreaBorderColor = _appConfiguration.UseDarkMode ? OxyColor.FromArgb(100, 204, 204, 204) : OxyColor.FromArgb(50, 30, 30, 30),
                TextColor = _appConfiguration.UseDarkMode ? OxyColors.White : OxyColors.Black,
                DefaultFontSize = 13 * _legendFontSizeFactor
            };

            ComparisonFrametimesModel.Legends.Add(new TopLegend()
            {
                SeriesInvisibleTextColor = _appConfiguration.UseDarkMode ? OxyColors.White : OxyColors.Black
            });

            //Axes
            //X
            ComparisonFrametimesModel.Axes.Add(new LinearAxis()
            {
                Key = "xAxis",
                Position = OxyPlot.Axes.AxisPosition.Bottom,
                Title = CxLang.T("ComparisonViewModel_RecordingTimeS"),
                AxisTitleDistance = 10,
                FontSize = 13,
                MajorGridlineStyle = LineStyle.Solid,
                MajorGridlineThickness = 1,
                MajorGridlineColor = _appConfiguration.UseDarkMode ? OxyColor.FromArgb(40, 204, 204, 204) : OxyColor.FromArgb(20, 30, 30, 30),
                MinorTickSize = 0,
                MajorTickSize = 0

            });

            //Y
            ComparisonFrametimesModel.Axes.Add(new LinearAxis()
            {
                Key = "yAxis",
                Position = OxyPlot.Axes.AxisPosition.Left,
                Title = CxLang.T("ComparisonViewModel_FrametimeMs"),
                AxisTitleDistance = 10,
                FontSize = 13,
                MajorGridlineStyle = LineStyle.Solid,
                MajorGridlineThickness = 1,
                MajorGridlineColor = _appConfiguration.UseDarkMode ? OxyColor.FromArgb(40, 204, 204, 204) : OxyColor.FromArgb(20, 30, 30, 30),
                AbsoluteMinimum = 0,
                MinorTickSize = 0,
                MajorTickSize = 0
            });

            // FPS
            ComparisonFpsModel = new PlotModel
            {
                Culture = CultureInfo.InvariantCulture,
                PlotMargins = new OxyThickness(double.NaN, 10, 10, 70),
                PlotAreaBorderColor = _appConfiguration.UseDarkMode ? OxyColor.FromArgb(40, 204, 204, 204) : OxyColor.FromArgb(20, 30, 30, 30),
                TextColor = _appConfiguration.UseDarkMode ? OxyColors.White : OxyColors.Black,
                DefaultFontSize = 13 * _legendFontSizeFactor
            };

            ComparisonFpsModel.Legends.Add(new TopLegend()
            {
                SeriesInvisibleTextColor = _appConfiguration.UseDarkMode ? OxyColors.White : OxyColors.Black
            });

            //Axes
            //X
            ComparisonFpsModel.Axes.Add(new LinearAxis()
            {
                Key = "xAxis",
                Position = OxyPlot.Axes.AxisPosition.Bottom,
                Title = CxLang.T("ComparisonViewModel_RecordingTimeS2"),
                AxisTitleDistance = 10,
                FontSize = 13,
                MajorGridlineStyle = LineStyle.Solid,
                MajorGridlineThickness = 1,
                MajorGridlineColor = _appConfiguration.UseDarkMode ? OxyColor.FromArgb(40, 204, 204, 204) : OxyColor.FromArgb(20, 30, 30, 30),
                MinorTickSize = 0,
                MajorTickSize = 0
            });

            //Y
            ComparisonFpsModel.Axes.Add(new LinearAxis()
            {
                Key = "yAxis",
                Position = OxyPlot.Axes.AxisPosition.Left,
                Title = CxLang.T("ComparisonViewModel_FPS1S"),
                AxisTitleDistance = 10,
                FontSize = 13,
                MajorGridlineStyle = LineStyle.Solid,
                MajorGridlineThickness = 1,
                MajorGridlineColor = _appConfiguration.UseDarkMode ? OxyColor.FromArgb(40, 204, 204, 204) : OxyColor.FromArgb(20, 30, 30, 30),
                AbsoluteMinimum = 0,
                MinorTickSize = 0,
                MajorTickSize = 0
            });


            // Distribution
            ComparisonDistributionModel = new PlotModel
            {
                Culture = CultureInfo.InvariantCulture,
                PlotMargins = new OxyThickness(double.NaN, 10, 10, 70),
                PlotAreaBorderColor = _appConfiguration.UseDarkMode ? OxyColor.FromArgb(40, 204, 204, 204) : OxyColor.FromArgb(20, 30, 30, 30),
                TextColor = _appConfiguration.UseDarkMode ? OxyColors.White : OxyColors.Black,
                DefaultFontSize = 13 * _legendFontSizeFactor
            };

            ComparisonDistributionModel.Legends.Add(new TopLegend()
            {
                SeriesInvisibleTextColor = _appConfiguration.UseDarkMode ? OxyColors.White : OxyColors.Black
            });

            //Axes
            //X
            ComparisonDistributionModel.Axes.Add(new LinearAxis()
            {
                Key = "xAxis",
                Position = OxyPlot.Axes.AxisPosition.Bottom,
                Title = CxLang.T("ComparisonViewModel_FrameTimeMs2"),
                AxisTitleDistance = 10,
                FontSize = 13,
                MajorGridlineStyle = LineStyle.Solid,
                MajorGridlineThickness = 1,
                MajorGridlineColor = _appConfiguration.UseDarkMode ? OxyColor.FromArgb(40, 204, 204, 204) : OxyColor.FromArgb(20, 30, 30, 30),
                MinorTickSize = 0,
                MajorTickSize = 0,
                Maximum = 40,
                AbsoluteMinimum = 0
            });

            //Y
            ComparisonDistributionModel.Axes.Add(new LinearAxis()
            {
                Key = "yAxis",
                Position = OxyPlot.Axes.AxisPosition.Left,
                Title = CxLang.T("ComparisonViewModel_FrameTimeDistribution"),
                AxisTitleDistance = 10,
                FontSize = 13,
                MajorGridlineStyle = LineStyle.Solid,
                MajorGridlineThickness = 1,
                MajorGridlineColor = _appConfiguration.UseDarkMode ? OxyColor.FromArgb(40, 204, 204, 204) : OxyColor.FromArgb(20, 30, 30, 30),
                AbsoluteMinimum = 0,
                Maximum = 20,
                AbsoluteMaximum = 101,
                MinorTickSize = 0,
                MajorTickSize = 0,
                MajorStep = 2
            });

            ComparisonDistributionModel.Annotations.Clear();
            var refreshRates = new List<int> { 30, 60, 90, 120, 144, 240 };

            foreach (var rate in refreshRates)
            {

                LineAnnotation Line = new LineAnnotation()
                {
                    StrokeThickness = 2,
                    Color = OxyColors.Gray,
                    Type = LineAnnotationType.Vertical,
                    Text = rate + " Hz",
                    FontWeight = FontWeights.Bold,
                    FontSize = 10,
                    TextColor = OxyColor.FromRgb(150, 150, 150),
                    TextOrientation = AnnotationTextOrientation.Horizontal,
                    TextHorizontalAlignment = OxyPlot.HorizontalAlignment.Left,
                    TextVerticalAlignment = OxyPlot.VerticalAlignment.Middle,
                    TextPadding = -40,
                    TextMargin = 7,
                    X = 1000.0 / rate
                };
                ComparisonDistributionModel.Annotations.Add(Line); ;
            }

            UpdateComparisonMetricSourceLabels();
        }

        private void SetRowSeries()
        {
            double fontSizeLabels = 12;

            double firstRowHeight = BarChartMaxRowHeight;
            double secondRowHeight = BarChartMaxRowHeight;
            double thirdRowHeight = BarChartMaxRowHeight;

            if (SelectedSecondMetric == EMetric.None && SelectedThirdMetric == EMetric.None)
            {
                firstRowHeight = BarChartMaxRowHeight * BARCHART_FACTOR_ONE_METRIC;
                fontSizeLabels = 13;
            }
            else if (SelectedThirdMetric == EMetric.None || SelectedThirdMetric == EMetric.None)
            {
                firstRowHeight = BarChartMaxRowHeight * BARCHART_FACTOR_TWO_METRICS;
                secondRowHeight = firstRowHeight;
                thirdRowHeight = firstRowHeight;
            }

            ComparisonRowChartSeriesCollection = new SeriesCollection()
            {
                new RowSeries
                {
                    Values = new ChartValues<double>(),
                    Fill = new SolidColorBrush(FirstMetricBarColor),
                    HighlightFill = new SolidColorBrush(CreateHighlightColor(FirstMetricBarColor)),
                    //HighlightFill = new SolidColorBrush(Color.FromRgb(122, 192, 247)),
                    FontSize = fontSizeLabels,
                    Stroke= Brushes.Transparent,
                    StrokeThickness = 2,
                    DataLabels = true,
                    MaxRowHeigth = firstRowHeight,
                    RowPadding = 0,
                    UseRelativeMode = true
                }
            };

            if (SelectedSecondMetric != EMetric.None)
            {
                // second metric
                ComparisonRowChartSeriesCollection.Add(
                    new RowSeries
                    {
                        Values = new ChartValues<double>(),
                        Fill = new SolidColorBrush(SecondMetricBarColor),
                        HighlightFill = new SolidColorBrush(CreateHighlightColor(SecondMetricBarColor)),
                        //HighlightFill = new SolidColorBrush(Color.FromRgb(245, 164, 98)),
                        FontSize = fontSizeLabels,
                        Stroke = Brushes.Transparent,
                        StrokeThickness = 2,
                        DataLabels = true,
                        MaxRowHeigth = secondRowHeight,
                        RowPadding = 0,
                        UseRelativeMode = true
                    });
            }

            if (SelectedThirdMetric != EMetric.None)
            {
                // third metric
                ComparisonRowChartSeriesCollection.Add(
                    new RowSeries
                    {
                        Values = new ChartValues<double>(),
                        Fill = new SolidColorBrush(ThirdMetricBarColor),
                        HighlightFill = new SolidColorBrush(CreateHighlightColor(ThirdMetricBarColor)),
                        //HighlightFill = new SolidColorBrush(Color.FromRgb(245, 217, 128)),
                        FontSize = fontSizeLabels,
                        Stroke = Brushes.Transparent,
                        StrokeThickness = 2,
                        DataLabels = true,
                        MaxRowHeigth = thirdRowHeight,
                        RowPadding = 0,
                        UseRelativeMode = true
                    });
            }


            // Second SeriesCollection to show the legend for the main SeriesCollection
            ComparisonRowChartSeriesCollectionLegend = new SeriesCollection()
            {
                new RowSeries
                {
                    Title = GetDescriptionAndFpsUnit(SelectedFirstMetric),
                    Values = new ChartValues<double>(),
                    Fill = new SolidColorBrush(FirstMetricBarColor)
                    //Fill = new SolidColorBrush(Color.FromRgb(34, 151, 243)),
                }
            };

            if (SelectedSecondMetric != EMetric.None)
            {
                // second metric
                ComparisonRowChartSeriesCollectionLegend.Add(
                new RowSeries
                {
                    Title = GetDescriptionAndFpsUnit(SelectedSecondMetric),
                    Values = new ChartValues<double>(),
                    Fill = new SolidColorBrush(SecondMetricBarColor)
                    //Fill = new SolidColorBrush(Color.FromRgb(241, 125, 32)),
                });
            }

            if (SelectedThirdMetric != EMetric.None)
            {
                // third metric
                ComparisonRowChartSeriesCollectionLegend.Add(
                new RowSeries
                {
                    Title = GetDescriptionAndFpsUnit(SelectedThirdMetric),
                    Values = new ChartValues<double>(),
                    Fill = new SolidColorBrush(ThirdMetricBarColor)
                    //Fill = new SolidColorBrush(Color.FromRgb(255, 180, 0)),
                });
            }
        }

        private void UpdateVarianceTitles()
        {
            var names = VarianceRanges.Names;
            for (int i = 0; i < names.Length; i++)
                ((StackedRowSeries)VarianceStatisticCollection[i]).Title = names[i];
        }

        private void SetVarianceSeries()
        {
            var ranges = VarianceRanges.Names;

            VarianceStatisticCollection = new SeriesCollection
                {
                    new StackedRowSeries
                    {
                        Title = ranges[0],
                        Values = new ChartValues<double>(),
                        DataLabels = false,
                        Fill = new SolidColorBrush(Color.FromRgb(34, 151, 243)), // blue
                        StrokeThickness = 0,
                        StackMode = StackMode.Percentage,
                        MaxRowHeight = 50,
                        CornerRadius = 0
                    },

                    new StackedRowSeries
                    {
                        Title = ranges[1],
                        Values = new ChartValues<double>(),
                        DataLabels = false,
                        Fill = new SolidColorBrush(Color.FromRgb(15, 120, 180)), // dark blue
                        StrokeThickness = 0,
                        StackMode = StackMode.Percentage,
                        MaxRowHeight = 50,
                        CornerRadius = 0
                    },

                    new StackedRowSeries
                    {
                        Title = ranges[2],
                        Values = new ChartValues<double>(),
                        DataLabels = false,
                        Fill = new SolidColorBrush(Color.FromRgb(255, 180, 0)), // yellow
                        StrokeThickness = 0,
                        StackMode = StackMode.Percentage,
                        MaxRowHeight = 50,
                        CornerRadius = 0
                    },

                    new StackedRowSeries
                    {
                        Title = ranges[3],
                        Values = new ChartValues<double>(),
                        DataLabels = false,
                        Fill = new SolidColorBrush(Color.FromRgb(241, 125, 32)), // orange
                        StrokeThickness = 0,
                        StackMode = StackMode.Percentage,
                        MaxRowHeight = 50,
                        CornerRadius = 0
                    },

                    new StackedRowSeries
                    {
                        Title = ranges[4],
                        Values = new ChartValues<double>(),
                        DataLabels = false,
                        Fill = new SolidColorBrush(Color.FromRgb(200, 0, 0)), // red
                        StrokeThickness = 0,
                        StackMode = StackMode.Percentage,
                        MaxRowHeight = 50,
                        CornerRadius = 0
                    }
                };
        }
        public void SetChartUpdateFlags(bool frametimes = true, bool fps = true, bool distribution = true)
        {
            if (frametimes)
                _isFrametimeChartDirty = true;
            if (fps)
                _isFpsChartDirty = true;
            if (distribution)
                _isDistributionChartDirty = true;
        }

        private void UpdateCharts()
        {
            if (!_doUpdateCharts)
                return;

            // An empty record list has to clear the charts even when no flag marked them dirty.
            // Not every caller invalidates before calling in - RemoveAllComparisonItems only
            // reaches UpdateRangeSliderParameter afterwards - and a series that survives keeps
            // drawing a record that is already gone.
            if (!ComparisonRecords.Any())
                SetChartUpdateFlags();

            bool sourceChanged = UpdateComparisonMetricSource();
            if (sourceChanged)
            {
                foreach (ComparisonRecordInfoWrapper record in ComparisonRecords)
                    SetMetrics(record);
            }

            ResetBarChartSeriesTitles();

            //Clear series and reset axes of all charts

            if (_isFrametimeChartDirty)
            {
                Statistics.PlotBuilder.SeriesHighlightAnnotation.Clear(ComparisonFrametimesModel);
                ComparisonFrametimesModel.Series.Clear();
                ComparisonFrametimesModel.ResetAllAxes();
            }
            if (_isFpsChartDirty)
            {
                Statistics.PlotBuilder.SeriesHighlightAnnotation.Clear(ComparisonFpsModel);
                ComparisonFpsModel.Series.Clear();
                ComparisonFpsModel.ResetAllAxes();
            }
            if (_isDistributionChartDirty)
            {
                Statistics.PlotBuilder.SeriesHighlightAnnotation.Clear(ComparisonDistributionModel);
                ComparisonDistributionModel.Series.Clear();
                ComparisonDistributionModel.ResetAllAxes();
            }
            ComparisonLShapeCollection.Clear();
            ResetLShapeChart.OnNext(default);

            if (IsBarChartTabActive)
                SetColumnChart();
            else if (IsVarianceChartTabActive)
                SetVarianceChart();
            else if (IsLineChartTabActive)
            {
                if (_isFrametimeChartDirty)
                {
                    SetFrametimeChart();
                    _isFrametimeChartDirty = false;
                }
                if (_isFpsChartDirty)
                {
                    SetFpsChart();
                    _isFpsChartDirty = false;
                }
                SetLShapeChart();
            }
            else if (IsDistributionTabActive && _isDistributionChartDirty)
            {
                SetDistributionChart();
                _isDistributionChartDirty = false;
            }

            OnComparisonContextChanged();

            RaisePropertyChanged(nameof(MetricAndLabelOptionsEnabled));
        }

        private bool UpdateComparisonMetricSource(ComparisonRecordInfoWrapper additionalRecord = null)
        {
            IEnumerable<CapFrameX.Data.Session.Contracts.ISession> sessions = ComparisonRecords
                .Select(record => record.WrappedRecordInfo.Session);
            if (additionalRecord != null)
                sessions = sessions.Concat(new[] { additionalRecord.WrappedRecordInfo.Session });

            bool useDisplayTimes = ComparisonMetricSourceResolver.ShouldUseDisplayChangeMetrics(
                _appConfiguration.UseDisplayChangeMetrics, sessions);
            bool sourceChanged = useDisplayTimes != _useDisplayChangeSamplesForComparison;
            _useDisplayChangeSamplesForComparison = useDisplayTimes;

            bool hasRecords = ComparisonRecords.Any() || additionalRecord != null;
            if (useDisplayTimes)
            {
                SetComparisonMetricSourceDescription(new LocalizedText("ComparisonViewModel_SourceDisplayChangesAverageFPS"));
                IsComparisonMetricSourceFallback = false;
            }
            else if (_appConfiguration.UseDisplayChangeMetrics && hasRecords)
            {
                SetComparisonMetricSourceDescription(new LocalizedText("ComparisonViewModel_SourcePresentsDisplayDataUnavailable"));
                IsComparisonMetricSourceFallback = true;
            }
            else
            {
                SetComparisonMetricSourceDescription(new LocalizedText("ComparisonViewModel_SourcePresents"));
                IsComparisonMetricSourceFallback = false;
            }

            UpdateComparisonMetricSourceLabels();
            return sourceChanged;
        }

        private void UpdateComparisonMetricSourceLabels()
        {
            UpdateRowSeriesTitles();

            // Whole titles per source rather than a source name plus unit or suffix: translations
            // need their own unit spelling and word order (a distribution "of" the time).
            bool display = _useDisplayChangeSamplesForComparison;
            string timingTitle = CxLang.T(display
                ? "ComparisonViewModel_DisplayTimeMs" : "ComparisonViewModel_PresentFrametimeMs");
            string fpsTitle = CxLang.T(display
                ? "ComparisonViewModel_DisplayFPSPerSecond" : "ComparisonViewModel_PresentFPSPerSecond");

            var frametimeXAxis = ComparisonFrametimesModel?.Axes.FirstOrDefault(axis => axis.Key == "xAxis");
            if (frametimeXAxis != null)
                frametimeXAxis.Title = CxLang.T("ComparisonViewModel_RecordingTimeS");

            var fpsXAxis = ComparisonFpsModel?.Axes.FirstOrDefault(axis => axis.Key == "xAxis");
            if (fpsXAxis != null)
                fpsXAxis.Title = CxLang.T("ComparisonViewModel_RecordingTimeS2");

            var frametimeAxis = ComparisonFrametimesModel?.Axes.FirstOrDefault(axis => axis.Key == "yAxis");
            if (frametimeAxis != null)
                frametimeAxis.Title = ShowGpuActiveLineCharts ? CxLang.T("ComparisonViewModel_GPUActiveTimeMs") : timingTitle;

            var fpsAxis = ComparisonFpsModel?.Axes.FirstOrDefault(axis => axis.Key == "yAxis");
            if (fpsAxis != null)
                fpsAxis.Title = fpsTitle;

            var distributionXAxis = ComparisonDistributionModel?.Axes.FirstOrDefault(axis => axis.Key == "xAxis");
            if (distributionXAxis != null)
                distributionXAxis.Title = timingTitle;

            var distributionYAxis = ComparisonDistributionModel?.Axes.FirstOrDefault(axis => axis.Key == "yAxis");
            if (distributionYAxis != null)
                distributionYAxis.Title = CxLang.T(display
                    ? "ComparisonViewModel_DisplayTimeDistribution" : "ComparisonViewModel_PresentFrametimeDistribution");

            if (!ShowGpuActiveLineCharts)
            {
                ComparisonLShapeYAxisLabel = (SelectedChartView == "FPS"
                    ? CxLang.T(display ? "ComparisonViewModel_DisplayFPS" : "ComparisonViewModel_PresentFPS")
                    : CxLang.T(display ? "ComparisonViewModel_DisplayTimeMsLShape" : "ComparisonViewModel_PresentFrametimeMsLShape"))
                    + Environment.NewLine + " ";
            }
        }

        private void UpdateRowSeriesTitles()
        {
            if (ComparisonRowChartSeriesCollection == null)
                return;

            for (int i = 0; i < ComparisonRowChartSeriesCollection.Count; i++)
            {
                string title = GetDescriptionAndFpsUnit(GetMetricByIndex(i));

                if (ComparisonRowChartSeriesCollection[i] is RowSeries rowSeries)
                    rowSeries.Title = title;

                if (ComparisonRowChartSeriesCollectionLegend != null
                    && i < ComparisonRowChartSeriesCollectionLegend.Count
                    && ComparisonRowChartSeriesCollectionLegend[i] is RowSeries legendSeries)
                    legendSeries.Title = title;
            }
        }

        private static bool TryGetLastFrameStart(CapFrameX.Data.Session.Contracts.ISession session,
            out double lastFrameStart)
        {
            lastFrameStart = double.NaN;
            if (session?.Runs == null)
                return false;

            foreach (var run in session.Runs)
            {
                double[] times = run?.CaptureData?.TimeInSeconds;
                if (times != null && times.Length > 0)
                    lastFrameStart = times[times.Length - 1];
            }

            return !double.IsNaN(lastFrameStart) && !double.IsInfinity(lastFrameStart);
        }

        private void UpdateChartsSafely()
        {
            try
            {
                UpdateCharts();
            }
            catch (Exception exception)
            {
                SetChartUpdateFlags();
                _logger?.LogError(exception,
                    "A comparison chart update failed. The next update will retry the complete redraw.");
            }
        }

        private void OnChartItemChanged()
        {
            ColorPickerVisibility = IsLineChartTabActive || IsDistributionTabActive;
        }

        private void OnSortModeChanged()
            => SortComparisonItems();

        private void OnComparisonGroupingChanged()
            => SortComparisonItems();

        private void OnMetricChanged()
        {
            SetRowSeries();

            double GetMetricValue(IList<double> sequence, EMetric metric) =>
                _frametimeStatisticProvider.GetFpsMetricValue(sequence, metric);

            for (int i = 0; i < ComparisonRecords.Count; i++)
            {
                var currentWrappedComparisonInfo = ComparisonRecords[i];

                double startTime = FirstSeconds;
                double endTime = LastSeconds;
                var frametimeTimeWindow = currentWrappedComparisonInfo.WrappedRecordInfo.Session
                    .GetFrametimeTimeWindow(startTime, endTime, _appConfiguration, ERemoveOutlierMethod.None);

                var displayChangeTimeWindow = currentWrappedComparisonInfo.WrappedRecordInfo.Session
                    .GetDisplayChangeTimeWindow(startTime, endTime, _appConfiguration, ERemoveOutlierMethod.None);

                var gpuBusyTimeWindow = currentWrappedComparisonInfo.WrappedRecordInfo.Session
                    .GetGpuActiveTimeTimeWindow(startTime, endTime, _appConfiguration, ERemoveOutlierMethod.None);

                for (int j = 0; j < ComparisonRowChartSeriesCollection.Count; j++)
                {
                    var metric = GetMetricByIndex(j);
                    double metricValue = 0;

                    if (metric == EMetric.CpuFpsPerWatt)
                    {
                        metricValue =
                        _frametimeStatisticProvider.GetPhysicalMetricValue(frametimeTimeWindow, EMetric.CpuFpsPerWatt,
                             SensorReport.GetAverageSensorValues(currentWrappedComparisonInfo.WrappedRecordInfo.Session.Runs.Select(run => run.SensorData2), EReportSensorName.CpuPower,
                             startTime, endTime));
                    }
                    else if (metric == EMetric.GpuFpsPerWatt)
                    {
                        metricValue =
                            _frametimeStatisticProvider.GetPhysicalMetricValue(frametimeTimeWindow, EMetric.GpuFpsPerWatt,
                                 SensorReport.GetAverageSensorValues(currentWrappedComparisonInfo.WrappedRecordInfo.Session.Runs.Select(run => run.SensorData2), EReportSensorName.GpuPower,
                                 startTime, endTime, _appConfiguration.UseTBPSim));
                    }
                    else if (metric == EMetric.GpuActiveAverage || metric == EMetric.GpuActiveP1 || metric == EMetric.GpuActiveOnePercentLowAverage)

                    {
                        metricValue = GetMetricValue(gpuBusyTimeWindow, metric);

                    }
                    else
                    {
                        // Always use frame times when comes average fps
                        if (metric == EMetric.Average)
                        {
                            metricValue = GetMetricValue(frametimeTimeWindow, metric);
                        }
                        else
                        {
                            var samples = _useDisplayChangeSamplesForComparison
                                ? displayChangeTimeWindow : frametimeTimeWindow;

                            metricValue = GetMetricValue(samples, metric);
                        }

                    }

                    (ComparisonRowChartSeriesCollection[j] as RowSeries).Title = GetDescriptionAndFpsUnit(metric);
                    ComparisonRowChartSeriesCollection[j].Values.Insert(0, metricValue);
                }
            }

            SetBarMinMaxValues();
            UpdateBarChartHeight();
        }

        private void OnRowSeriesColorChanged()
        {
            for (int i = 0; i < ComparisonRowChartSeriesCollection.Count; i++)
            {
                if (i == 0)
                {
                    (ComparisonRowChartSeriesCollection[i] as RowSeries).Fill = new SolidColorBrush(FirstMetricBarColor);
                    (ComparisonRowChartSeriesCollection[i] as RowSeries).HighlightFill = new SolidColorBrush(CreateHighlightColor(FirstMetricBarColor));
                    (ComparisonRowChartSeriesCollectionLegend[i] as RowSeries).Fill = new SolidColorBrush(FirstMetricBarColor);
                }

                else if (i == 1 && SelectedSecondMetric == EMetric.None)
                {
                    (ComparisonRowChartSeriesCollection[i] as RowSeries).Fill = new SolidColorBrush(ThirdMetricBarColor);
                    (ComparisonRowChartSeriesCollection[i] as RowSeries).HighlightFill = new SolidColorBrush(CreateHighlightColor(ThirdMetricBarColor));
                    (ComparisonRowChartSeriesCollectionLegend[i] as RowSeries).Fill = new SolidColorBrush(ThirdMetricBarColor);
                }

                else if (i == 1)
                {
                    (ComparisonRowChartSeriesCollection[i] as RowSeries).Fill = new SolidColorBrush(SecondMetricBarColor);
                    (ComparisonRowChartSeriesCollection[i] as RowSeries).HighlightFill = new SolidColorBrush(CreateHighlightColor(SecondMetricBarColor));
                    (ComparisonRowChartSeriesCollectionLegend[i] as RowSeries).Fill = new SolidColorBrush(SecondMetricBarColor);
                }

                else if (i == 2)
                {
                    (ComparisonRowChartSeriesCollection[i] as RowSeries).Fill = new SolidColorBrush(ThirdMetricBarColor);
                    (ComparisonRowChartSeriesCollection[i] as RowSeries).HighlightFill = new SolidColorBrush(CreateHighlightColor(ThirdMetricBarColor));
                    (ComparisonRowChartSeriesCollectionLegend[i] as RowSeries).Fill = new SolidColorBrush(ThirdMetricBarColor);
                }

            }
        }

        private void OnFilterModeChanged()
        {

            _isFpsChartDirty = true;
            Statistics.PlotBuilder.SeriesHighlightAnnotation.Clear(ComparisonFpsModel);
            ComparisonFpsModel.Series.Clear();
            SetFpsChart();
            OnComparisonContextChanged();
        }

        private void OnRangeSliderChanged()
        {
            UpdateRangeSliderParameter();
            UpdateChartsSafely();
        }

        public void OnRangeSliderValuesChanged()
        {
            if (FirstSeconds > LastSeconds || FirstSeconds < 0)
                FirstSeconds = 0;

            if (LastSeconds > MaxRecordingTime || LastSeconds <= 0)
                LastSeconds = MaxRecordingTime;

            if (!ComparisonRangeSliderRealTime)
                UpdateChartsSafely();
        }

        public void OnRangeSliderDragCompleted()
        {
            if (!ComparisonRangeSliderRealTime)
                UpdateChartsSafely();
        }

        internal class ChartLabel
        {
            public string GameName;
            public string Context;
        };

        internal ChartLabel GetChartLabel(ComparisonRecordInfo record)
        {
            var firstContext = GetLabelForContext(record, SelectedComparisonContext);
            var secondContext = GetLabelForContext(record, SelectedSecondComparisonContext);

            var gameName = record.Game;
            var context = string.Join(Environment.NewLine, new string[][] { firstContext, secondContext }.Select(labelLines =>
            {
                return string.Join(Environment.NewLine, labelLines.Select(line => line.PadRight(PART_LENGTH)));
            }).Where(line => !string.IsNullOrWhiteSpace(line)));

            return new ChartLabel()
            {
                GameName = gameName,
                Context = context
            };
        }

        private void OnComparisonContextChanged()
        {
            ChartLabel[] GetLabels()
            {
                return ComparisonRecords.Select(record => GetChartLabel(record.WrappedRecordInfo)).ToArray();
            }

            void SetLabels(ChartLabel[] labels)
            {
                ComparisonRowChartLabels = labels.Select(label => GetHasUniqueGameNames() ? label.Context : $"{label.GameName}{Environment.NewLine}{label.Context}").Reverse().ToArray();

                if (!IsContextLegendActive)
                    return;

                var legendTitles = GetLegendTitles();
                var titlesByRecordId = new Dictionary<string, string>();
                for (int i = 0; i < ComparisonRecords.Count && i < legendTitles.Length; i++)
                {
                    if (ComparisonRecords[i].IsHideModeSelected)
                        continue;

                    titlesByRecordId[ComparisonRecords[i].WrappedRecordInfo.FileRecordInfo.Id]
                        = legendTitles[i];
                }

                ApplySeriesTitles(ComparisonFrametimesModel, titlesByRecordId);
                ApplySeriesTitles(ComparisonFpsModel, titlesByRecordId);
                ApplySeriesTitles(ComparisonDistributionModel, titlesByRecordId);
            }

            if (ComparisonFrametimesModel == null
                || ComparisonFpsModel == null
                || ComparisonDistributionModel == null)
            {
                InitializePlotModels();
            }
            SetLabels(GetLabels());
            ComparisonFrametimesModel.InvalidatePlot(true);
            ComparisonFpsModel.InvalidatePlot(true);
            ComparisonDistributionModel.InvalidatePlot(true);
        }

        /// <summary>
        /// Assigns the legend titles by record id instead of by position. Hovering a record moves
        /// its series to the end of the collection to draw it on top and never moves it back
        /// (see <see cref="ComparisonRecordInfoWrapper"/>), so the n-th series is not the n-th
        /// record - a positional assignment puts one record's label next to another's color.
        /// </summary>
        private static void ApplySeriesTitles(PlotModel plotModel,
            IDictionary<string, string> titlesByRecordId)
        {
            if (plotModel == null || titlesByRecordId == null)
                return;

            foreach (var series in plotModel.Series)
            {
                if (series.Tag is string recordId
                    && titlesByRecordId.TryGetValue(recordId, out string title))
                {
                    series.Title = title;
                }
            }
        }

        private void UpdateRangeSliderParameter()
        {
            if (ComparisonRecords == null || !ComparisonRecords.Any())
            {
                FirstSeconds = 0;
                LastSeconds = 0;
                MaxRecordingTime = 0;
                RemainingRecordingTime = "(0.00 s)";
                return;

            }

            double longestRecord = 0;

            foreach (var record in ComparisonRecords)
            {
                if (record.WrappedRecordInfo.Session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).Last() > longestRecord)
                    longestRecord = record.WrappedRecordInfo.Session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).Last();
            }

            MaxRecordingTime = longestRecord;

            _doUpdateCharts = false;
            FirstSeconds = 0;
            LastSeconds = MaxRecordingTime;
            _doUpdateCharts = true;

            RemainingRecordingTime = ComparisonRecords.Any() ?
                "(" + Math.Round(MaxRecordingTime, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture) + " s)" : "(0.00 s)"; ;
        }

        private void UpdateAxesMinMaxFrametimeChart()
        {
            var xAxis = ComparisonFrametimesModel.GetAxisOrDefault("xAxis", null);
            var yAxis = ComparisonFrametimesModel.GetAxisOrDefault("yAxis", null);

            double xMin, xMax, yMin, yMax;
            if (xAxis == null || yAxis == null
                || !TryGetSeriesBounds(ComparisonFrametimesModel, out xMin, out xMax, out yMin, out yMax))
                return;

            xAxis.Reset();

            xAxis.Minimum = xMin;
            xAxis.Maximum = xMax;

            yAxis.Minimum = yMin - (yMax - yMin) / 6;
            yAxis.Maximum = yMax + (yMax - yMin) / 6;

            ComparisonFrametimesModel.InvalidatePlot(true);
        }

        private void UpdateAxesMinMaxFpsChart()
        {
            var xAxis = ComparisonFpsModel.GetAxisOrDefault("xAxis", null);
            var yAxis = ComparisonFpsModel.GetAxisOrDefault("yAxis", null);

            double xMin, xMax, yMin, yMax;
            if (xAxis == null || yAxis == null
                || !TryGetSeriesBounds(ComparisonFpsModel, out xMin, out xMax, out yMin, out yMax))
                return;

            xAxis.Reset();

            xAxis.Minimum = xMin;
            xAxis.Maximum = xMax;

            yAxis.Minimum = yMin - (yMax - yMin) / 6;
            yAxis.Maximum = yMax + (yMax - yMin) / 6;

            ComparisonFpsModel.InvalidatePlot(true);
        }

        private void UpdateAxesMinMaxDistributionChart()
        {
            var xAxis = ComparisonDistributionModel.GetAxisOrDefault("xAxis", null);
            var yAxis = ComparisonDistributionModel.GetAxisOrDefault("yAxis", null);

            double xMin, xMax, yMin, yMax;
            if (xAxis == null || yAxis == null
                || !TryGetSeriesBounds(ComparisonDistributionModel, out xMin, out xMax, out yMin, out yMax,
                    GetReadableDistributionMaximum(ComparisonDistributionModel)))
                return;

            xAxis.Reset();

            xAxis.Minimum = xMin - 1;
            xAxis.Maximum = xMax;

            yAxis.Minimum = yMin - (yMax - yMin) / 6;
            yAxis.Maximum = yMax + (yMax - yMin) / 6;

            double stepSize = 0;
            if (yMax <= 5)
                stepSize = 0.5;
            else if (yMax <= 10)
                stepSize = 1;
            else if (yMax <= 20)
                stepSize = 2;
            else if (yMax <= 50)
                stepSize = 5;
            else
                stepSize = 10;

            yAxis.MajorStep = stepSize;


            ComparisonDistributionModel.InvalidatePlot(true);
        }

        /// <summary>
        /// Largest x value the distribution chart shows by default. Each record keeps its extreme
        /// frames, such as long stalls, outside the default range (see
        /// <see cref="FrametimeDistributionRange"/>); they stay in the series, so zooming out
        /// still shows them.
        /// </summary>
        private static double GetReadableDistributionMaximum(PlotModel plotModel)
            => plotModel.Series
                .OfType<OxyPlot.Series.LineSeries>()
                .Where(series => series.Points.Count > 0)
                .Select(series => FrametimeDistributionRange.GetReadableMaximum(
                    series.Points.Select(point => new Point(point.X, point.Y)).ToList()))
                .DefaultIfEmpty(double.PositiveInfinity)
                .Max();

        private static bool TryGetSeriesBounds(PlotModel plotModel, out double xMin, out double xMax,
            out double yMin, out double yMax, double xLimit = double.PositiveInfinity)
        {
            xMin = double.MaxValue;
            xMax = double.MinValue;
            yMin = double.MaxValue;
            yMax = double.MinValue;
            bool hasPoints = false;

            foreach (var series in plotModel.Series.OfType<OxyPlot.Series.LineSeries>())
            {
                foreach (var point in series.Points)
                {
                    if (double.IsNaN(point.X) || double.IsInfinity(point.X)
                        || double.IsNaN(point.Y) || double.IsInfinity(point.Y)
                        || point.X > xLimit)
                    {
                        continue;
                    }

                    hasPoints = true;
                    xMin = Math.Min(xMin, point.X);
                    xMax = Math.Max(xMax, point.X);
                    yMin = Math.Min(yMin, point.Y);
                    yMax = Math.Max(yMax, point.Y);
                }
            }

            return hasPoints;
        }

        private void UpdateBarChartHeight()
        {
            int recordCount = ComparisonRecords.Count;


            if (SelectedSecondMetric == EMetric.None && SelectedThirdMetric == EMetric.None)
            {
                BarChartHeight = 14 + (ComparisonRowChartSeriesCollection.Count * (BarChartMaxRowHeight * BARCHART_FACTOR_ONE_METRIC) + 20) * recordCount;
            }
            else if (SelectedSecondMetric == EMetric.None || SelectedThirdMetric == EMetric.None)
            {
                BarChartHeight = 14 + (ComparisonRowChartSeriesCollection.Count * (BarChartMaxRowHeight * BARCHART_FACTOR_TWO_METRICS) + 15) * recordCount;
            }
            else
            {
                BarChartHeight = 14 + (ComparisonRowChartSeriesCollection.Count * BarChartMaxRowHeight + 10) * recordCount;
            }
        }

        private void UpdateVarianceChartHeight()
            => VarianceChartHeight =
            50 + (ComparisonRecords.Count * 75);

        private void OnRemoveAllComparisons()
            => RemoveAllComparisonItems(true, true);

        private void ResetBarChartSeriesTitles()
        {
            for (int i = 0; i < ComparisonFrametimesModel.Series.Count; i++)
            {
                ComparisonFrametimesModel.Series[i].Title = string.Empty;
            }

            for (int i = 0; i < ComparisonFpsModel.Series.Count; i++)
            {
                ComparisonFpsModel.Series[i].Title = string.Empty;
            }

            for (int i = 0; i < ComparisonDistributionModel.Series.Count; i++)
            {
                ComparisonDistributionModel.Series[i].Title = string.Empty;
            }

            ComparisonRowChartLabels = Array.Empty<string>();
        }


        private void SetBarMinMaxValues()
        {
            if (!ComparisonRowChartSeriesCollection.Any())
                return;

            double maxSecondMetricBarValue = 0;
            double maxThirdMetricBarValue = 0;

            // First metric
            if (!((ComparisonRowChartSeriesCollection[0].Values as IList<double>).Any()))
                return;

            double maxFirstMetricBarValue = (ComparisonRowChartSeriesCollection[0].Values as IList<double>).Max() * 1.15;

            // Second metric
            if (ComparisonRowChartSeriesCollection.Count > 1)
            {
                maxSecondMetricBarValue = (ComparisonRowChartSeriesCollection[1].Values as IList<double>).Max() * 1.15;
            }

            // Second metric
            if (ComparisonRowChartSeriesCollection.Count > 2)
            {
                maxThirdMetricBarValue = (ComparisonRowChartSeriesCollection[2].Values as IList<double>).Max() * 1.15;
            }

            BarMaxValue = (int)(new[] { maxFirstMetricBarValue, maxSecondMetricBarValue, maxThirdMetricBarValue }.Max());
        }

        private void SetVarianceBarMinValues()
        {
            if (!VarianceStatisticCollection.Any())
                return;

            double minValue = 0;

            if (VarianceAutoScaling)
            {
                double lowestFirstBar = (VarianceStatisticCollection[0].Values as IList<double>).Min();

                if (lowestFirstBar > 0.98)
                    minValue = lowestFirstBar * 0.995;
                else if (lowestFirstBar > 0.95)
                    minValue = lowestFirstBar * 0.99;
                else if (lowestFirstBar > 0.90)
                    minValue = lowestFirstBar * 0.98;
                else if (lowestFirstBar > 0.85)
                    minValue = lowestFirstBar * 0.97;
                else if (lowestFirstBar > 0.80)
                    minValue = lowestFirstBar * 0.96;
                else if (lowestFirstBar > 0.70)
                    minValue = lowestFirstBar * 0.95;
                else
                    minValue = lowestFirstBar * 0.75;
            }

            VarianceBarMinValue = minValue;
        }

        private void SetColumnChart()
        {
            foreach (var item in ComparisonRowChartSeriesCollection)
            {
                item.Values.Clear();
            }

            for (int i = 0; i < ComparisonRecords.Count; i++)
            {
                AddToColumnCharts(ComparisonRecords[i]);
            }
        }

        private void SetVarianceChart()
        {
            foreach (var item in VarianceStatisticCollection)
            {
                item.Values.Clear();
            }

            for (int i = 0; i < ComparisonRecords.Count; i++)
            {
                AddToVarianceCharts(ComparisonRecords[i]);
            }
        }

        private void SetFrametimeChart()
        {
            for (int i = 0; i < ComparisonRecords.Count; i++)
            {
                AddToFrametimeChart(ComparisonRecords[i]);
            }

            UpdateAxesMinMaxFrametimeChart();

        }

        private void SetFpsChart()
        {
            for (int i = 0; i < ComparisonRecords.Count; i++)
            {
                AddToFpsChart(ComparisonRecords[i]);
            }

            UpdateAxesMinMaxFpsChart();
        }

        private void SetDistributionChart()
        {
            for (int i = 0; i < ComparisonRecords.Count; i++)
            {
                AddToDistributionChart(ComparisonRecords[i]);
            }

            UpdateAxesMinMaxDistributionChart();
        }

        private void SetLShapeChart()
        {
            for (int i = 0; i < ComparisonRecords.Count; i++)
            {
                AddToLShapeChart(ComparisonRecords[i]);
            }

            ResetLShapeChart.OnNext(default);
        }

        private void AddToFrametimeChart(ComparisonRecordInfoWrapper wrappedComparisonInfo)
        {
            double startTime = FirstSeconds;
            double endTime = LastSeconds;
            var session = wrappedComparisonInfo.WrappedRecordInfo.Session;

            IEnumerable<Point> frametimePoints = null;

            if (ShowGpuActiveLineCharts)
            {
                frametimePoints = session.GetGpuActiveTimePointsTimeWindow(startTime, endTime, _appConfiguration, ERemoveOutlierMethod.None)
                   .Select(pnt => new Point(pnt.X, pnt.Y));
            }
            else
            {
                frametimePoints = _useDisplayChangeSamplesForComparison
                    ? session.GetDisplayChangeTimePointsTimeWindow(startTime, endTime, _appConfiguration,
                        ERemoveOutlierMethod.None)
                    : session.GetFrametimePointsTimeWindow(startTime, endTime, _appConfiguration,
                        ERemoveOutlierMethod.None);
            }

            var chartTitle = string.Empty;

            var color = wrappedComparisonInfo.FrametimeGraphColor.Value;
            var frametimeSeries = new Statistics.PlotBuilder.LineSeries()
            {
                Tag = wrappedComparisonInfo.WrappedRecordInfo.FileRecordInfo.Id,
                Title = chartTitle,
                StrokeThickness = FrametimeSeriesStrokeThickness,
                LegendStrokeThickness = 4,
                Color = wrappedComparisonInfo.IsHideModeSelected ?
                OxyColors.Transparent : OxyColor.FromRgb(color.R, color.G, color.B),
                EdgeRenderingMode = EdgeRenderingMode.PreferSpeed

            };

            frametimeSeries.Points.AddRange(frametimePoints.Select(pnt => new DataPoint(pnt.X, pnt.Y)));
            ComparisonFrametimesModel.Series.Add(frametimeSeries);
        }

        private void AddToFpsChart(ComparisonRecordInfoWrapper wrappedComparisonInfo)
        {
            double startTime = FirstSeconds;
            double endTime = LastSeconds;
            var session = wrappedComparisonInfo.WrappedRecordInfo.Session;

            IEnumerable<Point> fpsPoints = null;

            //if (ShowGpuActiveLineCharts)
            //	fpsPoints = session.GetGpuActiveFpsPointsTimeWindow(startTime, endTime, _appConfiguration, ERemoveOutlierMethod.None, SelectedFilterMode)
            //	   .Select(pnt => new Point(pnt.X, pnt.Y));
            //else
            fpsPoints = _useDisplayChangeSamplesForComparison
                ? session.GetDisplayFpsPointsTimeWindow(startTime, endTime, _appConfiguration,
                    ERemoveOutlierMethod.None, SelectedFilterMode)
                : session.GetFpsPointsTimeWindow(startTime, endTime, _appConfiguration,
                    ERemoveOutlierMethod.None, SelectedFilterMode);

            var chartTitle = string.Empty;

            var color = wrappedComparisonInfo.FrametimeGraphColor.Value;
            var fpsSeries = new Statistics.PlotBuilder.LineSeries()
            {
                Tag = wrappedComparisonInfo.WrappedRecordInfo.FileRecordInfo.Id,
                Title = chartTitle,
                StrokeThickness = FpsSeriesStrokeThickness,
                LegendStrokeThickness = 4,
                Color = wrappedComparisonInfo.IsHideModeSelected ?
                OxyColors.Transparent : OxyColor.FromRgb(color.R, color.G, color.B),
                InterpolationAlgorithm = SelectedFilterMode == EFilterMode.TimeIntervalAverage ? InterpolationAlgorithms.CanonicalSpline : null,
                EdgeRenderingMode = SelectedFilterMode == EFilterMode.TimeIntervalAverage
                    ? EdgeRenderingMode.PreferGeometricAccuracy : EdgeRenderingMode.PreferSpeed

            };

            fpsSeries.Points.AddRange(fpsPoints.Select(pnt => new DataPoint(pnt.X, pnt.Y)));
            ComparisonFpsModel.Series.Add(fpsSeries);
        }

        private void AddToDistributionChart(ComparisonRecordInfoWrapper wrappedComparisonInfo)
        {
            double startTime = FirstSeconds;
            double endTime = LastSeconds;
            var session = wrappedComparisonInfo.WrappedRecordInfo.Session;

            IList<Point> distributionPoints = null;


            distributionPoints = _useDisplayChangeSamplesForComparison
                ? session.GetDisplayTimeDistributionPoints(startTime, endTime, _appConfiguration,
                    ERemoveOutlierMethod.None)
                : session.GetFrametimeDistributionPoints(startTime, endTime, _appConfiguration,
                    ERemoveOutlierMethod.None);

            var chartTitle = string.Empty;

            var color = wrappedComparisonInfo.FrametimeGraphColor.Value;
            var distributionSeries = new Statistics.PlotBuilder.LineSeries()
            {
                Tag = wrappedComparisonInfo.WrappedRecordInfo.FileRecordInfo.Id,
                Title = chartTitle,
                StrokeThickness = DistributionSeriesStrokeThickness,
                LegendStrokeThickness = 4,
                Color = wrappedComparisonInfo.IsHideModeSelected ?
                OxyColors.Transparent : OxyColor.FromRgb(color.R, color.G, color.B),
                InterpolationAlgorithm = null,
                EdgeRenderingMode = EdgeRenderingMode.PreferGeometricAccuracy

            };

            distributionSeries.Points.AddRange(FrametimeDistributionLine.WithEmptyBins(distributionPoints).Select(pnt => new DataPoint(pnt.X, pnt.Y)));
            ComparisonDistributionModel.Series.Add(distributionSeries);
        }

        private void AddToLShapeChart(ComparisonRecordInfoWrapper wrappedComparisonInfo)
        {
            var lShapeMetric = SelectedChartView == "FPS" ? ELShapeMetrics.FPS : ELShapeMetrics.Frametimes;
            double startTime = FirstSeconds;
            double endTime = LastSeconds;

            IList<double> frametimeTimeWindow = null;

            if (ShowGpuActiveLineCharts && lShapeMetric == ELShapeMetrics.Frametimes)
            {
                frametimeTimeWindow = wrappedComparisonInfo.WrappedRecordInfo.Session.GetGpuActiveTimeTimeWindow(startTime, endTime, _appConfiguration, ERemoveOutlierMethod.None);
            }
            else
            {
                frametimeTimeWindow = _useDisplayChangeSamplesForComparison
                    ? wrappedComparisonInfo.WrappedRecordInfo.Session.GetDisplayChangeTimeWindow(
                        startTime, endTime, _appConfiguration, ERemoveOutlierMethod.None)
                    : wrappedComparisonInfo.WrappedRecordInfo.Session.GetFrametimeTimeWindow(
                        startTime, endTime, _appConfiguration, ERemoveOutlierMethod.None);
            }

            var fpsTimeWindow = frametimeTimeWindow?.Select(ft => 1000 / ft).ToList();
            string unit = lShapeMetric == ELShapeMetrics.Frametimes ? "ms" : "fps";

            var lShapeQuantiles = _frametimeAnalyzer.GetLShapeQuantiles(lShapeMetric);
            double action(double q) => _frametimeStatisticProvider.GetPQuantileSequence(lShapeMetric == ELShapeMetrics.Frametimes ? frametimeTimeWindow : fpsTimeWindow, q / 100);
            var quantiles = lShapeQuantiles.Select(q => new ObservablePoint(q, action(q)));
            var quantileValues = new ChartValues<ObservablePoint>();
            quantileValues.AddRange(quantiles);

            ComparisonLShapeCollection.Add(
            new LineSeries()
            {
                Id = wrappedComparisonInfo.WrappedRecordInfo.FileRecordInfo.Id,
                Values = quantileValues,
                Stroke = wrappedComparisonInfo.IsHideModeSelected ? Brushes.Transparent : wrappedComparisonInfo.Color,
                Fill = Brushes.Transparent,
                StrokeThickness = 1.5,
                LineSmoothness = 1,
                PointGeometrySize = 5,
                PointGeometry = DefaultGeometries.Square,
                PointForeground = wrappedComparisonInfo.IsHideModeSelected ? Brushes.Transparent : wrappedComparisonInfo.Color,
                LabelPoint = chartPoint => string.Format(CultureInfo.InvariantCulture, "{0:0.##}", chartPoint.Y, unit)
            });

        }

        private void AddToColumnCharts(ComparisonRecordInfoWrapper wrappedComparisonInfo)
        {
            // Update metrics
            SetMetrics(wrappedComparisonInfo);

            // First metric
            ComparisonRowChartSeriesCollection[0].Values.Insert(0, wrappedComparisonInfo.WrappedRecordInfo.FirstMetric);

            // Second metric
            if (ComparisonRowChartSeriesCollection.Count > 1 && SelectedSecondMetric != EMetric.None)
            {
                ComparisonRowChartSeriesCollection[1].Values.Insert(0, wrappedComparisonInfo.WrappedRecordInfo.SecondMetric);
            }

            // Third metric
            if (ComparisonRowChartSeriesCollection.Count > 1 && SelectedSecondMetric == EMetric.None)
            {
                ComparisonRowChartSeriesCollection[1].Values.Insert(0, wrappedComparisonInfo.WrappedRecordInfo.ThirdMetric);
            }
            else if (ComparisonRowChartSeriesCollection.Count > 2)
            {
                ComparisonRowChartSeriesCollection[2].Values.Insert(0, wrappedComparisonInfo.WrappedRecordInfo.ThirdMetric);
            }

            SetBarMinMaxValues();
            OnComparisonContextChanged();
        }

        private void AddToVarianceCharts(ComparisonRecordInfoWrapper wrappedComparisonInfo)
        {
            var session = wrappedComparisonInfo.WrappedRecordInfo.Session;
            double lastFrameStart;
            IEnumerable<IList<double>> samples = Enumerable.Empty<IList<double>>();
            if (TryGetLastFrameStart(session, out lastFrameStart))
            {
                double endTime = LastSeconds <= 0 || LastSeconds > lastFrameStart
                    ? lastFrameStart : LastSeconds;
                samples = GetVarianceSequences(session,
                    _useDisplayChangeSamplesForComparison, FirstSeconds, endTime);
            }
            var variances = _frametimeStatisticProvider.GetVariancePercentages(samples);

            VarianceStatisticCollection[0].Values.Insert(0, variances[0]);
            VarianceStatisticCollection[1].Values.Insert(0, variances[1]);
            VarianceStatisticCollection[2].Values.Insert(0, variances[2]);
            VarianceStatisticCollection[3].Values.Insert(0, variances[3]);
            VarianceStatisticCollection[4].Values.Insert(0, variances[4]);

            SetVarianceBarMinValues();

        }

        private void InitializeMetricsFromConfig()
        {
            try
            {
                SelectedFirstMetric = _appConfiguration.ComparisonFirstMetric.ConvertToEnum<EMetric>();
                SelectedSecondMetric = _appConfiguration.ComparisonSecondMetric.ConvertToEnum<EMetric>();
                SelectedThirdMetric = _appConfiguration.ComparisonThirdMetric.ConvertToEnum<EMetric>();
            }
            catch
            {
                SelectedFirstMetric = EMetric.Average;
                SelectedSecondMetric = EMetric.P1;
                SelectedThirdMetric = EMetric.P0dot2;
            }
        }

        private string GetDescriptionAndFpsUnit(EMetric metric)
        {
            string source;
            if (metric == EMetric.GpuActiveAverage || metric == EMetric.GpuActiveP1
                || metric == EMetric.GpuActiveOnePercentLowAverage)
                source = CxLang.T("ComparisonViewModel_LegendGPUActive");
            else if (metric == EMetric.Average || metric == EMetric.CpuFpsPerWatt
                || metric == EMetric.GpuFpsPerWatt)
                source = CxLang.T("ComparisonViewModel_LegendPresent");
            else
                source = CxLang.T(_useDisplayChangeSamplesForComparison
                    ? "ComparisonViewModel_LegendDisplay" : "ComparisonViewModel_LegendPresent");

            if (metric == EMetric.CpuFpsPerWatt || metric == EMetric.GpuFpsPerWatt)
                return CxLang.TranslateEnum(metric) + " (" + source + ")";

            return CxLang.Format("ComparisonViewModel_MetricFps01", CxLang.TranslateEnum(metric), source);
        }

        private EMetric GetMetricByIndex(int index)
        {
            if (index == 0)
                return SelectedFirstMetric;
            else if (index == 1 && SelectedSecondMetric == EMetric.None)
                return SelectedThirdMetric;
            else if (index == 1)
                return SelectedSecondMetric;
            else if (index == 2)
                return SelectedThirdMetric;
            else
                return 0;
        }

        /// <returns>Null for a record that could not be loaded or has no frames.</returns>
        private ComparisonRecordInfo GetComparisonRecordInfoFromFileRecordInfo(IFileRecordInfo fileRecordInfo)
        {
            var session = _recordManager.LoadData(fileRecordInfo.FullPath);
            // The session was used before this check, so one unreadable record ended a whole
            // drop with a NullReferenceException.
            if (!HasFrames(session))
            {
                _logger?.LogWarning("Comparison: {path} could not be loaded and was not added.", fileRecordInfo.FullPath);
                return null;
            }

            var frameTimes = session.Runs.SelectMany(r => r.CaptureData.MsBetweenPresents).ToList();
            var recordTime = session.Runs.SelectMany(r => r.CaptureData.TimeInSeconds).Last();
            var newLine = Environment.NewLine;
            string infoText = $"{fileRecordInfo.CreationDate} {fileRecordInfo.CreationTime}" + newLine +
                CxLang.Format("ComparisonViewModel_FramesIn01", frameTimes.Count(),
                    Math.Round(recordTime, 2, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture));

            return new ComparisonRecordInfo
            {
                Game = fileRecordInfo.GameName,
                InfoText = infoText,
                DateTime = fileRecordInfo.FileInfo.LastWriteTime.ToString(),
                Session = session,
                FileRecordInfo = fileRecordInfo
            };
        }

        internal static bool HasFrames(Data.Session.Contracts.ISession session)
            => session?.Runs != null
                && session.Runs.Any(run => run?.CaptureData?.TimeInSeconds?.Length > 0);

        private ComparisonRecordInfoWrapper GetWrappedRecordInfo(ComparisonRecordInfo comparisonRecordInfo)
        {
            var wrappedComparisonRecordInfo = new ComparisonRecordInfoWrapper(comparisonRecordInfo, this);

            var color = _comparisonColorManager.GetNextFreeColor();
            wrappedComparisonRecordInfo.FrametimeGraphColor = color.Color;

            return wrappedComparisonRecordInfo;
        }


        private Color CreateHighlightColor(Color color)
        {
            var drawingcolor = System.Drawing.Color.FromArgb(color.A, color.R, color.G, color.B);
            var highlightColor = ControlPaint.LightLight(drawingcolor);

            return Color.FromArgb(highlightColor.A, highlightColor.R, highlightColor.G, highlightColor.B);
        }

        private void SubscribeToSelectRecord()
        {
            _eventAggregator.GetEvent<PubSubEvent<ViewMessages.SelectSession>>()
                .Subscribe(msg =>
                {
                    if (_useEventMessages)
                    {
                        AddComparisonItem(msg.RecordInfo);
                    }
                });
        }

        private void SubscribeToUpdateRecordInfos()
        {
            _eventAggregator.GetEvent<PubSubEvent<ViewMessages.UpdateRecordInfos>>()
                .Subscribe(msg =>
                {
                    if (_useEventMessages)
                    {
                        var recordInfoWrapper = ComparisonRecords
                            .FirstOrDefault(info => info.WrappedRecordInfo
                            .FileRecordInfo.Id == msg.RecordInfo.Id);

                        if (recordInfoWrapper != null)
                        {
                            RemoveComparisonItem(recordInfoWrapper);
                            AddComparisonItem(msg.RecordInfo);
                        }
                    }
                });
        }

        private void SubscribeToThemeChanged()
        {
            _eventAggregator.GetEvent<PubSubEvent<ViewMessages.ThemeChanged>>()
                .Subscribe(msg =>
                {
                    InitializePlotModels();
                    // The new models are empty, and UpdateCharts only fills a dirty one. Without the
                    // flags a chart that was already drawn stays empty until something unrelated
                    // marks it dirty; the inactive tabs keep the flags until they are shown.
                    SetChartUpdateFlags();
                    UpdateChartsSafely();
                });
        }

        protected void OnSavePlotAsImage(string plotType, string fileFormat)
        {
            var filename = $"{CurrentGameName}_ComparisonChartExport_{plotType}";


            if (fileFormat == "svg")
            {
                if (plotType == "frametimes")
                    ImageExport.SavePlotAsSVG(ComparisonFrametimesModel, filename, _appConfiguration.HorizontalGraphExportRes, _appConfiguration.VerticalGraphExportRes);
                else if (plotType == "fps")
                    ImageExport.SavePlotAsSVG(ComparisonFpsModel, filename, _appConfiguration.HorizontalGraphExportRes, _appConfiguration.VerticalGraphExportRes);
                else
                    ImageExport.SavePlotAsSVG(ComparisonDistributionModel, filename, _appConfiguration.HorizontalGraphExportRes, _appConfiguration.VerticalGraphExportRes);
            }
            else if (fileFormat == "png")
            {
                if (plotType == "frametimes")
                    ImageExport.SavePlotAsPNG(ComparisonFrametimesModel, filename, _appConfiguration.HorizontalGraphExportRes, _appConfiguration.VerticalGraphExportRes, _appConfiguration.UseDarkMode);
                else if (plotType == "fps")
                    ImageExport.SavePlotAsPNG(ComparisonFpsModel, filename, _appConfiguration.HorizontalGraphExportRes, _appConfiguration.VerticalGraphExportRes, _appConfiguration.UseDarkMode);
                else
                    ImageExport.SavePlotAsPNG(ComparisonDistributionModel, filename, _appConfiguration.HorizontalGraphExportRes, _appConfiguration.VerticalGraphExportRes, _appConfiguration.UseDarkMode);
            }
        }

        async void IDropTarget.Drop(IDropInfo dropInfo)
        {
            if (dropInfo != null)
            {
                if (dropInfo.VisualTarget is FrameworkElement frameworkElement)
                {
                    if (frameworkElement.Name == "ComparisonRecordItemControl" ||
                        frameworkElement.Name == "ComparisonImage")
                    {
                        if (dropInfo.Data is ComparisonRecordInfoWrapper wrappedRecordInfo)
                        {
                            // manage sorting
                            int currentIndex = ComparisonRecords.IndexOf(wrappedRecordInfo);

                            if (dropInfo.InsertIndex < ComparisonRecords.Count)
                            {
                                ComparisonRecords.Move(currentIndex, dropInfo.InsertIndex);

                                foreach (var rowSeries in ComparisonRowChartSeriesCollection)
                                {
                                    var chartValueList = (rowSeries.Values as IList<double>).Reverse().ToList();
                                    chartValueList.Move(currentIndex, dropInfo.InsertIndex);
                                    chartValueList.Reverse();
                                    rowSeries.Values.Clear();
                                    rowSeries.Values.AddRange(chartValueList.Select(chartValue => chartValue as object));
                                }

                                var labelList = ComparisonRowChartLabels.Reverse().ToList();
                                labelList.Move(currentIndex, dropInfo.InsertIndex);
                                labelList.Reverse();
                                ComparisonRowChartLabels = labelList.ToArray();
                            }

                            return;
                        }

                        await AddComparisonItemsAsync(await GetDroppedRecordInfosAsync(dropInfo.Data));
                    }
                }
            }
        }

        private async System.Threading.Tasks.Task<List<IFileRecordInfo>> GetDroppedRecordInfosAsync(object droppedData)
        {
            if (droppedData is IFileRecordInfo recordInfo)
            {
                return new List<IFileRecordInfo> { recordInfo };
            }

            if (droppedData is TreeViewItem treeViewItem)
            {
                if (treeViewItem.Tag is DirectoryInfo directoryInfo)
                {
                    return await GetRecordInfosByPathAsync(directoryInfo.FullName);
                }

                if (treeViewItem.Tag is FileInfo fileInfo)
                {
                    return await GetRecordInfosByPathAsync(fileInfo.FullName);
                }
            }

            if (droppedData is DirectoryInfo droppedDirectory)
            {
                return await GetRecordInfosByPathAsync(droppedDirectory.FullName);
            }

            if (droppedData is FileInfo droppedFile)
            {
                return await GetRecordInfosByPathAsync(droppedFile.FullName);
            }

            if (droppedData is string droppedPath)
            {
                return await GetRecordInfosByPathAsync(droppedPath);
            }

            if (droppedData is string[] droppedPaths)
            {
                return await GetRecordInfosByPathsAsync(droppedPaths);
            }

            if (droppedData is System.Windows.IDataObject dataObject && dataObject.GetDataPresent(System.Windows.DataFormats.FileDrop))
            {
                if (dataObject.GetData(System.Windows.DataFormats.FileDrop) is string[] fileDropPaths)
                {
                    return await GetRecordInfosByPathsAsync(fileDropPaths);
                }
            }

            // Gong supplies multiple records as List<object>; handle file paths before collections.
            if (droppedData is System.Collections.IEnumerable droppedItems)
            {
                return droppedItems.OfType<IFileRecordInfo>().ToList();
            }

            return new List<IFileRecordInfo>();
        }

        private async System.Threading.Tasks.Task<List<IFileRecordInfo>> GetRecordInfosByPathAsync(string path)
            => await GetRecordInfosByPathsAsync(new[] { path });

        private async System.Threading.Tasks.Task<List<IFileRecordInfo>> GetRecordInfosByPathsAsync(IEnumerable<string> paths)
        {
            if (paths == null)
            {
                return new List<IFileRecordInfo>();
            }

            var collectedPaths = new List<string>();
            foreach (string path in paths.Where(path => !string.IsNullOrWhiteSpace(path)))
            {
                try
                {
                    if (Directory.Exists(path))
                    {
                        collectedPaths.AddRange(Directory.EnumerateFiles(path, "*.*", SearchOption.AllDirectories));
                    }
                    else if (File.Exists(path))
                    {
                        collectedPaths.Add(path);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error while enumerating dropped path {path}", path);
                }
            }

            IEnumerable<string> filePaths = collectedPaths
                .Where(filePath =>
                {
                    string extension = Path.GetExtension(filePath);
                    return extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
                        || extension.Equals(".csv", StringComparison.OrdinalIgnoreCase);
                })
                .Distinct(StringComparer.OrdinalIgnoreCase);

            List<string> filePathList = filePaths.ToList();
            if (filePathList.Count == 0)
            {
                return new List<IFileRecordInfo>();
            }

            int maxParallelism = Math.Min(Environment.ProcessorCount, 8);
            var semaphore = new System.Threading.SemaphoreSlim(maxParallelism, maxParallelism);

            var loadingTasks = filePathList.Select(async filePath =>
            {
                await semaphore.WaitAsync();
                try
                {
                    return await _recordManager.GetFileRecordInfo(new FileInfo(filePath));
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error while processing dropped path {path}", filePath);
                    return null;
                }
                finally
                {
                    semaphore.Release();
                }
            }).ToList();

            try
            {
                IFileRecordInfo[] results = await System.Threading.Tasks.Task.WhenAll(loadingTasks);
                return results.Where(info => info != null).ToList();
            }
            finally
            {
                semaphore.Dispose();
            }
        }
        public void SetLineGraphColors()
        {
            _comparisonColorManager.SetColors(LineGraphColors);
        }

        public void SaveLineGraphColors()
        {
            _appConfiguration.ComparisonLineGraphColors = LineGraphColors
                .Select(c => c.Color.ToString())
                .ToList();
        }

        void IDropTarget.DragOver(IDropInfo dropInfo)
        {
            if (dropInfo != null)
            {
                dropInfo.DropTargetAdorner = DropTargetAdorners.Highlight;
                dropInfo.Effects = DragDropEffects.Move;
            }
        }

        public bool IsNavigationTarget(NavigationContext navigationContext)
        {
            return true;
        }

        public void OnNavigatedFrom(NavigationContext navigationContext)
        {
            _useEventMessages = false;
        }

        public void OnNavigatedTo(NavigationContext navigationContext)
        {
            _useEventMessages = true;
        }
    }
}
