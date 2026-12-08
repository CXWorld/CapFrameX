using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Aggregation;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Data;
using CapFrameX.Statistics.NetStandard.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Application.Aggregation;

/// <summary>What a preview found.</summary>
/// <param name="Errors">What was wrong with the request; empty when it could be read.</param>
/// <param name="Preview">The preview, when the request could be read.</param>
public sealed record AggregationPreviewOutcome(IReadOnlyList<string> Errors, AggregationPreviewDto? Preview);

/// <summary>How saving went.</summary>
public enum AggregationSaveStatus
{
    /// <summary>The record was written.</summary>
    Saved,

    /// <summary>The request could not be read.</summary>
    Invalid,

    /// <summary>The chosen captures cannot be aggregated; the reason says why.</summary>
    CannotAggregate,

    /// <summary>A record of exactly these runs is in the library already.</summary>
    AlreadySaved,

    /// <summary>The file could not be written.</summary>
    WriteFailed,
}

/// <summary>What saving did.</summary>
/// <param name="Status">How it went.</param>
/// <param name="Errors">The request's faults, for <see cref="AggregationSaveStatus.Invalid"/>.</param>
/// <param name="Reason">Why nothing was written, in words.</param>
/// <param name="Saved">What was written, for <see cref="AggregationSaveStatus.Saved"/>.</param>
/// <param name="Existing">The record that holds these runs already, for <see cref="AggregationSaveStatus.AlreadySaved"/>.</param>
public sealed record AggregationSaveOutcome(
    AggregationSaveStatus Status,
    IReadOnlyList<string> Errors,
    string? Reason,
    AggregationSavedDto? Saved,
    RecordSummaryDto? Existing);

