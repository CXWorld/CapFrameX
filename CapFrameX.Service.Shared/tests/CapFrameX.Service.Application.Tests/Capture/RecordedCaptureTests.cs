using System.Diagnostics;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Tests.Records;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Data;
using CapFrameX.Service.Records;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using Session = CapFrameX.Service.Data.Models.Session;
using StoredRun = CapFrameX.Service.Data.Models.SessionRun;

namespace CapFrameX.Service.Application.Tests.Capture;

/// <summary>
/// A finished capture goes into the database and nowhere else, with what its file would have had; and where the database does not take
/// it, it is that file.
/// </summary>
public sealed class RecordedCaptureTests
{
    private static readonly DateTimeOffset When = new(2026, 12, 25, 14, 30, 5, TimeSpan.Zero);

    [Fact]
    public async Task A_capture_is_a_record_at_once_and_no_file()
    {
        await using var library = await Library.CreateAsync();

        var stored = await Recorder(library).WriteAsync(Request());

        var record = await library.TheRecordAsync();
        Assert.Equal(new StoredCapture(record.Id), stored);
        Assert.Equal((null, null), (record.SourceFilePath, record.ImportedFrom));
        Assert.Equal(("A Game", "Game", 2, 600), (record.GameName, record.ProcessName, record.RunCount, record.FrameCount));
        Assert.Equal(When.UtcDateTime, record.CreatedAt);
        Assert.Equal(($"CapFrameX-Game-{When.LocalDateTime:yyyy-MM-dd'T'HHmmss}", true), (RecordProjection.Summary(record).Name, RecordProjection.Summary(record).InDatabase));
        Assert.Equal([new RecordsChangedDto(1, 0, 0)], library.Events.Of<RecordsChangedDto>());
        Assert.Empty(Directory.GetFiles(library.CaptureDirectory));

        // The scan has no say in it, and there is nothing to import.
        Assert.Equal(default, await library.ScanAsync());
        Assert.Empty(await library.SourcesAsync());
    }

    [Fact]
    public async Task It_is_what_an_import_of_its_file_makes_of_it()
    {
        await using var library = await Library.CreateAsync();
        await using var other = await Library.CreateAsync();
        await Recorder(library).WriteAsync(Request());
        var record = await library.TheRecordAsync();

        var export = await ExportAsync(library, record.Id);
        await other.ImportAsync(other.Write("exported", export.Text));

        // Every column of the list and of the runs, but for what tells two databases and a file from none apart.
        var imported = await other.TheRecordAsync();
        Assert.Equal(
            Columns(imported, nameof(Session.SuiteId), nameof(Session.UpdatedAt), nameof(Session.ImportedFrom), nameof(Session.SourceFileSize), nameof(Session.SourceModifiedUtc)),
            Columns(record, nameof(Session.SuiteId), nameof(Session.UpdatedAt), nameof(Session.ImportedFrom), nameof(Session.SourceFileSize), nameof(Session.SourceModifiedUtc)));
        Assert.Equal(
            imported.Runs.OrderBy(run => run.RunIndex).Select(run => Columns(run, nameof(StoredRun.SessionId))),
            record.Runs.OrderBy(run => run.RunIndex).Select(run => Columns(run, nameof(StoredRun.SessionId))));
    }

    private static string Columns<T>(T row, params string[] apart) => string.Join('\n', typeof(T).GetProperties()
        .Where(column => column.Name != "Id" && (column.PropertyType.IsValueType || column.PropertyType == typeof(string) || column.PropertyType == typeof(byte[])) && !apart.Contains(column.Name))
        .Select(column => $"{column.Name}: {(column.GetValue(row) is byte[] part ? PackedText.Unpack(part) : column.GetValue(row))}"));

