using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Comparison;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Comparison;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Data;
using CapFrameX.Service.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Records;

/// <summary>
/// Hands captures over from one user to another in a file (<see cref="SharedFile"/>), without a server between them.
/// </summary>
/// <remarks>
/// Neither way names a path: what is written goes to whoever asked, and what is read he hands over as well. Nothing is kept between looking into a
/// file and taking something over from it, so the file is handed over twice.
/// </remarks>
/// <param name="exporter">Writes the captures.</param>
/// <param name="importer">Stores them.</param>
/// <param name="reader">Reads them.</param>
/// <param name="analysis">Computes what the user sees of them before.</param>
/// <param name="options">Supplies the sparkline budget.</param>
/// <param name="context">Knows which captures are there.</param>
/// <param name="sets">Saves the comparison.</param>
/// <param name="events">Tells the frontend that records arrived.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">Records what was handed over.</param>
public sealed class CaptureShare(
    RecordExporter exporter,
    RecordImporter importer,
    RecordFileReader reader,
    AnalysisService analysis,
    RecordIndexOptions options,
    CapFrameXDbContext context,
    ComparisonSets sets,
    IBridgeEventPublisher events,
    TimeProvider time,
    ILogger<CaptureShare> logger)
{
    /// <summary>What to call the file.</summary>
    /// <param name="request">What is in it.</param>
    public static string FileNameOf(ShareRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var about = SharedFile.Clean(request.Title, SharedAbout.TitleLength, lines: false) ?? SharedFile.Clean(request.Comparison?.Name, SharedAbout.TitleLength, lines: false);

        // What no system takes in a name, whichever this one is: the file goes to another one.
        var name = string.Concat((about ?? "CapFrameX captures").Select(sign => "<>:\"/\\|?*".Contains(sign) ? '-' : sign)).Trim(' ', '.');

        return (name.Length == 0 ? "CapFrameX captures" : name.Length > 100 ? name[..100].TrimEnd(' ', '.') : name) + SharedFile.Extension;
    }

    /// <summary>The records of a file that are there, the oldest first.</summary>
    /// <param name="request">Which.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    public Task<IReadOnlyList<Guid>> FindAsync(ShareRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return exporter.FindAsync(
            [.. (request.Ids ?? []).Concat(request.Comparison?.Items?.Select(item => item.RecordId) ?? [])], cancellationToken);
    }

    /// <summary>Writes the file.</summary>
    /// <param name="ids">Its records (<see cref="FindAsync"/>).</param>
    /// <param name="request">What else is in it.</param>
    /// <param name="version">The version of CapFrameX.</param>
    /// <param name="to">Where it goes.</param>
    /// <param name="cancellationToken">Gives up.</param>
    public Task<ExportedArchive> WriteAsync(IReadOnlyList<Guid> ids, ShareRequest request, string version, Stream to, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return exporter.WriteAsync(ids, to, files => (SharedFile.AboutName, SharedFile.Write(new SharedAbout(
            SharedAbout.Current,
            SharedFile.Clean(request.Title, SharedAbout.TitleLength, lines: false),
            SharedFile.Clean(request.Note, SharedAbout.NoteLength, lines: true),
            time.GetUtcNow(),
            $"CapFrameX {version}",
            Of(request.Comparison, files)))), cancellationToken);
    }

    /// <summary>Says what is in a file. Nothing is stored.</summary>
    /// <param name="content">The file.</param>
    /// <param name="cancellationToken">Gives up.</param>
    /// <exception cref="SharedFileException">It is none.</exception>
    public async Task<SharedFileDto> LookAsync(Stream content, CancellationToken cancellationToken = default)
    {
        using var file = SharedFile.Open(content);
        var captures = new List<(SharedCaptureDto Capture, string? Hash)>(file.Names.Count);

        for (var index = 0; index < file.Names.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            captures.Add(await DescribeAsync(file, index, cancellationToken));
        }

        var hashes = captures.Select(capture => capture.Hash).OfType<string>().Distinct().ToArray();
        var known = new Dictionary<string, Guid>();

        foreach (var some in hashes.Chunk(500))
        {
            foreach (var record in await context.Sessions.AsNoTracking()
                .Where(record => record.Hash != null && some.Contains(record.Hash))
                .Select(record => new { record.Id, record.Hash })
                .ToListAsync(cancellationToken))
            {
                known.TryAdd(record.Hash!, record.Id);
            }
        }

        var about = file.About;
        var names = file.Names.ToHashSet(StringComparer.OrdinalIgnoreCase);

        return new SharedFileDto(
            about.Title,
            about.Note,
            about.CreatedAt,
            about.CreatedBy,
            [.. captures.Select(capture => capture.Hash is { } hash && known.TryGetValue(hash, out var id) ? capture.Capture with { RecordId = id } : capture.Capture)],
            about.Comparison is { } comparison && comparison.Items.Count(item => names.Contains(item.File)) is > 0 and var compared
                ? new SharedComparisonDto(NameOf(comparison), SharedFile.Clean(comparison.Description, ComparisonSetRules.DescriptionLength, lines: true), compared)
                : null);
    }

    /// <summary>Takes captures over from a file, and the comparison in it.</summary>
    /// <param name="content">The file.</param>
    /// <param name="chosen">Which captures, by their place in it; <c>null</c> for all.</param>
    /// <param name="withComparison">Whether to save the comparison as well.</param>
    /// <param name="cancellationToken">Stops after the capture it is at. What was stored stays.</param>
    /// <exception cref="SharedFileException">It is none.</exception>
    /// <exception cref="ImportStoppedException">The database takes nothing more.</exception>
    public async Task<SharedImportDto> ImportAsync(
        Stream content, IReadOnlyCollection<int>? chosen, bool withComparison, CancellationToken cancellationToken = default)
    {
        using var file = SharedFile.Open(content);
        var (added, known, errors) = (0, 0, new List<string>());
        var records = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var failed = 0;

        try
        {
            for (var index = 0; index < file.Names.Count; index++)
            {
                if (chosen?.Contains(index) == false)
                {
                    continue;
                }

                var (outcome, id) = await StoreAsync(file, index, cancellationToken);

                if (id is { } record)
                {
                    records.TryAdd(file.Names[index], record);
                }

                switch (outcome.Status)
                {
                    case RecordImportStatus.Added:
                        added++;
                        break;
                    case RecordImportStatus.AlreadyKnown:
                        known++;
                        break;
                    default:
                        failed++;
                        errors.Add($"{file.Names[index]}: {outcome.Reason}");
                        break;
                }
            }
        }
        finally
        {
            if (added > 0)
            {
                events.Publish(BridgeEventTypes.RecordsChanged, new RecordsChangedDto(added, 0, 0));
            }
        }

        var comparison = default(ComparisonSetDto);

        if (withComparison && file.About.Comparison is { } shared)
        {
            var (saved, problem) = await SaveAsync(shared, records, cancellationToken);
            comparison = saved;

            if (problem is not null)
            {
                errors.Add($"The comparison was not saved: {problem}");
            }
        }

        logger.LogInformation(
            "A file for somebody else was opened: {Added} captures imported, {Known} already known, {Failed} failed, comparison: {Comparison}.",
            added, known, failed, comparison is not null);

        return new SharedImportDto(
            added, known, failed, errors, [.. records.Values.Distinct()], comparison?.Id, comparison?.Name);
    }

    private async Task<(SharedCaptureDto Capture, string? Hash)> DescribeAsync(SharedFile file, int index, CancellationToken cancellationToken)
    {
        var name = file.Names[index];

        try
        {
            var read = reader.Parse(await file.ReadAsync(index, cancellationToken), name);

            if (RecordRow.Try(ref read, name, analysis, options.SparklinePoints) is not { Summary.FrameCount: > 0 } row)
            {
                return (new SharedCaptureDto(index, name, Problem: read.Reason ?? "The capture has no frames."), null);
            }

            var summary = row.Summary;

            return (new SharedCaptureDto(
                index, name, summary.GameName, summary.ProcessName, summary.CreatedAt, Finite(summary.DurationSeconds) ?? 0, summary.RunCount, summary.FrameCount,
                summary.Processor, summary.Gpu, row.Info?.Comment, Metric(row, "average"), Metric(row, "p1"),
                [.. summary.Sparkline.Select(value => Finite(value) ?? 0)]), row.Hash);
        }
        catch (SharedFileException exception)
        {
            return (new SharedCaptureDto(index, name, Problem: exception.Message), null);
        }
    }

    private static double? Metric(RecordRow row, string key) => Finite(row.Metrics.FirstOrDefault(metric => metric.Key == key)?.Value);

    private static double? Finite(double? value) => value is { } number && double.IsFinite(number) ? number : null;

    private async Task<(RecordImportOutcome Outcome, Guid? Id)> StoreAsync(SharedFile file, int index, CancellationToken cancellationToken)
    {
        try
        {
            return await importer.ImportTextAsync(file.Names[index], await file.ReadAsync(index, cancellationToken), cancellationToken);
        }
        catch (SharedFileException exception)
        {
            return (new RecordImportOutcome(RecordImportStatus.Failed, exception.Message), null);
        }
    }

    /// <summary>The comparison with the names the captures have in the file. One whose capture could not be read has it no more.</summary>
    private static SharedComparison? Of(CreateComparisonSetRequest? comparison, IReadOnlyDictionary<Guid, string> files)
    {
        if (comparison is null)
        {
            return null;
        }

        var items = (comparison.Items ?? [])
            .Where(item => files.ContainsKey(item.RecordId))
            .Select(item => new SharedComparisonItem(files[item.RecordId], item.Label, item.Caption))
            .ToArray();
        var baseline = comparison.Options?.Baseline is { } id ? files.GetValueOrDefault(id) : null;

        return items.Length == 0 ? null : new SharedComparison(
            comparison.Name ?? string.Empty, comparison.Description, comparison.Options is { } options ? options with { Baseline = null } : null, baseline, items);
    }

    private async Task<(ComparisonSetDto? Set, string? Problem)> SaveAsync(
        SharedComparison shared, IReadOnlyDictionary<string, Guid> records, CancellationToken cancellationToken)
    {
        // Two files of one capture are one record, and a set names it once.
        var items = shared.Items
            .Where(item => records.ContainsKey(item.File))
            .DistinctBy(item => records[item.File])
            .Select(item => new ComparisonSetItemRequest(
                records[item.File],
                SharedFile.Clean(item.Label, ComparisonSetRules.LabelLength, lines: false),
                SharedFile.Clean(item.Caption, ComparisonSetRules.CaptionLength, lines: false)))
            .ToArray();

        if (items.Length == 0)
        {
            return (null, "None of its captures is there.");
        }

        var wanted = NameOf(shared);
        var options = shared.Options is null && shared.Baseline is null
            ? null
            : (shared.Options ?? new ComparisonOptionsDto()) with { Baseline = shared.Baseline is { } file && records.TryGetValue(file, out var id) ? id : null };

        for (var number = 1; ; number++)
        {
            var end = number == 1 ? string.Empty : $" ({number})";
            var name = wanted.Length + end.Length > ComparisonSetRules.NameLength ? wanted[..(ComparisonSetRules.NameLength - end.Length)] + end : wanted + end;
            var outcome = await sets.CreateAsync(
                new CreateComparisonSetRequest(name, items, SharedFile.Clean(shared.Description, ComparisonSetRules.DescriptionLength, lines: true), options), cancellationToken);

            if (outcome.IsSuccess)
            {
                return (outcome.Value, null);
            }

            if (outcome.Status != ComparisonOutcomeStatus.Conflict || number == 100)
            {
                return (null, outcome.Error);
            }
        }
    }

    private static string NameOf(SharedComparison comparison) =>
        SharedFile.Clean(comparison.Name, ComparisonSetRules.NameLength, lines: false) ?? "Shared comparison";
}