/// <summary>
/// Joins saved captures of one scene into one record: CapFrameX 1.x's aggregation page.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Every chosen record is one run, measured over all the frames of all its runs by average,
/// second and third metric, as 1.x's table measures an entry. A record without frames does not
/// count, nor does one whose capture cannot be read.</item>
/// <item>The first record that counts decides the game: a record recorded from another executable
/// does not count, as 1.x leaves out what is dropped from another process. 2.0 lists it with the
/// reason instead of dropping it silently, since the choice comes from the library, where the user
/// sees it chosen.</item>
/// <item>From two runs on, the outlier analysis compares the related metric with the median
/// (<see cref="RunComparison"/>, which the capture's run history asks too). With some outliers,
/// but not only outliers, 1.x offers the result with and without them; otherwise every run is
/// aggregated.</item>
/// <item>The result is the metrics over the frames of the runs taken together. Saving writes those
/// runs, every run of every record, into a new record in the capture folder in 1.x's format, with
/// the system of the first record, and indexes it at once so the library lists it.</item>
/// </list>
/// Nothing here changes a record that exists; a preview writes nothing at all.
/// </remarks>
/// <param name="context">The service database, for the index rows.</param>
/// <param name="analyzer">Reads the capture behind a record.</param>
/// <param name="index">Indexes the new record.</param>
/// <param name="settings">The aggregation and analysis settings.</param>
/// <param name="analysis">The analysis options, which set the rounding.</param>
/// <param name="writer">Writes the record in 1.x's format.</param>
/// <param name="events">Tells the frontend the library changed.</param>
/// <param name="time">The clock of the new record.</param>
/// <param name="logger">Records what was written.</param>
public sealed class AggregationService(
    CapFrameXDbContext context,
    RecordAnalyzer analyzer,
    RecordIndex index,
    SettingsStore settings,
    AnalysisSettings analysis,
    LegacyCaptureRecordWriter writer,
    IBridgeEventPublisher events,
    TimeProvider time,
    ILogger<AggregationService>? logger = null)
{
    /// <summary>Most records one request may name.</summary>
    public const int MaximumRecords = 100;

    private readonly ILogger _logger = logger ?? NullLogger<AggregationService>.Instance;

    /// <summary>What aggregating the records would give, without writing anything.</summary>
    /// <param name="request">The records and the options.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    public async Task<AggregationPreviewOutcome> PreviewAsync(AggregationRequest request, CancellationToken cancellationToken = default)
    {
        var (errors, plan) = await PlanAsync(request, cancellationToken);

        return new AggregationPreviewOutcome(errors, plan?.Preview);
    }

    /// <summary>Writes the aggregate of the records as a new record.</summary>
    /// <param name="request">The records, the options and whether outliers are written too.</param>
    /// <param name="cancellationToken">Cancels the reads and the write.</param>
    public async Task<AggregationSaveOutcome> SaveAsync(AggregationRequest request, CancellationToken cancellationToken = default)
    {
        var (errors, plan) = await PlanAsync(request, cancellationToken);

        if (plan is null)
        {
            return new AggregationSaveOutcome(AggregationSaveStatus.Invalid, errors, null, null, null);
        }

        if (!plan.Preview.CanAggregate)
        {
            return new AggregationSaveOutcome(AggregationSaveStatus.CannotAggregate, [], plan.Preview.Reason, null, null);
        }

        // 1.x's two buttons: with outliers among the runs, but not only outliers, the user chooses;
        // otherwise every run that counts goes in.
        var leaveOutliersOut = plan.Preview.WithoutOutliers is not null && !request.IncludeOutliers;
        var chosen = plan.Counted.Where(run => !(leaveOutliersOut && run.Outlier)).ToList();
        var result = leaveOutliersOut ? plan.Preview.WithoutOutliers! : plan.Preview.Result!;

        // Every run of every record, as 1.x adds a record's runs one after the other.
        var runs = chosen.SelectMany(run => run.Session!.Runs ?? []).ToList();
        var identity = LegacyCaptureRecordWriter.Identity(runs);

        var existing = await context.Sessions
            .AsNoTracking()
            .FirstOrDefaultAsync(record => record.Hash == identity, cancellationToken);

        if (existing is not null)
        {
            var summary = RecordProjection.Summary(existing);

            return new AggregationSaveOutcome(
                AggregationSaveStatus.AlreadySaved,
                [],
                $"These runs are saved already, as '{summary.Name}'.",
                null,
                summary);
        }

        var first = chosen[0].Session!.Info;
        string? path;

        try
        {
            path = await writer.WriteAsync(
                new CaptureRecordRequest(
                    ProcessName: WithoutExtension(first.ProcessName),
                    GameName: string.IsNullOrWhiteSpace(first.GameName) ? null : first.GameName,
                    Runs: runs,
                    CapturedAt: time.GetUtcNow(),
                    Comment: string.Empty,
                    System: first),
                cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "The aggregate of {Runs} records could not be written.", chosen.Count);

            return new AggregationSaveOutcome(
                AggregationSaveStatus.WriteFailed,
                [],
                $"The new record could not be written into the capture folder: {exception.Message}",
                null,
                null);
        }

        if (path is null)
        {
            return new AggregationSaveOutcome(AggregationSaveStatus.WriteFailed, [], "There was nothing to write.", null, null);
        }

        _logger.LogInformation(
            "Aggregated {Records} records of {Process} into '{Path}'{Outliers}.",
            chosen.Count,
            first.ProcessName,
            path,
            leaveOutliersOut ? ", without the outliers" : string.Empty);

        var record = await IndexAsync(identity, cancellationToken);

        return new AggregationSaveOutcome(
            AggregationSaveStatus.Saved,
            [],
            null,
            new AggregationSavedDto(Path.GetFileName(path), record, result, !leaveOutliersOut && chosen.Any(run => run.Outlier)),
            null);
    }

    /// <summary>
    /// Takes the new file into the index now, so the answer can name the record the library lists.
    /// </summary>
    /// <remarks>
    /// The folder watcher would find it as well, a couple of seconds later, and then find nothing to
    /// do. Should a scan of its own be running at this moment and this one fail on it, the record is
    /// still written: the answer leaves the record out and the watcher's scan lists it.
    /// </remarks>
    private async Task<RecordSummaryDto?> IndexAsync(string identity, CancellationToken cancellationToken)
    {
        try
        {
            var scan = await index.ScanAsync(cancellationToken);

            if (!scan.IsEmpty)
            {
                events.Publish(BridgeEventTypes.RecordsChanged, new RecordsChangedDto(scan.Added, scan.Updated, scan.Removed));
            }
        }
        catch (Exception exception) when (exception is DbUpdateException or InvalidOperationException or IOException)
        {
            _logger.LogWarning(exception, "The new aggregate was written but not indexed at once; the folder watcher will.");
        }

        var row = await context.Sessions
            .AsNoTracking()
            .FirstOrDefaultAsync(record => record.Hash == identity, cancellationToken);

        return row is null ? null : RecordProjection.Summary(row);
    }

    private async Task<(IReadOnlyList<string> Errors, Plan? Plan)> PlanAsync(AggregationRequest request, CancellationToken cancellationToken)
    {
        var errors = new List<string>();

        if (request?.RecordIds is null)
        {
            return (["A request names the records to aggregate: recordIds."], null);
        }

        var ids = request.RecordIds.Distinct().ToList();

        if (ids.Count > MaximumRecords)
        {
            errors.Add($"At most {MaximumRecords} records can be aggregated at once; the request names {ids.Count}.");
        }

        var options = AggregationSettingsValidator.Resolve(request, settings.Current.Aggregation, errors);

        if (errors.Count > 0)
        {
            return (errors, null);
        }

        var second = AggregationSettingsValidator.Parse(options.SecondMetric);
        var third = AggregationSettingsValidator.Parse(options.ThirdMetric);
        var related = RunComparison.ParseRelated(options.RelatedMetric);
        var comparison = new RunComparison(analysis);

        var rows = await context.Sessions
            .AsNoTracking()
            .Where(record => ids.Contains(record.Id))
            .ToDictionaryAsync(record => record.Id, cancellationToken);

        var candidates = new List<Candidate>(ids.Count);
        string? process = null;
        string? processName = null;
        string? game = null;

        foreach (var id in ids)
        {
            rows.TryGetValue(id, out var row);
            var summary = row is null ? null : RecordProjection.Summary(row);

            if (row is null)
            {
                candidates.Add(new Candidate(id, null, null, "This record is not in the library any more."));
                continue;
            }

            var load = await analyzer.LoadAsync(id, cancellationToken);

            if (load.Session is not { } session)
            {
                candidates.Add(new Candidate(id, summary, null, $"Its capture cannot be read: {load.Error}"));
                continue;
            }

            if (!HasFrames(session))
            {
                candidates.Add(new Candidate(id, summary, null, "It holds no frames."));
                continue;
            }

            // Compared without the extension and without case: a Windows executable is the same with
            // or without either, and a record written on Linux has no extension to begin with.
            var recordedName = string.IsNullOrWhiteSpace(session.Info?.ProcessName) ? row.ProcessName : session.Info.ProcessName;
            var recorded = WithoutExtension(recordedName);

            if (process is null)
            {
                process = recorded;
                processName = recordedName;
                game = string.IsNullOrWhiteSpace(session.Info?.GameName) ? row.GameName : session.Info.GameName;
            }
            else if (!string.Equals(recorded, process, StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add(new Candidate(
                    id,
                    summary,
                    null,
                    $"Recorded from {recordedName}, the first capture from {processName}. An aggregate holds the runs of one game."));
                continue;
            }

            var frametimes = Frametimes([session]);
            candidates.Add(new Candidate(id, summary, session, null)
            {
                Frametimes = frametimes,
                Metrics = comparison.Measure(frametimes, second, third),
            });
        }

        var counted = candidates.Where(candidate => candidate.Session is not null).ToList();
        var metrics = counted.Select(candidate => candidate.Metrics).ToList();
        var median = comparison.Median(metrics, related);

        // 1.x runs the outlier analysis from two entries on.
        var flags = counted.Count >= 2 ? comparison.Outliers(metrics, related, options.OutlierPercentage) : new bool[counted.Count];

        for (var i = 0; i < counted.Count; i++)
        {
            counted[i].Outlier = flags[i];
            counted[i].Deviation = RunComparison.Deviation(counted[i].Metrics.Pick(related), median);
        }

        var outliers = flags.Count(flag => flag);
        var canAggregate = counted.Count >= 2;
        AggregationResultDto? all = null;
        AggregationResultDto? withoutOutliers = null;

        if (canAggregate)
        {
            all = Result(comparison, counted, second, third);

            if (outliers > 0 && outliers < counted.Count)
            {
                withoutOutliers = Result(comparison, [.. counted.Where(candidate => !candidate.Outlier)], second, third);
            }
        }

        var preview = new AggregationPreviewDto(
            GameName: game,
            ProcessName: processName,
            Options: options,
            Runs: [.. candidates.Select(Describe)],
            Median: double.IsFinite(median) ? median : null,
            Counted: counted.Count,
            Outliers: outliers,
            CanAggregate: canAggregate,
            Reason: canAggregate ? null : Reason(ids.Count, counted.Count),
            Result: all,
            WithoutOutliers: withoutOutliers);

        return ([], new Plan(preview, counted));
    }

    /// <summary>Why fewer than two runs count, in words.</summary>
    private static string Reason(int chosen, int counted) => (chosen, counted) switch
    {
        (0, _) => "Choose the captures to aggregate in the list: at least two of one game, each one a run.",
        (1, 1) => "One capture is chosen. Choose at least one more of the same game: each capture is a run.",
        (_, 0) => "None of the chosen captures can be aggregated; each one says why.",
        _ => "Only one of the chosen captures counts. Aggregating needs at least two captures of one game.",
    };

    private static AggregationRunDto Describe(Candidate candidate) =>
        candidate.Session is null
            ? new AggregationRunDto(candidate.Id, candidate.Record, null, null, null, null, false, candidate.LeftOut)
            : new AggregationRunDto(
                candidate.Id,
                candidate.Record,
                Value(candidate.Metrics.Average),
                Value(candidate.Metrics.Second),
                Value(candidate.Metrics.Third),
                candidate.Deviation,
                candidate.Outlier,
                null);

    private static AggregationResultDto Result(
        RunComparison comparison,
        IReadOnlyList<Candidate> runs,
        EMetric second,
        EMetric third)
    {
        // The frames of the runs taken together, in table order, as 1.x concatenates them.
        var frametimes = runs.SelectMany(run => run.Frametimes).ToArray();
        var together = comparison.Measure(frametimes, second, third);

        return new AggregationResultDto(
            Value(together.Average) ?? 0,
            Value(together.Second),
            Value(together.Third),
            runs.Count,
            frametimes.Length,
            frametimes.Sum() / 1000d);
    }

    /// <summary>1.x's measure of an entry: the frame times of all its runs, one after the other.</summary>
    private static double[] Frametimes(IEnumerable<ISession> sessions) =>
        [.. sessions.SelectMany(session => session.Runs ?? []).SelectMany(run => run.CaptureData?.MsBetweenPresents ?? [])];

    /// <summary>1.x's test whether a record can be aggregated or compared at all.</summary>
    private static bool HasFrames(ISession session) =>
        session.Runs is { } runs && runs.Any(run => run?.CaptureData?.TimeInSeconds?.Length > 0);

    private static string WithoutExtension(string? processName)
    {
        var name = (processName ?? string.Empty).Trim();

        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    /// <summary>A value JSON can carry: the provider answers NaN for what it cannot compute.</summary>
    private static double? Value(double value) => double.IsFinite(value) ? value : null;

    private sealed record Plan(AggregationPreviewDto Preview, IReadOnlyList<Candidate> Counted);

    private sealed record Candidate(Guid Id, RecordSummaryDto? Record, ISession? Session, string? LeftOut)
    {
        public double[] Frametimes { get; init; } = [];

        public RunMetrics Metrics { get; init; } = RunMetrics.None;

        public double? Deviation { get; set; }

        public bool Outlier { get; set; }
    }
}
