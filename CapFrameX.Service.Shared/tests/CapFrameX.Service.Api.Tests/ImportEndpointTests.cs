using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Service.Contracts.Analysis;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Core.Platform;
using Newtonsoft.Json;
using LegacyRun = CapFrameX.Data.Session.Classes.SessionRun;
using LegacySession = CapFrameX.Data.Session.Classes.Session;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// Importing captures over the wire.
/// </summary>
/// <remarks>
/// The claim an import makes is that the record no longer needs the file, so the tests delete it
/// afterwards and open the record anyway. That is the whole difference from indexing a folder.
/// </remarks>
public sealed class ImportEndpointTests(GuardedApiFactory factory)
    : IClassFixture<GuardedApiFactory>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _source = Path.Combine(Path.GetTempPath(), "cfx-imp-" + Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_source);
        factory.Locator.Folders.Clear();
        await RecordSeed.ClearAsync(factory);

        // The settings outlive a test - the host is shared by the whole class - and whether the
        // first import was offered is exactly what one of these tests is about.
        using var client = factory.CreateCaller();
        await client.PatchAsJsonAsync(
            "/api/settings",
            new AppSettingsPatch(Import: new ImportSettingsPatch(Offered: false), Welcome: new WelcomeSettingsPatch(Answered: true)),
            Json);
        await client.DeleteAsync("/api/records/import/run");
    }

    public Task DisposeAsync()
    {
        try
        {
            Directory.Delete(_source, recursive: true);
        }
        catch (IOException)
        {
            // A temp folder that outlives the run is not a test failure.
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_folder_of_captures_becomes_records()
    {
        Write("one", "Cyberpunk 2077");
        Write("two", "Baldurs Gate 3");

        var result = await ImportAsync(_source);

        Assert.Equal(2, result.Imported);
        Assert.Equal(2, result.Total);

        using var client = factory.CreateCaller();
        var list = await client.GetFromJsonAsync<RecordsListResponse>("/api/records", Json);
        Assert.Equal(2, list!.Total);
    }

    [Fact]
    public async Task A_single_file_can_be_imported()
    {
        var path = Write("one", "Cyberpunk 2077");

        Assert.Equal(1, (await ImportAsync(path)).Imported);
    }

    [Fact]
    public async Task An_imported_record_opens_after_its_file_is_deleted()
    {
        // The point of importing: the record carries the capture rather than pointing at it.
        var path = Write("one", "Cyberpunk 2077");
        await ImportAsync(_source);
        File.Delete(path);

        using var client = factory.CreateCaller();
        var list = await client.GetFromJsonAsync<RecordsListResponse>("/api/records", Json);
        var id = Assert.Single(list!.Records).Id;

        var analysis = await client.GetFromJsonAsync<AnalysisDto>($"/api/records/{id}/analysis", Json);

        Assert.Equal(RecordSeed.FrameCount, analysis!.Window.FrameCount);
        Assert.All(analysis.Metrics, metric => Assert.NotNull(metric.Value));
    }

    [Fact]
    public async Task An_imported_record_charts_after_its_file_is_deleted()
    {
        var path = Write("one", "Cyberpunk 2077");
        await ImportAsync(_source);
        File.Delete(path);

        using var client = factory.CreateCaller();
        var list = await client.GetFromJsonAsync<RecordsListResponse>("/api/records", Json);
        var id = Assert.Single(list!.Records).Id;

        var series = await client.GetFromJsonAsync<SeriesResponse>(
            $"/api/records/{id}/series?kinds=frametimes,pclatency", Json);

        Assert.Equal(RecordSeed.FrameCount, series!.Time.Length);
        Assert.Equal(RecordSeed.FrameCount, series.PcLatency!.Length);
    }

    [Fact]
    public async Task An_imported_record_describes_itself_without_its_file()
    {
        var path = Write("one", "Cyberpunk 2077");
        await ImportAsync(_source);
        File.Delete(path);

        using var client = factory.CreateCaller();
        var list = await client.GetFromJsonAsync<RecordsListResponse>("/api/records", Json);
        var id = Assert.Single(list!.Records).Id;

        var detail = await client.GetFromJsonAsync<RecordDetailDto>($"/api/records/{id}", Json);

        Assert.Equal("Cyberpunk 2077", detail!.Info.GameName);
        Assert.Equal("Ryzen 9 9950X", detail.Info.Processor);
        Assert.Equal(path, detail.Source.FilePath);
        Assert.Single(detail.Runs);
    }

    [Fact]
    public async Task The_runs_of_an_imported_capture_keep_the_order_they_were_recorded_in()
    {
        // The database returns rows in whatever order suits it, and the statistics read the runs
        // as one sequence - several metrics give a different answer when the frames arrive in a
        // different order. The two runs here are different lengths, so a swap is visible.
        Write("two-runs", "Cyberpunk 2077", [120, 240]);
        await ImportAsync(_source);

        using var client = factory.CreateCaller();
        var list = await client.GetFromJsonAsync<RecordsListResponse>("/api/records", Json);
        var id = Assert.Single(list!.Records).Id;

        var first = await client.GetFromJsonAsync<AnalysisDto>($"/api/records/{id}/analysis?run=0", Json);
        var second = await client.GetFromJsonAsync<AnalysisDto>($"/api/records/{id}/analysis?run=1", Json);

        Assert.Equal(120, first!.Window.FrameCount);
        Assert.Equal(240, second!.Window.FrameCount);
    }

    [Fact]
    public async Task Importing_the_same_folder_again_brings_nothing_new()
    {
        Write("one", "Cyberpunk 2077");
        await ImportAsync(_source);

        var second = await ImportAsync(_source);

        Assert.Equal(0, second.Imported);
        Assert.Equal(1, second.AlreadyKnown);
    }

    [Fact]
    public async Task An_unreadable_file_costs_one_file_rather_than_the_import()
    {
        Write("one", "Cyberpunk 2077");
        await File.WriteAllTextAsync(Path.Combine(_source, "notes.json"), "{ \"not\": \"a capture\" }");

        var result = await ImportAsync(_source);

        Assert.Equal(1, result.Imported);
        Assert.Equal(1, result.Failed);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public async Task A_relative_path_is_refused()
    {
        // It would resolve against the service's working directory, which is not a place the user
        // can see or reason about.
        using var client = factory.CreateCaller();

        var response = await client.PostAsJsonAsync("/api/records/import", new ImportRequest("Captures"), Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_folder_that_is_not_there_says_so()
    {
        using var client = factory.CreateCaller();

        var response = await client.PostAsJsonAsync(
            "/api/records/import",
            new ImportRequest(Path.Combine(_source, "no-such-folder")),
            Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task The_first_import_is_offered_once()
    {
        // Somebody who imported has answered the question; asking again every start would be rude.
        using var client = factory.CreateCaller();

        var before = await client.GetFromJsonAsync<ImportSourcesResponse>("/api/records/import/sources", Json);
        Write("one", "Cyberpunk 2077");
        await ImportAsync(_source);
        var after = await client.GetFromJsonAsync<ImportSourcesResponse>("/api/records/import/sources", Json);

        Assert.False(before!.Offered);
        Assert.True(after!.Offered);
        Assert.True((await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json))!.Import.Offered);
    }

    [Fact]
    public async Task Nobody_is_offered_an_import_beside_the_page_of_the_first_start()
    {
        using var client = factory.CreateCaller();
        await client.PatchAsJsonAsync("/api/settings", new AppSettingsPatch(Welcome: new WelcomeSettingsPatch(Answered: false)), Json);

        Assert.True((await client.GetFromJsonAsync<ImportSourcesResponse>("/api/records/import/sources", Json))!.Offered);
        Assert.False((await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json))!.Import.Offered);
    }

    [Fact]
    public async Task Saying_no_to_the_first_import_is_remembered_too()
    {
        using var client = factory.CreateCaller();

        await client.PatchAsJsonAsync(
            "/api/settings",
            new AppSettingsPatch(Import: new ImportSettingsPatch(Offered: true)),
            Json);

        var sources = await client.GetFromJsonAsync<ImportSourcesResponse>("/api/records/import/sources", Json);

        Assert.True(sources!.Offered);
    }

    [Fact]
    public async Task A_folder_an_earlier_version_used_is_offered_with_what_it_holds()
    {
        // Where an earlier version kept captures is the host's knowledge; the API counts and offers.
        Write("one", "Cyberpunk 2077");
        Write("two", "Baldurs Gate 3");
        factory.Locator.Folders.Add(new LegacyCaptureFolder(_source, "An earlier CapFrameX"));

        using var client = factory.CreateCaller();
        var sources = await client.GetFromJsonAsync<ImportSourcesResponse>("/api/records/import/sources", Json);

        var offered = Assert.Single(sources!.Sources);
        Assert.Equal(_source, offered.Path);
        Assert.Equal("An earlier CapFrameX", offered.Origin);
        Assert.Equal(2, offered.CaptureCount);
        Assert.False(offered.Listed);
    }

    [Fact]
    public async Task A_platform_without_an_earlier_version_offers_nothing()
    {
        using var client = factory.CreateCaller();

        var sources = await client.GetFromJsonAsync<ImportSourcesResponse>("/api/records/import/sources", Json);

        Assert.Empty(sources!.Sources);
    }

    [Fact]
    public async Task A_folder_named_twice_or_without_captures_is_not_offered_twice_or_at_all()
    {
        Write("one", "Cyberpunk 2077");
        var empty = Path.Combine(_source, "empty");
        Directory.CreateDirectory(empty);

        factory.Locator.Folders.Add(new LegacyCaptureFolder(_source, "captures"));
        factory.Locator.Folders.Add(new LegacyCaptureFolder(_source + Path.DirectorySeparatorChar, "observed folder"));
        factory.Locator.Folders.Add(new LegacyCaptureFolder(empty, "empty"));
        factory.Locator.Folders.Add(new LegacyCaptureFolder(Path.Combine(_source, "gone"), "gone"));
        factory.Locator.Folders.Add(new LegacyCaptureFolder("relative", "not a path"));

        using var client = factory.CreateCaller();
        var sources = await client.GetFromJsonAsync<ImportSourcesResponse>("/api/records/import/sources", Json);

        Assert.Equal("captures", Assert.Single(sources!.Sources).Origin);
    }

    [Fact]
    public async Task The_folder_the_service_watches_is_offered_for_what_is_only_a_file_there()
    {
        // CapFrameX 1.x keeps its captures in that very folder unless told otherwise.
        Directory.CreateDirectory(factory.CaptureDirectory);
        var watched = Path.Combine(factory.CaptureDirectory, "CapFrameX-watched.json");
        File.Copy(Write("one", "Cyberpunk 2077"), watched, overwrite: true);

        try
        {
            using var client = factory.CreateCaller();
            var sources = await client.GetFromJsonAsync<ImportSourcesResponse>("/api/records/import/sources", Json);

            var offered = Assert.Single(sources!.Sources);
            Assert.Equal((factory.CaptureDirectory, "Capture folder", 1, new FileInfo(watched).Length), (offered.Path, offered.Origin, offered.CaptureCount, offered.Bytes));
            Assert.True(sources.FreeBytes > 0);
            Assert.True(offered.Listed);

            // Nobody names a folder: the service knows them.
            var run = await RunAsync(client, new ImportRunRequest());

            Assert.Equal((ImportRunStates.Finished, 1, 1), (run.State, run.Total, run.Imported));
            Assert.Empty((await client.GetFromJsonAsync<ImportSourcesResponse>("/api/records/import/sources", Json))!.Sources);
        }
        finally
        {
            File.Delete(watched);
        }
    }

    [Fact]
    public async Task A_folder_the_user_names_is_imported_in_the_background_too()
    {
        Write("one", "Cyberpunk 2077");
        await File.WriteAllTextAsync(Path.Combine(_source, "notes.json"), "{}");
        using var client = factory.CreateCaller();

        var run = await RunAsync(client, new ImportRunRequest(_source));

        Assert.Equal((ImportRunStates.Finished, 2, 1, 1), (run.State, run.Total, run.Imported, run.Failed));
        Assert.Equal(Path.Combine(_source, "notes.json"), Assert.Single(run.Failures).File);

        var forgotten = await (await client.DeleteAsync("/api/records/import/run")).Content.ReadFromJsonAsync<ImportRunDto>(Json);
        Assert.Equal(ImportRunStates.None, forgotten!.State);
    }

    [Theory]
    [InlineData("Captures")]
    [InlineData("")]
    [InlineData(null)]
    public async Task An_import_in_the_background_takes_no_path_that_is_none(string? path)
    {
        using var client = factory.CreateCaller();

        var response = await client.PostAsJsonAsync("/api/records/import/run", new ImportRunRequest(path ?? Path.Combine(_source, "no-such-folder")), Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ImportRunStates.None, (await client.GetFromJsonAsync<ImportRunDto>("/api/records/import/run", Json))!.State);
    }

    [Fact]
    public async Task Stopping_an_import_that_does_not_run_is_no_error()
    {
        using var client = factory.CreateCaller();

        var response = await client.PostAsync("/api/records/import/run/cancel", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task An_imported_record_is_corrected_like_any_other()
    {
        var path = Write("one", "Cyberpunk 2077");
        await ImportAsync(_source);
        File.Delete(path);
        using var client = factory.CreateCaller();
        var id = Assert.Single((await client.GetFromJsonAsync<RecordsListResponse>("/api/records", Json))!.Records).Id;

        // Opened before, so that a copy of it is kept.
        Assert.Null((await client.GetFromJsonAsync<RecordDetailDto>($"/api/records/{id}", Json))!.Info.Comment);

        var response = await client.PatchAsJsonAsync($"/api/records/{id}", new RecordEdit(Comment: "new driver"), Json);

        var detail = await response.Content.ReadFromJsonAsync<RecordDetailDto>(Json);
        Assert.Equal(("new driver", "Cyberpunk 2077", true), (detail!.Info.Comment, detail.Info.GameName, detail.Source.InDatabase));
        Assert.Equal("new driver", Assert.Single((await client.GetFromJsonAsync<RecordsListResponse>("/api/records?search=driver", Json))!.Records).Comment);
    }

    private static async Task<ImportRunDto> RunAsync(HttpClient client, ImportRunRequest request)
    {
        var response = await client.PostAsJsonAsync("/api/records/import/run", request, Json);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        for (var tries = 0; tries < 600; tries++)
        {
            var run = (await client.GetFromJsonAsync<ImportRunDto>("/api/records/import/run", Json))!;

            if (run.State != ImportRunStates.Running)
            {
                return run;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException("The import did not end.");
    }

    private async Task<ImportResultDto> ImportAsync(string path)
    {
        using var client = factory.CreateCaller();

        var response = await client.PostAsJsonAsync("/api/records/import", new ImportRequest(path), Json);

        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<ImportResultDto>(Json);
        Assert.NotNull(result);

        return result;
    }

    private string Write(string name, string game, int[]? runFrames = null)
    {
        var session = new LegacySession
        {
            Hash = Guid.NewGuid().ToString("N"),
            Info = new SessionInfo
            {
                Id = Guid.NewGuid(),
                GameName = game,
                ProcessName = "game.exe",
                Processor = "Ryzen 9 9950X",
                GPU = "RTX 5090",
                OS = "Windows 11",
                CreationDate = new DateTime(2026, 9, 20, 18, 10, 0, DateTimeKind.Utc),
            },
            Runs = [.. (runFrames ?? [RecordSeed.FrameCount]).Select(Run)],
        };

        var path = Path.Combine(_source, name + ".json");
        File.WriteAllText(path, JsonConvert.SerializeObject(session));

        return path;
    }

    private static LegacyRun Run(int frames)
    {
        var random = new Random(frames);
        var frametimes = new double[frames];
        var times = new double[frames];
        var latency = new double[frames];
        var elapsed = 0d;

        for (var i = 0; i < frames; i++)
        {
            frametimes[i] = 10d + random.NextDouble() * 15d;
            times[i] = elapsed;
            latency[i] = 25d + random.NextDouble() * 10d;
            elapsed += frametimes[i] / 1000d;
        }

        return new LegacyRun
        {
            PresentMonRuntime = "DXGI",
            SampleTime = (int)Math.Ceiling(elapsed),
            CaptureData = new SessionCaptureData(frames)
            {
                TimeInSeconds = times,
                MsBetweenPresents = frametimes,
                PcLatency = latency,
            },
        };
    }
}
