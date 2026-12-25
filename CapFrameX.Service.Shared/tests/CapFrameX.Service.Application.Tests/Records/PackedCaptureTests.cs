using System.Collections.Concurrent;
using System.Data.Common;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Data;
using CapFrameX.Service.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Application.Tests.Records;

/// <summary>
/// The measurements lie packed in the database: the list never touches them, whoever opens a record gets what the file had, also where they
/// are from before the packing, and a damaged part is said to be one.
/// </summary>
public sealed class PackedCaptureTests : IAsyncLifetime
{
    private readonly Statements _statements = new();
    private Library _library = null!;

    public async Task InitializeAsync() =>
        _library = await Library.CreateAsync(services => services.ConfigureDbContext<CapFrameXDbContext>(options => options.AddInterceptors(_statements)));

    public async Task DisposeAsync() => await _library.DisposeAsync();

    [Fact]
    public async Task The_list_its_search_and_its_filters_ask_nothing_of_the_measurements()
    {
        // What the list shows has to be there at once, however much was measured.
        foreach (var name in new[] { "one", "two", "three" })
        {
            await _library.ImportAsync(_library.Write(name));
        }

        _statements.Clear();
        var answers = new List<int>();

        foreach (var sort in Enum.GetValues<RecordSortField>())
        {
            answers.Add((await ListAsync(new RecordListRequest { Sort = sort, Search = "o", Game = "two", From = DateTimeOffset.UnixEpoch, To = DateTimeOffset.MaxValue })).Total);
        }

        var all = await ListAsync(new RecordListRequest());
        var games = await _library.WithAsync<RecordLibrary, IReadOnlyList<string>>(library => library.GamesAsync());

        Assert.All(answers, total => Assert.Equal(1, total));
        Assert.All(all.Records, record => Assert.True(record is { FrameCount: > 0, AverageFps: > 0, Sparkline.Count: > 0, InDatabase: true, Processor.Length: > 0 }));
        Assert.Equal(["one", "three", "two"], games);
        Assert.True(_statements.All.Count > answers.Count, "no statement was seen");
        Assert.All(_statements.All, statement => Assert.DoesNotContain("SessionRuns", statement, StringComparison.Ordinal));

        // And that is not because nothing would be seen.
        await _library.WithAsync<RecordAnalyzer, RecordLoad>(analyzer => analyzer.LoadAsync(all.Records[0].Id));
        Assert.Contains(_statements.All, statement => statement.Contains("SessionRuns", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Every_part_is_packed_and_comes_back_letter_by_letter()
    {
        var content = HeldCaptureTests.Rich();
        await _library.ImportAsync(_library.Write("one", content));
        var expected = RecordFileParts.Read(content);

        var record = await _library.TheRecordAsync();

        foreach (var (run, parts) in record.Runs.OrderBy(run => run.RunIndex).Zip(expected.Runs))
        {
            foreach (var (packed, text) in new[]
            {
                (run.CaptureData, parts.CaptureData), (run.SensorData, parts.SensorData), (run.RtssFrameTimes, parts.RtssFrameTimes),
                (run.PmdGpuPower, parts.PmdGpuPower), (run.PmdCpuPower, parts.PmdCpuPower), (run.PmdSystemPower, parts.PmdSystemPower),
            })
            {
                Assert.Equal(text, PackedText.Unpack(packed));
                Assert.True(packed is null || packed[0] == 0x28, "it is not packed");
            }
        }

        // What describes the capture is read with the list and is not.
        Assert.Equal(expected.Info, record.InfoJson);
        Assert.Equal(expected.Runs, RecordFileParts.Read((await ExportAsync(record.Id)).Capture!.Text).Runs);
    }

    [Fact]
    public async Task A_capture_from_before_the_packing_is_as_good_as_any()
    {
        await using var other = await Library.CreateAsync();
        var content = HeldCaptureTests.Rich();
        await _library.ImportAsync(_library.Write("one", content, _library.Elsewhere));
        await other.ImportAsync(other.Write("one", content, other.Elsewhere));
        var id = (await _library.TheRecordAsync()).Id;
        await UnpackAsync(_library);

        var (before, now) = (await ExportAsync(id), await ExportAsync((await other.TheRecordAsync()).Id, other));
        Assert.Equal(now.Capture!.Text, before.Capture!.Text);
        HeldCaptureTests.AssertSame(new RecordFileReader().Parse(content).Session!, (await LoadAsync(id)).Session!);

        // The questions asked in SQL are right with it too.
        Assert.True((await EditAsync(id, "corrected")).IsSuccess);
        Assert.Equal(RecordChangeStatus.Ok, (await DeleteAsync(id)).Status);
        Assert.Contains("corrected", Assert.Single(_library.Trash.Moved).Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("CaptureData", "frames")]
    [InlineData("SensorData", "sensor readings")]
    [InlineData("RtssFrameTimes", "RTSS frame times")]
    [InlineData("PmdGpuPower", "power readings")]
    public async Task A_damaged_part_is_said_to_be_one(string column, string named)
    {
        await _library.ImportAsync(_library.Write("one", HeldCaptureTests.Rich()));
        await _library.ImportAsync(_library.Write("two"));
        var id = (await _library.RecordsAsync()).Single(record => record.GameName == "Doom").Id;
        await DamageAsync(id, column);
        var message = $"The capture is damaged in the database: the {named} of run 2 cannot be read.";

        var load = await LoadAsync(id);
        Assert.Equal((RecordLoadStatus.Unreadable, message), (load.Status, load.Error));
        Assert.Null(load.Session);

        // The list has it all the same, with everything it shows.
        var listed = (await ListAsync(new RecordListRequest { Game = "Doom" })).Records.Single();
        Assert.True(listed is { FrameCount: 6, AverageFps: > 0, Sparkline.Count: > 0 });

        var (exported, _) = await ExportAsync(id);
        Assert.Equal(RecordLoadStatus.Unreadable, exported.Status);
        Assert.EndsWith(message, exported.Error, StringComparison.Ordinal);

        using var archive = new MemoryStream();
        var result = await _library.WithAsync<RecordExporter, ExportedArchive>(async exporter => await exporter.WriteAsync(await exporter.FindAsync(null), archive));
        Assert.Equal(new ExportedArchive(1, 2), result);
    }

    [Fact]
    public async Task A_damaged_capture_ends_no_scan_and_keeps_its_numbers()
    {
        await _library.ImportAsync(_library.Write("one", HeldCaptureTests.Rich()));
        var before = (await _library.RecordsAsync()).Single();
        await DamageAsync(before.Id, "CaptureData");
        await SqlAsync($"UPDATE Sessions SET IndexVersion = 0");
        _library.Write("two");

        Assert.Equal(1, (await _library.ScanAsync()).Added);

        var after = (await _library.RecordsAsync()).Single(record => record.Id == before.Id);
        Assert.Equal((before.AverageFps, before.FrameCount, before.SparklineJson), (after.AverageFps, after.FrameCount, after.SparklineJson));
        Assert.Equal(default, await _library.ScanAsync());
    }

    [Fact]
    public async Task A_damaged_capture_can_be_deleted_and_what_can_be_read_of_it_is_in_the_trash()
    {
        var path = _library.Write("one", HeldCaptureTests.Rich());
        await _library.ImportAsync(path);
        File.Delete(path);
        var id = (await _library.TheRecordAsync()).Id;
        await DamageAsync(id, "SensorData");

        Assert.Equal(RecordChangeStatus.Ok, (await DeleteAsync(id)).Status);

        var left = new RecordFileReader().Parse(Assert.Single(_library.Trash.Moved).Value).Session!;
        Assert.Equal([3, 3], left.Runs.Select(run => run.CaptureData.MsBetweenPresents.Length));
        Assert.Null(left.Runs[1].SensorData2);
        Assert.Equal([300.5f, 301.25f], left.Runs[1].PmdGpuPower);
        Assert.Empty(await _library.RecordsAsync());
    }

    [Fact]
    public async Task A_run_without_frames_is_no_capture_however_nothing_is_written()
    {
        await _library.ImportAsync(_library.Write("one"));
        var id = (await _library.TheRecordAsync()).Id;

        foreach (var nothing in new[] { "NULL", "''", "X''" })
        {
#pragma warning disable EF1002 // Three words of this test.
            await _library.WithAsync<CapFrameXDbContext, int>(context => context.Database.ExecuteSqlRawAsync($"UPDATE SessionRuns SET CaptureData = {nothing}"));
#pragma warning restore EF1002

            Assert.Equal(RecordChangeStatus.NoCapture, (await EditAsync(id, "corrected")).Status);
            Assert.Equal(RecordLoadStatus.NoSourceFile, (await LoadAsync(id)).Status);
        }
    }

    private Task<RecordsListResponse> ListAsync(RecordListRequest request) => _library.WithAsync<RecordLibrary, RecordsListResponse>(library => library.ListAsync(request));

    private Task<RecordLoad> LoadAsync(Guid id) => _library.WithAsync<RecordAnalyzer, RecordLoad>(analyzer => analyzer.LoadAsync(id));

    private Task<(RecordLoad Load, ExportedCapture? Capture)> ExportAsync(Guid id, Library? library = null) =>
        (library ?? _library).WithAsync<RecordExporter, (RecordLoad, ExportedCapture?)>(exporter => exporter.ReadAsync(id));

    private Task<RecordChange> EditAsync(Guid id, string comment) =>
        _library.WithAsync<RecordStore, RecordChange>(store => store.EditAsync(id, new RecordEdit(Comment: comment)));

    private Task<RecordChange> DeleteAsync(Guid id) => _library.WithAsync<RecordStore, RecordChange>(store => store.DeleteAsync(id));

    private Task SqlAsync(FormattableString statement) => _library.WithAsync<CapFrameXDbContext, int>(context => context.Database.ExecuteSqlAsync(statement));

    /// <summary>Turns one bit in the middle of a part of the last run.</summary>
    private Task DamageAsync(Guid id, string column) => _library.WithAsync<CapFrameXDbContext, int>(async context =>
    {
        var run = await context.SessionRuns.Where(run => run.SessionId == id).OrderBy(run => run.RunIndex).LastAsync();
        var part = context.Entry(run).Property<byte[]?>(column);
        var harmed = (byte[])part.CurrentValue!.Clone();
        harmed[harmed.Length / 2] ^= 4;
        part.CurrentValue = harmed;

        return await context.SaveChangesAsync();
    });

    /// <summary>Makes of the database one from before the packing, with the text itself in it.</summary>
    private static Task UnpackAsync(Library library) => library.WithAsync<CapFrameXDbContext, bool>(async context =>
    {
        foreach (var run in await context.SessionRuns.AsNoTracking().ToListAsync())
        {
            await context.Database.ExecuteSqlAsync($"""
                UPDATE SessionRuns SET CaptureData = {PackedText.Unpack(run.CaptureData)}, SensorData = {PackedText.Unpack(run.SensorData)}, RtssFrameTimes = {PackedText.Unpack(run.RtssFrameTimes)},
                    PmdGpuPower = {PackedText.Unpack(run.PmdGpuPower)}, PmdCpuPower = {PackedText.Unpack(run.PmdCpuPower)}, PmdSystemPower = {PackedText.Unpack(run.PmdSystemPower)}
                WHERE Id = {run.Id}
                """);
        }

        Assert.All(
            await context.Database.SqlQuery<string>($"SELECT typeof(CaptureData) AS Value FROM SessionRuns").ToListAsync(),
            type => Assert.Equal("text", type));

        return true;
    });

    private sealed class Statements : DbCommandInterceptor
    {
        private readonly ConcurrentQueue<string> _all = new();

        public IReadOnlyCollection<string> All => _all;

        public void Clear() => _all.Clear();

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            _all.Enqueue(command.CommandText);

            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            _all.Enqueue(command.CommandText);

            return ValueTask.FromResult(result);
        }
    }
}