    [Fact]
    public async Task An_export_is_the_file_1x_would_have_written()
    {
        await using var library = await Library.CreateAsync();
        var files = library.Services.GetRequiredService<LegacyCaptureRecordWriter>();
        await Recorder(library).WriteAsync(Request());

        var export = await ExportAsync(library, (await library.TheRecordAsync()).Id);

        Assert.Equal($"CapFrameX-Game-{When.LocalDateTime:yyyy-MM-dd'T'HHmmss}.json", export.Name);
        var file = JObject.Parse(LegacyCaptureRecordWriter.Text(files.Build(Request())));
        var exported = JObject.Parse(export.Text);
        Assert.NotEqual(Guid.Empty, Guid.Parse((string)exported["Info"]!["Id"]!));

        // Each capture has an id of its own.
        file["Info"]!["Id"] = exported["Info"]!["Id"];
        Assert.Equal(Filled(file), Filled(exported));

        // What is empty says nothing, whether it is named or left out, and the order of the names does not either.
        static string Filled(JToken part) => part switch
        {
            JObject named => "{" + string.Join(",\n", named.Properties().Where(property => property.Value.Type != JTokenType.Null).OrderBy(property => property.Name, StringComparer.Ordinal)
                .Select(property => $"{property.Name}: {Filled(property.Value)}")) + "}",
            JArray list => "[" + string.Join(", ", list.Select(Filled)) + "]",
            _ => part.ToString(Newtonsoft.Json.Formatting.None),
        };
    }

    [Fact]
    public void Its_parts_are_letter_by_letter_those_of_the_file()
    {
        // The way over the file's text is left out for its time. It must not be another text for that.
        var files = new LegacyCaptureRecordWriter(new RecordIndexOptions { CaptureDirectory = "none" }, new RecordFileWriter());
        var request = Request();
        ((SessionRun)request.Runs[1]).SensorData2["/cpu/0/load/0"].Values.AddLast(double.NaN);
        ((SessionRun)request.Runs[1]).CaptureData.FrameWarpDetected = [true, null, false];
        ((SessionRun)request.Runs[1]).CaptureData.MsBetweenDisplayChange[3] = double.NaN;
        ((SessionRun)request.Runs[1]).PmdGpuPower = [300.5f, 301.25f];
        var older = new SessionRun { Hash = "older", CaptureData = new SessionCaptureData(3) { PcLatency = null }, SensorData = new SessionSensorData { CpuUsage = [1, 2, 3] } };

        foreach (var capture in new[] { files.Build(request), files.Build(request with { Runs = [older] }), files.Build(request with { Runs = [new SessionRun { Hash = "empty", CaptureData = new SessionCaptureData(0) }] }) })
        {
            var expected = RecordFileParts.Read(LegacyCaptureRecordWriter.Text(capture));
            var actual = RecordFileParts.Of(capture);

            Assert.Equal(expected.Info, actual.Info);
            Assert.Equal(expected.Runs, actual.Runs);
        }
    }

    [Fact]
    public async Task The_same_runs_are_one_capture()
    {
        await using var library = await Library.CreateAsync();

        var first = await Recorder(library).WriteAsync(Request());
        var again = await Recorder(library).WriteAsync(Request());

        Assert.Equal(first, again);
        await library.TheRecordAsync();
    }

    [Fact]
    public async Task It_can_be_corrected_exported_deleted_and_brought_back()
    {
        await using var library = await Library.CreateAsync();
        var id = (await Recorder(library).WriteAsync(Request()))!.RecordId!.Value;

        Assert.True((await library.WithAsync<RecordStore, RecordChange>(store => store.EditAsync(id, new RecordEdit(GameName: "Corrected", Comment: "ultra")))).IsSuccess);
        var export = await ExportAsync(library, id);
        Assert.True((await library.WithAsync<RecordStore, RecordChange>(store => store.DeleteAsync(id))).IsSuccess);

        // The recycle bin takes files only, so there is one for it: the one of the export.
        Assert.Empty(await library.RecordsAsync());
        var (path, content) = Assert.Single(library.Trash.Moved);
        Assert.Equal(Path.Combine(library.CaptureDirectory, export.Name), path);
        Assert.Equal(export.Text, content);

        File.WriteAllText(path, content);
        await library.ScanAsync();
        var back = await library.TheRecordAsync();
        Assert.Equal(("Corrected", "ultra", 600), (back.GameName, back.Comment, back.FrameCount));
    }

