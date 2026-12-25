using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Data;
using CapFrameX.Service.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Session = CapFrameX.Service.Data.Models.Session;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// Stores a finished capture, or an aggregate of saved ones, in the database. It makes no file (the owner, 2026-12-25); whoever needs one
/// exports it (<see cref="RecordExporter"/>).
/// </summary>
/// <remarks>
/// <para>
/// What is stored is the text CapFrameX 1.x's file would have had, taken apart as an import takes a file apart. So a capture of this
/// service and an imported one are the same to everybody who reads them, and the file of an export is the file there would have been.
/// </para>
/// <para>
/// A benchmark cannot be repeated by somebody who has finished it. Whatever keeps the database from taking the capture - a full drive,
/// another program that holds it, damage - it is written into the capture folder instead, where the next scan finds it, and the caller
/// is told why.
/// </para>
/// </remarks>
/// <param name="scopes">Provides a database context.</param>
/// <param name="files">Makes the record, and its file where the database does not take it.</param>
/// <param name="analysis">Computes the metrics the record list shows.</param>
/// <param name="options">Supplies the sparkline budget.</param>
/// <param name="gate">Keeps the folder scan and an import out while the capture is stored.</param>
/// <param name="events">Tells the frontend that there is a record.</param>
/// <param name="logger">Records what was stored, and where.</param>
public sealed class CaptureRecorder(
    IServiceScopeFactory scopes,
    LegacyCaptureRecordWriter files,
    AnalysisService analysis,
    RecordIndexOptions options,
    RecordGate gate,
    IBridgeEventPublisher events,
    ILogger<CaptureRecorder> logger) : ICaptureRecordWriter
{
    /// <summary>
    /// How long it waits for whoever else uses the database before it writes a file. Windows gives the service five seconds at the end of
    /// the session, for everything.
    /// </summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    /// <inheritdoc />
    public async Task<StoredCapture?> WriteAsync(CaptureRecordRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Runs.Count == 0)
        {
            return null;
        }

        var capture = files.Build(request);
        var record = new Session { Id = Guid.NewGuid(), CreatedAt = capture.Info.CreationDate };
        var isWhole = false;
        string problem;

        try
        {
            // What the list shows is computed meanwhile: at the end of the session every second counts.
            var row = Task.Run(() => RecordRow.Of(capture, capture.Info.ProcessName, analysis, options.SparklinePoints), CancellationToken.None);
            StoredRecordFactory.Hold(record, StoredRecordFactory.Pack(RecordFileParts.Of(capture), capture));
            (await row).WriteTo(record);
            isWhole = true;

            return new StoredCapture(await StoreAsync(record, cancellationToken));
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Whatever it is. A capture nobody can compute with is worth keeping too.
            problem = exception is OperationCanceledException
                ? "The database is busy."
                : DatabaseProblem.Of(exception)?.Message ?? "The database did not take the capture.";
            logger.LogError(exception, "The capture was not stored in the database, so it becomes a file.");
        }

        var text = isWhole ? StoredRecordFactory.ToFile(record, [.. record.Runs]) : LegacyCaptureRecordWriter.Text(capture);

        return new StoredCapture(null, await files.WriteAsync(request.ProcessName, text, cancellationToken), problem);
    }

    /// <returns>The record that has the capture: this one, or the one that had the same runs already.</returns>
    private async Task<Guid> StoreAsync(Session record, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>();
        DatabaseProblem.WaitAtMost(context, Patience);

        using (var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            patience.CancelAfter(Patience);

            using var turn = await gate.EnterAsync(patience.Token);

            if (record.Hash is { } hash && await context.Sessions.AsNoTracking().FirstOrDefaultAsync(known => known.Hash == hash, cancellationToken) is { } same)
            {
                return same.Id;
            }

            record.SuiteId = await CaptureSuite.IdAsync(context, cancellationToken);
            context.Sessions.Add(record);
            await context.SaveChangesAsync(cancellationToken);
        }

        logger.LogInformation("Capture stored as record '{Id}': {Runs} run(s), {Frames} frames.", record.Id, record.RunCount, record.FrameCount);
        events.Publish(BridgeEventTypes.RecordsChanged, new RecordsChangedDto(1, 0, 0));

        return record.Id;
    }
}
