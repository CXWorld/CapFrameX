using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Contracts.Capture;

namespace CapFrameX.Service.Application.Capture;

/// <summary>A run the capture finished, before the history weighed it.</summary>
/// <param name="CapturedAt">When it was recorded.</param>
/// <param name="ProcessName">What it recorded.</param>
/// <param name="Run">The run, in the record format.</param>
/// <param name="DurationSeconds">How long it is.</param>
public sealed record CapturedRun(DateTimeOffset CapturedAt, string ProcessName, ISessionRun Run, double DurationSeconds);

/// <summary>What adding a run did to the history.</summary>
/// <param name="Index">Its place in the history, 1-based; 0 when the history is off.</param>
/// <param name="AggregatedRuns">The runs to write as one record, once a complete history passed the outlier analysis.</param>
/// <param name="Message">What happened, in words.</param>
public sealed record RunHistoryOutcome(int Index, IReadOnlyList<CapturedRun>? AggregatedRuns, string Message);

/// <summary>
/// The run history of a benchmark session, with the outlier analysis and the aggregation of
/// CapFrameX 1.x (<c>OverlayService.AddRunToHistory</c>, <c>GetOutlierAnalysis</c>, the run history tile).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A run is measured by average, second and third metric
/// (<see cref="FrametimeStatisticProvider.GetMetricAnalysis"/>), all from frame times.</item>
/// <item>Once the history is complete and aggregation is on, the outlier analysis compares the
/// related metric of every run with their median; a run is an outlier when it lies further away than
/// the outlier percentage. Without outliers - or with outliers ignored - the runs are aggregated: the
/// result is the metrics over all their frames, and the runs are written as one record.</item>
/// <item>With outliers to replace, the next run first drops the outliers and takes the first free
/// slot; on a complete history without them, the next run starts a new history.</item>
/// <item>The deviation of every run is the analysis' own quantity, so a run is flagged exactly when its
/// deviation exceeds the percentage.</item>
/// </list>
/// Measuring and the outlier rule are <see cref="RunComparison"/>'s, which the aggregation of saved
/// records uses as well.
/// Thread-safe.
/// </remarks>
public sealed class RunHistory
{
    private readonly RunComparison _comparison;
    private readonly ICaptureSettings _settings;
    private readonly Lock _gate = new();
    private readonly List<Entry> _entries = [];
    private bool[] _outliers = [];
    private RunMetrics? _aggregated;
    private string? _aggregatedFileName;
    private (int Slots, string Second, string Third) _shape;

    /// <summary>Creates an empty history.</summary>
    /// <param name="analysis">The analysis options, which set the rounding of every value.</param>
    /// <param name="settings">The capture settings: slots, metrics, outlier rules.</param>
    public RunHistory(AnalysisSettings analysis, ICaptureSettings settings)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _comparison = new RunComparison(analysis);
        _shape = Shape(settings.Current);

