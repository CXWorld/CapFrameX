using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Contracts.Report;
using CapFrameX.Service.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Report;

/// <summary>
/// Builds a report: one row per record, every column, and the row of averages.
/// </summary>
/// <remarks>
/// <para>
/// One request for all the records, because a report of fifty captures would otherwise be a
/// hundred requests - a detail and an analysis each - and the frontend would have to put 1.x's
/// row together from answers made for other views.
/// </para>
/// <para>
/// The descriptions come from the index in one query. The captures are read through
/// <see cref="RecordSensorStatistics"/>, which reads a record's capture with the analysis's reader
/// and cache and describes its sensors, so a capture opened in the analysis or the sensors view a
/// moment ago is not read again; a scope each, because a database context serves one caller at a
/// time, and a few at once, because reading and parsing a capture is the slow part and the cache is
/// shared. Every column is computed for every row whichever the settings show: the numbers are cheap
/// next to the read, and a column the user turns on then needs no second request.
/// </para>
/// </remarks>
/// <param name="scopes">Creates a scope per capture read.</param>
/// <param name="statistics">Computes the frame statistics.</param>
/// <param name="analysis">The rounding digits the frame rate columns are given in.</param>
/// <param name="settings">Whether power comes from a power measurement device, when the request does not say.</param>
/// <param name="logger">Where a capture that could not be read is noted.</param>
public sealed class ReportBuilder(
    IServiceScopeFactory scopes,
    ReportStatistics statistics,
    AnalysisSettings analysis,
    SettingsStore settings,
    ILogger<ReportBuilder> logger)
{
    /// <summary>The most records one report holds.</summary>
    public const int MaximumRecords = 1000;

    /// <summary>How many captures are read at the same time.</summary>
    public static int Parallelism { get; } = Math.Clamp(Environment.ProcessorCount, 1, 8);

    /// <summary>Builds the report.</summary>
    /// <param name="request">The records, and where power comes from.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    public async Task<ReportResponse> BuildAsync(ReportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // A record named twice is one row: the selection it comes from cannot hold one twice.
        var ids = (request.Ids ?? []).Distinct().ToArray();
        var usePmd = request.UsePmdValues ?? settings.Current.Report.UsePmdValues;
        var columns = ReportColumns.Describe(analysis.FpsValuesRoundingDigits);
        var records = await DescribeAsync(ids, cancellationToken);
        var rows = new ReportRowDto[ids.Length];

        await Parallel.ForEachAsync(
            Enumerable.Range(0, ids.Length),
            new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = cancellationToken },
            async (index, token) => rows[index] = await RowAsync(ids[index], records.GetValueOrDefault(ids[index]), usePmd, token));

        return new ReportResponse(columns, rows, ReportAverage.Of(columns, rows));
    }

    private async Task<Dictionary<Guid, RecordSummaryDto>> DescribeAsync(Guid[] ids, CancellationToken cancellationToken)
    {
        if (ids.Length == 0)
        {
            return [];
        }

        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>();

        var records = await context.Sessions
            .AsNoTracking()
            .Where(session => ids.Contains(session.Id))
            .ToListAsync(cancellationToken);

        return records.ToDictionary(record => record.Id, RecordProjection.Summary);
    }

    private async Task<ReportRowDto> RowAsync(Guid id, RecordSummaryDto? record, bool usePmd, CancellationToken cancellationToken)
    {
        if (record is null)
        {
            return ReportRows.Failed(id, null, $"No record with id '{id}' is indexed.");
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var sensors = scope.ServiceProvider.GetRequiredService<RecordSensorStatistics>();
            var (load, described) = await sensors.DescribeAsync(id, cancellationToken);

            if (load.Session is not { } session)
            {
                return ReportRows.Failed(id, record, load.Error ?? "The capture could not be read.");
            }

            // As 1.x, which leaves such a record out of the report: no frame, no statistics.
            if (ReportStatistics.Frametimes(session).Count == 0)
            {
                return ReportRows.Failed(id, record, "The capture holds no frames.");
            }

            return ReportRows.Row(record, session, described, statistics, usePmd);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // One capture the statistics choke on should cost its row, not the report.
            logger.LogWarning(exception, "Report: the record {Id} could not be described.", id);

            return ReportRows.Failed(id, record, "The capture could not be evaluated.");
        }
    }
}
