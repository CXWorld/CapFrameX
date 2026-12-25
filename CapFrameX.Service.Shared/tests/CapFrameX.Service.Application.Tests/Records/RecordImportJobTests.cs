using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Application.Tests.Records;

/// <summary>
/// The import in the background: what it reads when nobody names a folder, what it says while it runs and in the end, and that it can be
/// stopped, held up and run into.
/// </summary>
public sealed class RecordImportJobTests
{
    [Fact]
    public async Task Everything_that_is_only_a_file_comes_in()
    {
        await using var library = await Library.CreateAsync();
        library.Write("watched");
        library.Write("pointed at");
        library.Write("elsewhere", folder: library.Elsewhere);
        library.Earlier.Add(new LegacyCaptureFolder(library.Elsewhere, "CapFrameX 1.x captures"));
        await library.ScanAsync();
        library.Write("not scanned yet");

        var sources = await library.SourcesAsync();
        var run = await RunAsync(library);

        Assert.Equal([("CapFrameX 1.x captures", 1), (ImportSources.WatchedOrigin, 3)], sources.Select(source => (source.Origin, source.CaptureCount)));
        Assert.Equal((ImportRunStates.Finished, 4, 4, 4, 0, 0), (run.State, run.Total, run.Done, run.Imported, run.AlreadyKnown, run.Failed));
        Assert.Equal(sources.Sum(source => source.Bytes), run.TotalBytes);
        Assert.Equal(run.TotalBytes, run.DoneBytes);
        var records = await library.RecordsAsync();
        Assert.Equal(4, records.Count);
        Assert.All(records, record => Assert.True(record.SourceFilePath is null && StoredRecordFactory.HasCapture(record.Runs)));
        Assert.Empty(await library.SourcesAsync());
    }

    [Fact]
    public async Task A_capture_that_is_there_twice_is_offered_once_as_the_list_shows_it()
    {
        // As in the folder of somebody who has downloaded his own captures from the cloud.
        await using var library = await Library.CreateAsync();
        var cloud = Path.Combine(library.CaptureDirectory, "Cloud");
        var own = new[] { "one", "two", "three" }.Select(name => library.Write(name)).ToArray();
        library.Write("another name", File.ReadAllText(own[0]) + "\n", cloud);
        library.Write("yet another", File.ReadAllText(own[1]), cloud);
        Assert.Equal(5, Assert.Single(await library.SourcesAsync()).CaptureCount);

        await library.ScanAsync();

        Assert.Equal(3, (await library.RecordsAsync()).Count);
        var offered = Assert.Single(await library.SourcesAsync());
        Assert.Equal((3, own.Sum(file => new FileInfo(file).Length)), (offered.CaptureCount, offered.Bytes));

        var run = await RunAsync(library);

        Assert.Equal((3, 3, 0, 0), (run.Total, run.Imported, run.AlreadyKnown, run.Failed));
        Assert.Equal(own.Order(), (await library.RecordsAsync()).Select(record => record.ImportedFrom).Order());
        Assert.Empty(await library.SourcesAsync());
        Assert.Equal(default, await library.ScanAsync());
    }

    [Fact]
    public async Task A_copy_is_offered_where_the_file_of_its_record_is_gone()
    {
        await using var library = await Library.CreateAsync();
        var own = library.Write("a own");
        var copy = library.Write("b copy", File.ReadAllText(own));
        await library.ScanAsync();
        Assert.Equal(own, (await library.TheRecordAsync()).SourceFilePath);

        // Deleted a moment ago, and the scan does not know yet.
        File.Delete(own);

        Assert.Equal(copy, Assert.Single(Assert.Single(await library.SourcesAsync()).Files).Path);
        Assert.Equal(1, (await RunAsync(library)).Imported);
        Assert.True(StoredRecordFactory.HasCapture((await library.TheRecordAsync()).Runs));
    }

    [Fact]
    public async Task What_could_not_be_read_is_named_with_its_reason_and_not_offered_again()
    {
        await using var library = await Library.CreateAsync();
        library.Write("good");
        var copy = library.Write("copy", File.ReadAllText(library.Write("original")));
        var notes = library.Write("notes", "{ \"this\": \"is not a capture\" }");
        var empty = library.Write("empty", string.Empty);
        var broken = library.Write("broken", CaptureFixture.Capture()[..200]);
        var runless = library.Write("runless", CaptureFixture.Capture(runs: 0));

        var run = await RunAsync(library);

        Assert.Equal((2, 1, 4), (run.Imported, run.AlreadyKnown, run.Failed));
        Assert.Equal(
            [
                (broken, "The file is no capture, or it is damaged."),
                (empty, "The file is empty."),
                (notes, "The file is no capture, or it is damaged."),
                (runless, "The capture has no runs."),
            ],
            run.Failures.Select(failure => (failure.File, failure.Reason)).Order());
        Assert.True(File.Exists(copy));
        Assert.Empty(await library.SourcesAsync());
    }