        // A history of three runs is not one of five, and P1 values are not P0.2 values: a change of
        // either starts over, as 1.x resets the history when the number of runs changes.
        settings.Changed += current =>
        {
            if (Shape(current) != _shape)
            {
                Reset();
            }
        };
    }

    /// <summary>Raised after every change, outside the lock.</summary>
    public event Action<CaptureHistoryDto>? Changed;

    /// <summary>How many runs the history holds now.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>The history as the API shows it.</summary>
    public CaptureHistoryDto Snapshot()
    {
        lock (_gate)
        {
            return Describe(_settings.Current);
        }
    }

    /// <summary>The place the next run would take, 1-based.</summary>
    public int NextIndex()
    {
        lock (_gate)
        {
            var settings = _settings.Current;

            if (!settings.UseRunHistory)
            {
                return 0;
            }

            if (_entries.Count < settings.HistoryRuns)
            {
                return _entries.Count + 1;
            }

            return ReplacesOutliers(settings) ? _outliers.Count(flag => !flag) + 1 : 1;
        }
    }

    /// <summary>Adds a finished run.</summary>
    /// <param name="run">The run.</param>
    public RunHistoryOutcome Add(CapturedRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        RunHistoryOutcome outcome;
        CaptureHistoryDto snapshot;

        lock (_gate)
        {
            var settings = _settings.Current;

            if (!settings.UseRunHistory)
            {
                return new RunHistoryOutcome(0, null, "The run history is off.");
            }

            _shape = Shape(settings);

            if (_entries.Count >= settings.HistoryRuns)
            {
                if (ReplacesOutliers(settings))
                {
                    // Keep the runs that passed; the new run takes the first free slot.
                    var kept = _entries.Where((_, index) => !_outliers[index]).ToList();
                    _entries.Clear();
                    _entries.AddRange(kept);
                }
                else
                {
                    _entries.Clear();
                }

                _outliers = new bool[_entries.Count];
                _aggregated = null;
                _aggregatedFileName = null;
            }

            var frametimes = run.Run.CaptureData.MsBetweenPresents;
            _entries.Add(new Entry(run, Measure(frametimes, settings)));
            Array.Resize(ref _outliers, _entries.Count);

            var index = _entries.Count;
            var message = $"Run {index} of {settings.HistoryRuns} added to the history.";
            IReadOnlyList<CapturedRun>? aggregated = null;

            if (settings.Aggregate && _entries.Count == settings.HistoryRuns)
            {
                _outliers = _comparison.Outliers(
                    [.. _entries.Select(entry => entry.Analysis)],
                    RunComparison.ParseRelated(settings.RelatedMetric),
                    settings.OutlierPercentage);

                var outlierCount = _outliers.Count(flag => flag);

                if (outlierCount == 0 || !ReplacesOutliers(settings))
                {
                    _aggregated = Measure(_entries.SelectMany(entry => entry.Run.Run.CaptureData.MsBetweenPresents).ToArray(), settings);
                    aggregated = [.. _entries.Select(entry => entry.Run)];
                    message = $"The history is complete; {settings.HistoryRuns} runs aggregated.";
                }
                else
                {
                    message = $"Aggregation outliers detected ({outlierCount}). Additional runs required.";
                }
            }

            outcome = new RunHistoryOutcome(index, aggregated, message);
            snapshot = Describe(settings);
        }

        Changed?.Invoke(snapshot);

        return outcome;
    }

    /// <summary>Notes the file a run was written to, which is where the database did not take it.</summary>
    /// <param name="index">The run's place, 1-based.</param>
    /// <param name="fileName">The file's name.</param>
    public void SetFileName(int index, string fileName)
    {
        CaptureHistoryDto snapshot;

        lock (_gate)
        {
            if (index < 1 || index > _entries.Count)
            {
                return;
            }

            _entries[index - 1] = _entries[index - 1] with { FileName = fileName };
            snapshot = Describe(_settings.Current);
        }

        Changed?.Invoke(snapshot);
    }

    /// <summary>The same for the aggregation.</summary>
    /// <param name="fileName">The file's name.</param>
    public void SetAggregatedFileName(string fileName)
    {
        CaptureHistoryDto snapshot;

        lock (_gate)
        {
            _aggregatedFileName = fileName;
            snapshot = Describe(_settings.Current);
        }

        Changed?.Invoke(snapshot);
    }

    /// <summary>Empties the history.</summary>
    public void Reset()
    {
        CaptureHistoryDto snapshot;

        lock (_gate)
        {
            _entries.Clear();
            _outliers = [];
            _aggregated = null;
            _aggregatedFileName = null;
            _shape = Shape(_settings.Current);
            snapshot = Describe(_settings.Current);
        }

        Changed?.Invoke(snapshot);
    }

    private CaptureHistoryDto Describe(CaptureSettingsDto settings)
    {
        var related = RunComparison.ParseRelated(settings.RelatedMetric);
        var median = _comparison.Median([.. _entries.Select(entry => entry.Analysis)], related);

        var runs = _entries.Select((entry, index) =>
        {
            var deviation = RunComparison.Deviation(entry.Analysis.Pick(related), median);

            return new CaptureRunDto(
                index + 1,
                entry.Run.CapturedAt,
                entry.Run.ProcessName,
                entry.Run.DurationSeconds,
                entry.Run.Run.CaptureData.MsBetweenPresents.Length,
                Clean(entry.Analysis.Average),
                Clean(entry.Analysis.Second),
                Clean(entry.Analysis.Third),
                deviation,
                index < _outliers.Length && _outliers[index],
                entry.FileName);
        }).ToList();

        // The result so far is the completed runs taken together, leaving out what the analysis flagged.
        var valid = _entries.Where((_, index) => index >= _outliers.Length || !_outliers[index]).ToList();
        CaptureResultDto? soFar = null;

        if (valid.Count > 0)
        {
            var together = Measure(valid.SelectMany(entry => entry.Run.Run.CaptureData.MsBetweenPresents).ToArray(), settings);
            soFar = new CaptureResultDto(Clean(together.Average), Clean(together.Second), Clean(together.Third), valid.Count);
        }

        return new CaptureHistoryDto(
            settings.UseRunHistory,
            settings.HistoryRuns,
            settings.SecondMetric,
            settings.ThirdMetric,
            settings.RelatedMetric,
            settings.OutlierPercentage,
            settings.Aggregate,
            runs,
            soFar,
            _aggregated is { } aggregated
                ? new CaptureResultDto(Clean(aggregated.Average), Clean(aggregated.Second), Clean(aggregated.Third), _entries.Count)
                : null,
            _aggregatedFileName);
    }

    private RunMetrics Measure(IList<double> frametimes, CaptureSettingsDto settings) =>
        _comparison.Measure(
            frametimes,
            RunHistoryMetrics.Parse(settings.SecondMetric),
            RunHistoryMetrics.Parse(settings.ThirdMetric));

    private static bool ReplacesOutliers(CaptureSettingsDto settings) =>
        settings.Aggregate && string.Equals(settings.OutlierHandling, "replace", StringComparison.OrdinalIgnoreCase);

    private static (int, string, string) Shape(CaptureSettingsDto settings) =>
        (settings.HistoryRuns, settings.SecondMetric, settings.ThirdMetric);

    /// <summary>A value JSON can carry: the provider answers NaN for what it cannot compute.</summary>
    private static double Clean(double value) => double.IsFinite(value) ? value : 0;

    private sealed record Entry(CapturedRun Run, RunMetrics Analysis, string? FileName = null);
}