    [Fact]
    public async Task A_database_another_program_holds_is_not_waited_for_long()
    {
        await using var library = await Library.CreateAsync();
        await using var other = new SqliteConnection($"Data Source={Database(library)};Pooling=False");
        await other.OpenAsync();
        await ExecuteAsync(other, "BEGIN IMMEDIATE");
        var clock = Stopwatch.StartNew();

        var stored = await Recorder(library).WriteAsync(Request());

        Assert.InRange(clock.Elapsed, TimeSpan.Zero, CaptureRecorder.Patience + TimeSpan.FromSeconds(1.5));
        await IsAFileAsync(library, stored, "Another program uses the database.", () => ExecuteAsync(other, "ROLLBACK"));
    }

    [Fact]
    public async Task A_full_drive_makes_a_file_of_it()
    {
        var limit = new PageLimit();
        await using var library = await Library.CreateAsync(services => services.ConfigureDbContext<CapFrameXDbContext>(options => options.AddInterceptors(limit)));
        limit.Pages = 1;

        var stored = await Recorder(library).WriteAsync(Request());

        await IsAFileAsync(library, stored, "The drive the database is on is full.", () =>
        {
            limit.Pages = PageLimit.None;

            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task A_database_nobody_may_write_makes_a_file_of_it()
    {
        await using var library = await Library.CreateAsync();
        SqliteConnection.ClearAllPools();
        File.SetAttributes(Database(library), FileAttributes.ReadOnly);

        var stored = await Recorder(library).WriteAsync(Request());

        await IsAFileAsync(library, stored, "The database cannot be written.", () =>
        {
            SqliteConnection.ClearAllPools();

            // On Linux SQLite gives the two files beside the database its rights, and they keep them.
            foreach (var file in Directory.GetFiles(library.DataDirectory, Path.GetFileName(Database(library)) + "*"))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task A_damaged_database_makes_a_file_of_it_and_stays_what_it_is()
    {
        await using var library = await Library.CreateAsync();
        SqliteConnection.ClearAllPools();
        var harmed = File.ReadAllBytes(Database(library));
        Array.Fill(harmed, (byte)0xAA, 100, harmed.Length - 100);
        File.WriteAllBytes(Database(library), harmed);

        var stored = await Recorder(library).WriteAsync(Request());

        Assert.Equal((null, "The database is damaged, or its drive does not answer."), (stored!.RecordId, stored.Problem));
        Assert.Equal(600, Frames(stored.FilePath!));
        SqliteConnection.ClearAllPools();
        Assert.Equal(harmed, File.ReadAllBytes(Database(library)));
    }

    [Fact]
    public async Task Somebody_else_at_the_records_is_not_waited_for_long_either()
    {
        await using var library = await Library.CreateAsync();
        var turn = await library.Services.GetRequiredService<RecordGate>().EnterAsync();

        var stored = await Recorder(library).WriteAsync(Request()).WaitAsync(TimeSpan.FromSeconds(20));

        await IsAFileAsync(library, stored, "The database is busy.", () =>
        {
            turn.Dispose();

            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Whoever_gives_up_gets_neither()
    {
        await using var library = await Library.CreateAsync();
        using var given = new CancellationTokenSource();
        await given.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Recorder(library).WriteAsync(Request(), given.Token));

        Assert.Empty(await library.RecordsAsync());
        Assert.Empty(Directory.GetFiles(library.CaptureDirectory));
    }

    [Fact]
    public async Task Captures_can_come_while_the_folder_is_scanned_and_imported()
    {
        await using var library = await Library.CreateAsync();

        for (var index = 0; index < 40; index++)
        {
            library.Write($"old {index:00}");
        }

        library.Job.Start();
        var scan = library.ScanAsync();
        var stored = await Task.WhenAll(Enumerable.Range(0, 20).Select(index => Task.Run(() => Recorder(library).WriteAsync(Request(seed: index)))));
        await Task.WhenAll(scan, library.Job.Work);

        Assert.All(stored, capture => Assert.NotNull(capture!.RecordId));
        Assert.Equal(60, (await library.RecordsAsync()).Count);
        Assert.Equal(40, Directory.GetFiles(library.CaptureDirectory).Length);
    }

    /// <summary>It is a file with the reason, and a record as soon as the database takes it.</summary>
    private static async Task IsAFileAsync(Library library, StoredCapture? stored, string problem, Func<Task> mended)
    {
        Assert.Equal((null, problem), (stored!.RecordId, stored.Problem));
        Assert.Equal([stored.FilePath!], Directory.GetFiles(library.CaptureDirectory));
        Assert.Matches(@"^CapFrameX-Game-\d{4}-\d{2}-\d{2}T\d{6}\.json$", Path.GetFileName(stored.FilePath));
        Assert.Equal(600, Frames(stored.FilePath!));

        await mended();
        await library.ScanAsync();

        Assert.Equal(stored.FilePath, (await library.TheRecordAsync()).SourceFilePath);
    }

    private static string Database(Library library) => Path.Combine(library.DataDirectory, CapFrameXDatabaseExtensions.FileName);

    private static int Frames(string path) => new RecordFileReader().Parse(File.ReadAllText(path)).Session!.Runs.Sum(run => run.CaptureData.MsBetweenPresents.Length);

    private static CaptureRecorder Recorder(Library library) => library.Services.GetRequiredService<CaptureRecorder>();

    private static async Task<ExportedCapture> ExportAsync(Library library, Guid id) =>
        (await library.WithAsync<RecordExporter, (RecordLoad Load, ExportedCapture? Capture)>(exporter => exporter.ReadAsync(id))).Capture!;

    private static async Task ExecuteAsync(SqliteConnection connection, string statement)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = statement;
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Two runs with everything a capture of this service has.</summary>
    internal static CaptureRecordRequest Request(int seed = 0) =>
        new(
            "Game",
            "A Game",
            [Run(200, 7.25 + seed), Run(400, 8.5 + seed)],
            When,
            "a \"comment\"",
            Machine: new SystemDescription { Processor = "CPU", GraphicsCard = "GPU", Memory = "32GB", Mainboard = "Board", OperatingSystem = "OS", DeviceName = "PC", HardwareScheduling = "Enabled" });

    private static SessionRun Run(int frames, double ms)
    {
        var data = new SessionCaptureData(frames);

        for (var index = 0; index < frames; index++)
        {
            data.MsBetweenPresents[index] = ms + index % 7 * 0.013;
            data.MsBetweenDisplayChange[index] = ms;
            data.TimeInSeconds[index] = index * ms / 1000;
            data.PresentMode[index] = 3;
        }

        data.PcLatency = [.. Enumerable.Repeat(21.5, frames)];
        var sensors = new SessionSensorData2();

        foreach (var (key, name, type, value) in new[] { ("MeasureTime", "MeasureTime", "Time", 0.25), ("BetweenMeasureTime", "BetweenMeasureTime", "Time", 0.25), ("/cpu/0/load/0", "CPU Total", "Load", 40.5) })
        {
            sensors[key] = new SessionSensorEntry(name, type);
            sensors[key].Values.AddLast(value);
        }

        return new SessionRun { Hash = $"H{frames}-{ms}", PresentMonRuntime = "PresentMon 2.6.1", SampleTime = 250, CaptureData = data, SensorData2 = sensors };
    }

    /// <summary>A database that may only have so many pages, which is what a full drive is to it.</summary>
    private sealed class PageLimit : DbConnectionInterceptor
    {
        public const int None = 1_000_000;

        public int Pages { get; set; } = None;

        public override void ConnectionOpened(System.Data.Common.DbConnection connection, ConnectionEndEventData eventData) => Limit(connection);

        public override Task ConnectionOpenedAsync(System.Data.Common.DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            Limit(connection);

            return Task.CompletedTask;
        }

        private void Limit(System.Data.Common.DbConnection connection)
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA max_page_count = {Pages}";
            command.ExecuteNonQuery();
        }
    }
}