    [Fact]
    public async Task Only_a_named_folder_is_read_where_one_is_named()
    {
        await using var library = await Library.CreateAsync();
        library.Write("watched");
        var one = library.Write("one", folder: library.Elsewhere);
        library.Write("deep", folder: Path.Combine(library.Elsewhere, "Doom"));

        Assert.Equal(1, (await RunAsync(library, one)).Imported);
        var run = await RunAsync(library, library.Elsewhere);

        Assert.Equal((2, 1, 1), (run.Total, run.Imported, run.AlreadyKnown));
        Assert.Equal(1, Assert.Single(await library.SourcesAsync()).CaptureCount);
    }

    [Fact]
    public async Task A_folder_without_captures_ends_at_once()
    {
        await using var library = await Library.CreateAsync();

        var run = await RunAsync(library, library.Elsewhere);

        Assert.Equal((ImportRunStates.Finished, 0), (run.State, run.Total));
    }

    [Fact]
    public async Task Stopping_keeps_what_has_come_in_and_the_rest_can_follow()
    {
        var captures = new Switch();
        await using var library = await Library.CreateAsync(services => Paused(services, captures));

        for (var index = 0; index < 20; index++)
        {
            library.Write($"{index:00}");
        }

        // Held up after some, so that there is something to stop however fast the PC is.
        captures.After = 5;
        library.Job.Start();
        await UntilAsync(() => library.Job.Current.Waiting);
        var run = await library.Job.CancelAsync();

        Assert.Equal((ImportRunStates.Cancelled, 20, 5, 5), (run.State, run.Total, run.Done, run.Imported));
        Assert.True(library.Settings.Current.Import.Offered);
        Assert.Equal(5, (await library.RecordsAsync()).Count);

        captures.After = int.MaxValue;
        Assert.Equal(15, Assert.Single(await library.SourcesAsync()).CaptureCount);
        Assert.Equal((15, 0), ((run = await RunAsync(library)).Imported, run.AlreadyKnown));
    }

    [Fact]
    public async Task It_waits_while_a_capture_runs()
    {
        var captures = new Switch { After = 1 };
        await using var library = await Library.CreateAsync(services => Paused(services, captures));
        library.Write("one");
        library.Write("two");

        library.Job.Start();
        await UntilAsync(() => library.Job.Current.Waiting);
        await Task.Delay(700);
        Assert.Equal((ImportRunStates.Running, 1), (library.Job.Current.State, library.Job.Current.Done));

        captures.After = int.MaxValue;
        await library.Job.Work;

        Assert.Equal((ImportRunStates.Finished, 2, false), (library.Job.Current.State, library.Job.Current.Imported, library.Job.Current.Waiting));
    }

    [Fact]
    public async Task There_is_one_at_a_time()
    {
        var captures = new Switch { After = 0 };
        await using var library = await Library.CreateAsync(services => Paused(services, captures));
        library.Write("one");
        library.Job.Start();
        var work = library.Job.Work;

        library.Job.Start(library.Elsewhere);

        Assert.Same(work, library.Job.Work);
        captures.After = int.MaxValue;
        await work;
        Assert.Equal(1, library.Job.Current.Imported);
    }

    [Fact]
    public async Task One_that_ends_with_the_service_is_offered_again()
    {
        var captures = new Switch { After = 1 };
        await using var library = await Library.CreateAsync(services => Paused(services, captures));
        library.Write("one");
        library.Write("two");
        library.Job.Start();
        await UntilAsync(() => library.Job.Current.Waiting);

        await ((IHostedService)library.Job).StopAsync(CancellationToken.None);

        Assert.False(library.Settings.Current.Import.Offered);
        Assert.Equal(1, Assert.Single(await library.SourcesAsync()).CaptureCount);
        Assert.Equal(ImportRunStates.Cancelled, library.Job.Start().State);
    }

    [Fact]
    public async Task What_does_not_fit_on_the_drive_is_not_begun()
    {
        await using var library = await Library.CreateAsync(services => Job(services, freeSpace: _ => RecordImportJob.Reserve + 10));
        library.Write("one");

        var run = await RunAsync(library);

        Assert.Equal((ImportRunStates.Failed, 0), (run.State, run.Done));
        Assert.Contains("not enough space", run.Error, StringComparison.Ordinal);
        Assert.Empty(await library.RecordsAsync());
        Assert.False(library.Settings.Current.Import.Offered);
    }

