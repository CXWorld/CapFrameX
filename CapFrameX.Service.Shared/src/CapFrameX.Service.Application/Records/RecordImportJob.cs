using System.Diagnostics;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Records;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Records;

/// <summary>
/// The import the user started, for as long as it takes: a folder of thousands takes minutes, in which the window may be closed.
/// </summary>
/// <remarks>
/// <para>
/// One at a time, and the service's own rather than a request's. It tells the frontend how far it is, can be stopped after any file,
/// and what it has imported until then stays. It waits while a capture runs: reading captures keeps a core busy, and the numbers of a
/// benchmark are what this program is for.
/// </para>
/// <para>
/// An import that ended with the service is not taken up again by itself. The user has not been marked as asked then, so the list offers the
/// rest of it at the next start.
/// </para>
/// </remarks>
/// <param name="scopes">Provides a database context.</param>
/// <param name="paths">Says where the database is.</param>
/// <param name="settings">Remembers that the user was asked.</param>
/// <param name="events">Tells the frontend how far it is.</param>
/// <param name="logger">Records what was imported and what refused to be.</param>
/// <param name="isCapturing">Whether a capture runs that must not be disturbed.</param>
/// <param name="freeSpace">What is free on the drive of a folder; asks the drive unless a test says otherwise.</param>
public sealed class RecordImportJob(
    IServiceScopeFactory scopes,
    IAppPaths paths,
    SettingsStore settings,
    IBridgeEventPublisher events,
    ILogger<RecordImportJob> logger,
    Func<bool>? isCapturing = null,
    Func<string, long?>? freeSpace = null) : IHostedService, IAsyncDisposable
{
    /// <summary>The most failures that are kept with their names. All are counted, and all are in the log.</summary>
    public const int KeptFailures = 500;

    /// <summary>What has to be left on the drive beside the captures, so that an import does not fill it to the brim.</summary>
    public const long Reserve = 256L * 1024 * 1024;

    private static readonly TimeSpan BetweenReports = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan BetweenLists = TimeSpan.FromSeconds(3);

    private readonly Lock _sync = new();

    private ImportRunDto _run = ImportRunDto.None;
    private CancellationTokenSource? _cancellation;
    private Task _work = Task.CompletedTask;
    private bool _serviceEnds;

    /// <summary>How far it is, or what came of the last one.</summary>
    public ImportRunDto Current
    {
        get
        {
            lock (_sync)
            {
                return _run;
            }
        }
    }

    /// <summary>The import that runs; done where none does.</summary>
    public Task Work
    {
        get
        {
            lock (_sync)
            {
                return _work;
            }
        }
    }

    /// <summary>Starts an import, unless one runs already.</summary>
    /// <param name="path">A folder or file the user named; without one, everything <see cref="ImportSources"/> suggests.</param>
    /// <returns>The import that runs now.</returns>
    public ImportRunDto Start(string? path = null)
    {
        ImportRunDto started;

        lock (_sync)
        {
            if (_run.State == ImportRunStates.Running || _serviceEnds)
            {
                return _run;
            }

            _cancellation?.Dispose();
            _cancellation = new CancellationTokenSource();
            _run = started = ImportRunDto.None with { State = ImportRunStates.Running };
            var token = _cancellation.Token;

            // Not on the caller's thread, and not with the request's context.
            using (ExecutionContext.SuppressFlow())
            {
                _work = Task.Run(() => RunAsync(path, token), CancellationToken.None);
            }
        }

        events.Publish(BridgeEventTypes.ImportChanged, started);

        return started;
    }

    /// <summary>Stops after the file it is at. What was imported stays.</summary>
    public async Task<ImportRunDto> CancelAsync()
    {
        Task work;

        lock (_sync)
        {
            _cancellation?.Cancel();
            work = _work;
        }

        await work;

        return Current;
    }

    /// <summary>Forgets what came of the last import; one that runs goes on.</summary>
    public ImportRunDto Dismiss()
    {
        lock (_sync)
        {
            if (_run.State is ImportRunStates.Running or ImportRunStates.None)
            {
                return _run;
            }

            _run = ImportRunDto.None;
        }

        events.Publish(BridgeEventTypes.ImportChanged, ImportRunDto.None);

        return ImportRunDto.None;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            _serviceEnds = true;
        }

        try
        {
            await CancelAsync().WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // A capture that is being stored when the process ends is stored or is not; the database sees to that.
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None);
        _cancellation?.Dispose();
    }

    private async Task RunAsync(string? path, CancellationToken cancellationToken)
    {
        var progress = new Progress();

        try
        {
            var files = await FilesAsync(path, cancellationToken);
            progress.Total = files.Count;
            progress.TotalBytes = files.Sum(file => file.Size);

            if (WhyTooFull(StoredRecordFactory.SizeInDatabase(progress.TotalBytes)) is { } full)
            {
                Report(progress, ImportRunStates.Failed, full);

                return;
            }

            Report(progress, ImportRunStates.Running);
            logger.LogInformation("Import: {Count} files, {Megabytes} MB.", progress.Total, progress.TotalBytes / 1_000_000);

            foreach (var file in files)
            {
                await WaitForTheCaptureAsync(progress, cancellationToken);
                await ImportAsync(file, progress, cancellationToken);

                if (progress.SinceReport.Elapsed >= BetweenReports)
                {
                    Report(progress, ImportRunStates.Running);
                }

                if (progress.SinceList.Elapsed >= BetweenLists)
                {
                    TellTheList(progress);
                }
            }

            await MarkOfferedAsync();
            Report(progress, ImportRunStates.Finished);
        }
        catch (OperationCanceledException)
        {
            if (!_serviceEnds)
            {
                await MarkOfferedAsync();
            }

            Report(progress, ImportRunStates.Cancelled);
        }
        catch (ImportStoppedException exception)
        {
            logger.LogError(exception, "The import was stopped after {Done} of {Total} files.", progress.Done, progress.Total);
            Report(progress, ImportRunStates.Failed, exception.Message);
        }
        catch (Exception exception)
        {
            // Nobody waits for this task who could be told otherwise.
            logger.LogError(exception, "The import failed after {Done} of {Total} files.", progress.Done, progress.Total);
            Report(progress, ImportRunStates.Failed, "The import failed. The log says why.");
        }
        finally
        {
            TellTheList(progress);
            logger.LogInformation(
                "Import {State}: {Imported} imported, {Known} already there, {Failed} failed, of {Total}.",
                Current.State,
                progress.Imported,
                progress.AlreadyKnown,
                progress.Failed,
                progress.Total);

            GiveBackMemory();
        }
    }

    /// <summary>
    /// Hands the memory of the captures back to the system. The runtime would keep hundreds of megabytes for the next import, which
    /// for most users never comes, in a service that is to take next to nothing beside a game.
    /// </summary>
    private static void GiveBackMemory() =>
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

    private async Task<IReadOnlyList<RecordFile>> FilesAsync(string? path, CancellationToken cancellationToken)
    {
        if (path is not null)
        {
            return UserFiles.Look(path) is { } file ? [new RecordFile(path, file.Length, file.ModifiedUtc)] : ImportSources.In(path);
        }

        await using var scope = scopes.CreateAsyncScope();
        var sources = await scope.ServiceProvider.GetRequiredService<ImportSources>().FindAsync(cancellationToken);

        return [.. sources.SelectMany(source => source.Files)];
    }

    /// <summary>Why the captures do not fit on the drive of the database, or <c>null</c> where they do or nobody can say.</summary>
    private string? WhyTooFull(long bytes)
    {
        if ((freeSpace ?? UserFiles.FreeSpace)(paths.DataDirectory) is not { } free || free - Reserve >= bytes)
        {
            return null;
        }

        logger.LogWarning("Import: {Needed} bytes are needed on the drive of the database, {Free} are free.", bytes, free);

        return "There is not enough space on the drive of the database.";
    }

    private async Task WaitForTheCaptureAsync(Progress progress, CancellationToken cancellationToken)
    {
        if (isCapturing?.Invoke() != true)
        {
            return;
        }

        progress.IsWaiting = true;
        Report(progress, ImportRunStates.Running);

        while (isCapturing())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
        }

        progress.IsWaiting = false;
        Report(progress, ImportRunStates.Running);
    }

    private async Task ImportAsync(RecordFile file, Progress progress, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var outcome = await scope.ServiceProvider.GetRequiredService<RecordImporter>().ImportFileAsync(file.Path, cancellationToken);

        progress.Done++;
        progress.DoneBytes += file.Size;

        switch (outcome.Status)
        {
            case RecordImportStatus.Added:
                progress.Imported++;
                progress.Added++;
                break;
            case RecordImportStatus.TakenIn:
                progress.Imported++;
                progress.TakenIn++;
                break;
            case RecordImportStatus.AlreadyKnown:
                progress.AlreadyKnown++;
                break;
            default:
                progress.Failed++;
                logger.LogWarning("Import: {Error}", outcome.Error);

                if (progress.Failures.Count < KeptFailures)
                {
                    progress.Failures.Add(new ImportFailureDto(file.Path, outcome.Reason ?? "The file could not be imported."));
                }

                break;
        }
    }

    private async Task MarkOfferedAsync()
    {
        // Whoever imported has been asked.
        if (!settings.Current.Import.Offered)
        {
            await settings.MarkImportOfferedAsync(CancellationToken.None);
        }
    }

    private void TellTheList(Progress progress)
    {
        if (progress.Added + progress.TakenIn > 0)
        {
            events.Publish(BridgeEventTypes.RecordsChanged, new RecordsChangedDto(progress.Added, progress.TakenIn, 0));
        }

        progress.Added = 0;
        progress.TakenIn = 0;
        progress.SinceList.Restart();
    }

    private void Report(Progress progress, string state, string? error = null)
    {
        var run = new ImportRunDto(
            state,
            progress.Total,
            progress.Done,
            progress.Imported,
            progress.AlreadyKnown,
            progress.Failed,
            progress.TotalBytes,
            progress.DoneBytes,
            progress.IsWaiting && state == ImportRunStates.Running,
            [.. progress.Failures],
            error);

        lock (_sync)
        {
            _run = run;
        }

        progress.SinceReport.Restart();

        // The names of the files that failed go out once, at the end; until then their number says it.
        events.Publish(BridgeEventTypes.ImportChanged, state == ImportRunStates.Running ? run with { Failures = [] } : run);
    }

    /// <summary>What one import has done so far; only its own task touches it.</summary>
    private sealed class Progress
    {
        public int Total { get; set; }

        public int Done { get; set; }

        public int Imported { get; set; }

        public int AlreadyKnown { get; set; }

        public int Failed { get; set; }

        public long TotalBytes { get; set; }

        public long DoneBytes { get; set; }

        public bool IsWaiting { get; set; }

        /// <summary>New records the list has not been told of.</summary>
        public int Added { get; set; }

        /// <summary>Records that hold their capture now, of which the list has not been told.</summary>
        public int TakenIn { get; set; }

        public List<ImportFailureDto> Failures { get; } = [];

        public Stopwatch SinceReport { get; } = Stopwatch.StartNew();

        public Stopwatch SinceList { get; } = Stopwatch.StartNew();
    }
}