    [Fact]
    public async Task A_drive_that_does_not_say_what_is_free_is_no_reason_not_to_begin()
    {
        await using var library = await Library.CreateAsync(services => Job(services, freeSpace: _ => null));
        library.Write("one");

        Assert.Equal(1, (await RunAsync(library)).Imported);
    }

    [Fact]
    public async Task The_window_hears_how_far_it_is_and_what_came_of_it_until_it_has_read_it()
    {
        await using var library = await Library.CreateAsync();
        library.Write("one");
        library.Write("notes", "{}");

        await RunAsync(library);

        var heard = library.Events.Of<ImportRunDto>();
        Assert.Equal(ImportRunStates.Running, heard[0].State);
        Assert.Equal((ImportRunStates.Finished, 1), (heard[^1].State, heard[^1].Failures.Count));
        Assert.Equal((1, 0), (library.Events.Of<RecordsChangedDto>().Sum(told => told.Added), library.Events.Of<RecordsChangedDto>().Sum(told => told.Updated)));

        Assert.Equal(ImportRunStates.None, library.Job.Dismiss().State);
        Assert.Equal(ImportRunStates.None, library.Job.Current.State);
    }

    [Fact]
    public async Task On_the_first_start_the_scan_and_the_import_go_through_the_same_folder()
    {
        // Whichever comes to a capture first, it is one record, holds its capture and is not reported as a failure of the other.
        await using var library = await Library.CreateAsync();

        for (var index = 0; index < 120; index++)
        {
            library.Write($"{index:000}");
        }

        var scan = Task.Run(library.ScanAsync);
        var run = await RunAsync(library);
        var scanned = await scan;

        Assert.Equal((ImportRunStates.Finished, 120, 0), (run.State, run.Imported + run.AlreadyKnown, run.Failed));
        Assert.Equal(0, scanned.Failed);

        // A record the scan made while the import had read the file already.
        await RunAsync(library);
        var records = await library.RecordsAsync();
        Assert.Equal(120, records.Count);
        Assert.All(records, record => Assert.True(record.SourceFilePath is null && StoredRecordFactory.HasCapture(record.Runs)));
        Assert.Equal(default, await library.ScanAsync());
        Assert.Empty(await library.SourcesAsync());
    }

    [Fact]
    public async Task Deleting_and_correcting_meanwhile_does_no_harm()
    {
        await using var library = await Library.CreateAsync();

        for (var index = 0; index < 60; index++)
        {
            library.Write($"{index:00}");
        }

        await library.ScanAsync();
        var records = await library.RecordsAsync();
        library.Job.Start();

        foreach (var record in records.Where((_, index) => index % 3 == 0))
        {
            await library.WithAsync<RecordStore, RecordChange>(store => store.DeleteAsync(record.Id));
        }

        foreach (var record in records.Where((_, index) => index % 3 == 1))
        {
            var change = await library.WithAsync<RecordStore, RecordChange>(store => store.EditAsync(record.Id, new RecordEdit(Comment: "corrected")));
            Assert.True(change.IsSuccess, change.Error);
        }

        await library.Job.Work;
        await library.ScanAsync();

        var left = await library.RecordsAsync();
        Assert.Equal(40, left.Count);
        Assert.Equal(20, left.Count(record => record.Comment == "corrected"));
    }

    private static async Task<ImportRunDto> RunAsync(Library library, string? path = null)
    {
        library.Job.Start(path);
        await library.Job.Work.WaitAsync(TimeSpan.FromSeconds(60));

        return library.Job.Current;
    }

    private static void Paused(IServiceCollection services, Switch captures) => Job(services, isCapturing: captures.Ask);

    private static void Job(IServiceCollection services, Func<bool>? isCapturing = null, Func<string, long?>? freeSpace = null) =>
        services.Replace(ServiceDescriptor.Singleton(provider => new RecordImportJob(
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<IAppPaths>(),
            provider.GetRequiredService<SettingsStore>(),
            provider.GetRequiredService<IBridgeEventPublisher>(),
            NullLogger<RecordImportJob>.Instance,
            isCapturing,
            freeSpace)));

    private static async Task UntilAsync(Func<bool> happened)
    {
        for (var tries = 0; !happened(); tries++)
        {
            Assert.True(tries < 600, "it did not happen");
            await Task.Delay(50);
        }
    }

    /// <summary>A capture that starts after so many files.</summary>
    private sealed class Switch
    {
        private int _asked;

        public int After { get; set; } = int.MaxValue;

        public bool Ask()
        {
            if (_asked >= After)
            {
                return true;
            }

            _asked++;

            return false;
        }
    }
}
