using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Contracts.Aggregation;
using CapFrameX.Service.Contracts.Analysis;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Records;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// The aggregation over the API: the runs and their outliers, what cannot be aggregated and why,
/// and the record that saving writes.
/// </summary>
/// <remarks>
/// Every capture is a file in 1.x's format in the capture folder, indexed by the record index, as a
/// capture the user saved is. The expected numbers are computed the way 1.x's aggregation page
/// computes them (<c>AggregationViewModel</c>): one <c>GetMetricAnalysis</c> per record over the
/// frame times of all its runs, <c>GetOutlierAnalysis</c> over those, and the result over the
/// frames of the records taken together.
/// </remarks>
public sealed class AggregationEndpointTests(AggregationApiFactory factory)
    : IClassFixture<AggregationApiFactory>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly FrametimeStatisticProvider Provider = new(new AnalysisSettings());

    public Task InitializeAsync() => factory.ClearAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Every_run_is_measured_as_the_desktop_app_measures_an_entry()
    {
        var paths = WriteSession();
        var ids = await IndexAsync(paths);

        var preview = await PreviewAsync(new AggregationRequest(ids));

        Assert.Equal(4, preview.Counted);
        Assert.Equal("Cyberpunk 2077", preview.GameName);
        Assert.Equal("Cyberpunk2077.exe", preview.ProcessName);
        Assert.Equal(new AggregationSettingsDto("p1", "p0dot2", "second", 3), preview.Options);

        for (var i = 0; i < paths.Length; i++)
        {
            var expected = await DesktopEntryAsync(paths[i]);
            var run = preview.Runs[i];

            Assert.Equal(ids[i], run.RecordId);
            Assert.Equal(expected.Average, run.Average);
            Assert.Equal(expected.Second, run.Second);
            Assert.Equal(expected.Third, run.Third);
            Assert.Null(run.LeftOut);
            Assert.NotNull(run.Record);
        }
    }

    [Fact]
    public async Task The_outliers_are_the_ones_the_desktop_app_flags()
    {
        var paths = WriteSession();
        var ids = await IndexAsync(paths);
        var entries = new List<IMetricAnalysis>();

        foreach (var path in paths)
        {
            entries.Add(await DesktopEntryAsync(path));
        }

        var flags = Provider.GetOutlierAnalysis(entries, "Second", 3);
        var median = Provider.GetPQuantileSequence(entries.Select(entry => entry.Second).ToList(), 0.5);

        var preview = await PreviewAsync(new AggregationRequest(ids));

        Assert.Equal([false, false, true, false], flags);
        Assert.Equal(flags, preview.Runs.Select(run => run.Outlier));
        Assert.Equal(1, preview.Outliers);
        Assert.Equal(median, preview.Median);

        for (var i = 0; i < entries.Count; i++)
        {
            var deviation = preview.Runs[i].Deviation!.Value;

            Assert.Equal((entries[i].Second - median) / median * 100d, deviation, 10);

            // The mark and the number say the same thing.
            Assert.Equal(Math.Abs(deviation) > 3, preview.Runs[i].Outlier);
        }
    }

    [Fact]
    public async Task The_result_is_the_frames_of_the_runs_taken_together_with_and_without_the_outliers()
    {
        var paths = WriteSession();
        var ids = await IndexAsync(paths);
        var all = await FrametimesAsync(paths);
        var withoutOutlier = await FrametimesAsync([paths[0], paths[1], paths[3]]);

        var preview = await PreviewAsync(new AggregationRequest(ids));

        var expected = Provider.GetMetricAnalysis(new MetricSamples { Frametimes = all, Displaytimes = all }, false, "P1", "P0dot2");
        Assert.True(preview.CanAggregate);
        Assert.Equal(expected.Average, preview.Result!.Average);
        Assert.Equal(expected.Second, preview.Result.Second);
        Assert.Equal(expected.Third, preview.Result.Third);
        Assert.Equal(4, preview.Result.Runs);
        Assert.Equal(all.Count, preview.Result.Frames);

        var expectedWithout = Provider.GetMetricAnalysis(new MetricSamples { Frametimes = withoutOutlier, Displaytimes = withoutOutlier }, false, "P1", "P0dot2");
        Assert.Equal(expectedWithout.Average, preview.WithoutOutliers!.Average);
        Assert.Equal(expectedWithout.Second, preview.WithoutOutliers.Second);
        Assert.Equal(expectedWithout.Third, preview.WithoutOutliers.Third);
        Assert.Equal(3, preview.WithoutOutliers.Runs);
    }

    [Fact]
    public async Task The_options_of_the_request_win_over_the_settings_and_the_settings_over_1x()
    {
        var paths = WriteSession();
        var ids = await IndexAsync(paths);
        using var client = factory.CreateCaller();

        var patched = await client.PatchAsJsonAsync(
            "/api/settings",
            new AppSettingsPatch(Aggregation: new AggregationSettingsPatch(ThirdMetric: "p5", OutlierPercentage: 9)),
            Json);
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);

        try
        {
            var fromSettings = await PreviewAsync(new AggregationRequest(ids));
            Assert.Equal(new AggregationSettingsDto("p1", "p5", "second", 9), fromSettings.Options);
            Assert.Equal((await DesktopEntryAsync(paths[0], "P1", "P5")).Third, fromSettings.Runs[0].Third);

            var asked = await PreviewAsync(new AggregationRequest(ids, SecondMetric: "p0dot1", RelatedMetric: "average", OutlierPercentage: 1));
            Assert.Equal(new AggregationSettingsDto("p0dot1", "p5", "average", 1), asked.Options);

            var entries = new List<IMetricAnalysis>();
            foreach (var path in paths)
            {
                entries.Add(await DesktopEntryAsync(path, "P0dot1", "P5"));
            }

            Assert.Equal(Provider.GetOutlierAnalysis(entries, "Average", 1), asked.Runs.Select(run => run.Outlier));
        }
        finally
        {
            await client.PatchAsJsonAsync(
                "/api/settings",
                new AppSettingsPatch(Aggregation: new AggregationSettingsPatch(ThirdMetric: "p0dot2", OutlierPercentage: 3)),
                Json);
        }
    }

    [Theory]
    [InlineData("{\"recordIds\":[],\"secondMetric\":\"average\"}")]
    [InlineData("{\"recordIds\":[],\"thirdMetric\":\"gpuActiveAverage\"}")]
    [InlineData("{\"recordIds\":[],\"relatedMetric\":\"fourth\"}")]
    [InlineData("{\"recordIds\":[],\"outlierPercentage\":10}")]
    [InlineData("{\"secondMetric\":\"p1\"}")]
    public async Task A_request_that_cannot_be_read_is_refused_with_what_is_wrong(string body)
    {
        using var client = factory.CreateCaller();

        var response = await client.PostAsync("/api/aggregation/preview", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_capture_of_another_game_is_left_out_with_the_reason()
    {
        var paths = WriteSession();
        var other = AggregationCaptures.Write(factory.CaptureDirectory, "starfield", seed: 9, frameMs: 11.3, process: "Starfield.exe", game: "Starfield");
        var ids = await IndexAsync([paths[0], other, paths[1]]);

        var preview = await PreviewAsync(new AggregationRequest(ids));

        Assert.Equal(2, preview.Counted);
        Assert.True(preview.CanAggregate);
        Assert.Equal("Cyberpunk 2077", preview.GameName);
        Assert.Null(preview.Runs[1].Average);
        Assert.Equal(
            "Recorded from Starfield.exe, the first capture from Cyberpunk2077.exe. An aggregate holds the runs of one game.",
            preview.Runs[1].LeftOut);
        Assert.Equal(2, preview.Result!.Runs);
    }

    [Fact]
    public async Task Fewer_than_two_runs_of_one_game_cannot_be_aggregated_and_the_preview_says_why()
    {
        var paths = WriteSession();
        var other = AggregationCaptures.Write(factory.CaptureDirectory, "starfield", seed: 9, frameMs: 11.3, process: "Starfield.exe", game: "Starfield");
        var ids = await IndexAsync([paths[0], other]);

        var none = await PreviewAsync(new AggregationRequest([]));
        var one = await PreviewAsync(new AggregationRequest([ids[0]]));
        var mixed = await PreviewAsync(new AggregationRequest(ids));

        Assert.False(none.CanAggregate);
        Assert.Equal("Choose the captures to aggregate in the list: at least two of one game, each one a run.", none.Reason);
        Assert.False(one.CanAggregate);
        Assert.Equal("One capture is chosen. Choose at least one more of the same game: each capture is a run.", one.Reason);
        Assert.False(mixed.CanAggregate);
        Assert.Equal("Only one of the chosen captures counts. Aggregating needs at least two captures of one game.", mixed.Reason);
        Assert.Null(mixed.Result);
        Assert.Null(mixed.Median);
    }

    [Fact]
    public async Task A_record_that_is_gone_or_unreadable_is_left_out_with_the_reason()
    {
        var paths = WriteSession();
        var ids = await IndexAsync(paths);
        File.WriteAllText(paths[1], "{ not a capture");

        var preview = await PreviewAsync(new AggregationRequest([ids[0], Guid.NewGuid(), ids[1], ids[3]]));

        Assert.Equal("This record is not in the library any more.", preview.Runs[1].LeftOut);
        Assert.StartsWith("Its capture cannot be read", preview.Runs[2].LeftOut);
        Assert.Equal(2, preview.Counted);
    }

    [Fact]
    public async Task A_preview_writes_nothing()
    {
        var ids = await IndexAsync(WriteSession());

        await PreviewAsync(new AggregationRequest(ids));

        Assert.Equal(4, Directory.GetFiles(factory.CaptureDirectory).Length);
    }

    [Fact]
    public async Task Saving_without_the_outliers_makes_a_record_the_library_lists_and_analysis_reads()
    {
        var paths = WriteSession();
        var ids = await IndexAsync(paths);
        using var client = factory.CreateCaller();
        var preview = await PreviewAsync(new AggregationRequest(ids));

        var response = await client.PostAsJsonAsync("/api/aggregation", new AggregationRequest(ids), Json);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<AggregationSavedDto>(Json))!;
        Assert.Equal((null, null), (saved.FileName, saved.Problem));
        Assert.Equal(4, Directory.GetFiles(factory.CaptureDirectory).Length);
        Assert.False(saved.IncludesOutliers);
        Assert.Equal(preview.WithoutOutliers, saved.Result);
        Assert.NotNull(saved.Record);
        Assert.Equal($"/api/records/{saved.Record!.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal(3, saved.Record.RunCount);
        Assert.Equal("Cyberpunk 2077", saved.Record.GameName);

        // The library lists it, and the analysis of the new record is the result of the preview.
        var list = await client.GetFromJsonAsync<RecordsListResponse>("/api/records", Json);
        Assert.Contains(list!.Records, record => record.Id == saved.Record.Id);

        var analysis = await client.GetFromJsonAsync<AnalysisDto>(
            $"/api/records/{saved.Record.Id}/analysis?metrics=average,p1,p0dot2",
            Json);
        Assert.Equal(saved.Result.Average, analysis!.Metrics[0].Value);
        Assert.Equal(saved.Result.Second, analysis.Metrics[1].Value);
        Assert.Equal(saved.Result.Third, analysis.Metrics[2].Value);
    }

    [Fact]
    public async Task The_new_record_is_1x_s_the_runs_chained_and_the_system_of_the_first_capture()
    {
        var first = AggregationCaptures.Write(factory.CaptureDirectory, "a", seed: 1, frameMs: 7.06, runs: 2, processor: "Core Ultra 9 285K", sensors: true);
        var second = AggregationCaptures.Write(factory.CaptureDirectory, "b", seed: 2, frameMs: 7.08, processor: "Ryzen 7 9800X3D", sensors: true);
        var ids = await IndexAsync([first, second]);
        using var client = factory.CreateCaller();

        var response = await client.PostAsJsonAsync("/api/aggregation", new AggregationRequest(ids), Json);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<AggregationSavedDto>(Json))!;
        var export = await client.GetAsync($"/api/records/{saved.Record!.Id}/file");
        var local = factory.Time.GetUtcNow().LocalDateTime;
        Assert.Equal($"CapFrameX-Cyberpunk2077.exe-{local:yyyy-MM-dd'T'HHmmss}.json", export.Content.Headers.ContentDisposition?.FileName);
        var written = new RecordFileReader().Parse(await export.Content.ReadAsStringAsync()).Session!;
        var sources = new[] { await ReadAsync(first), await ReadAsync(second) };
        var sourceRuns = sources.SelectMany(source => source.Runs).ToList();

        // Every run of every record, in the order chosen.
        Assert.Equal(3, written.Runs.Count);
        Assert.Equal(sourceRuns.Select(run => run.Hash), written.Runs.Select(run => run.Hash));
        Assert.Equal(sourceRuns.SelectMany(run => run.CaptureData.MsBetweenPresents), written.Runs.SelectMany(run => run.CaptureData.MsBetweenPresents));

        // 1.x's NormalizeStartTimesOfSessionRuns: frame times and sensor times run on as one timeline.
        var start = 0d;
        var measured = 0d;
        var expectedTimes = new List<double>();
        var expectedMeasures = new List<double>();

        foreach (var run in sourceRuns)
        {
            foreach (var frametime in run.CaptureData.MsBetweenPresents)
            {
                expectedTimes.Add(start);
                start += 1E-03 * frametime;
            }

            foreach (var interval in run.SensorData2.BetweenMeasureTimes)
            {
                measured += interval;
                expectedMeasures.Add(measured);
            }
        }

        Assert.Equal(expectedTimes, written.Runs.SelectMany(run => run.CaptureData.TimeInSeconds));
        Assert.Equal(expectedMeasures, written.Runs.SelectMany(run => run.SensorData2.MeasureTime.Values));

        // The system is the first record's, the identity 1.x's hash over the runs.
        Assert.Equal("Core Ultra 9 285K", written.Info.Processor);
        Assert.Equal("RTX 5090", written.Info.GPU);
        Assert.Equal("Z890", written.Info.Motherboard);
        Assert.Equal("581.15", written.Info.GPUDriverVersion);
        Assert.Equal("3840x2160", written.Info.ResolutionInfo);
        Assert.Equal("D3D12", written.Info.ApiInfo);
        Assert.Equal("Cyberpunk2077.exe", written.Info.ProcessName);
        Assert.Equal("Cyberpunk 2077", written.Info.GameName);
        Assert.Equal(string.Empty, written.Info.Comment);
        Assert.Equal(factory.Time.GetUtcNow().UtcDateTime, written.Info.CreationDate.ToUniversalTime());
        Assert.Equal(Application.Capture.LegacyCaptureRecordWriter.Identity(sourceRuns), written.Hash);

        // The sources are untouched.
        Assert.Equal(0, sources[1].Runs[0].CaptureData.TimeInSeconds[0]);
    }

    [Fact]
    public async Task Saving_with_the_outliers_keeps_every_run()
    {
        var ids = await IndexAsync(WriteSession());
        using var client = factory.CreateCaller();
        var preview = await PreviewAsync(new AggregationRequest(ids));

        var response = await client.PostAsJsonAsync("/api/aggregation", new AggregationRequest(ids, IncludeOutliers: true), Json);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<AggregationSavedDto>(Json))!;
        Assert.True(saved.IncludesOutliers);
        Assert.Equal(preview.Result, saved.Result);
        Assert.Equal(4, saved.Record!.RunCount);
    }

    [Fact]
    public async Task The_same_runs_saved_twice_name_the_record_that_holds_them()
    {
        var ids = await IndexAsync(WriteSession());
        using var client = factory.CreateCaller();

        var first = await client.PostAsJsonAsync("/api/aggregation", new AggregationRequest(ids), Json);
        var saved = (await first.Content.ReadFromJsonAsync<AggregationSavedDto>(Json))!;
        factory.Time.Advance(TimeSpan.FromMinutes(1));
        var again = await client.PostAsJsonAsync("/api/aggregation", new AggregationRequest(ids), Json);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        using var problem = JsonDocument.Parse(await again.Content.ReadAsStringAsync());
        Assert.Equal(saved.Record!.Id.ToString(), problem.RootElement.GetProperty("recordId").GetString());
        Assert.StartsWith("These runs are saved already, as", problem.RootElement.GetProperty("detail").GetString());
        Assert.Equal(5, (await client.GetFromJsonAsync<RecordsListResponse>("/api/records", Json))!.Total);
    }

    [Fact]
    public async Task Saving_what_cannot_be_aggregated_is_refused_with_the_reason()
    {
        var ids = await IndexAsync([AggregationCaptures.Write(factory.CaptureDirectory, "alone", seed: 1, frameMs: 7.06)]);
        using var client = factory.CreateCaller();

        var response = await client.PostAsJsonAsync("/api/aggregation", new AggregationRequest(ids), Json);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            "One capture is chosen. Choose at least one more of the same game: each capture is a run.",
            problem.RootElement.GetProperty("detail").GetString());
        Assert.Single(Directory.GetFiles(factory.CaptureDirectory));
    }

    /// <summary>Four captures of one scene; the third stutters, which pulls its P1 far below the others.</summary>
    private string[] WriteSession() =>
    [
        AggregationCaptures.Write(factory.CaptureDirectory, "run1", seed: 1, frameMs: 7.06),
        AggregationCaptures.Write(factory.CaptureDirectory, "run2", seed: 2, frameMs: 7.08),
        AggregationCaptures.Write(factory.CaptureDirectory, "run3", seed: 3, frameMs: 7.10, spikeEvery: 40),
        AggregationCaptures.Write(factory.CaptureDirectory, "run4", seed: 4, frameMs: 7.04),
    ];

    private async Task<Guid[]> IndexAsync(IReadOnlyList<string> paths)
    {
        await factory.ScanAsync();

        var ids = new Guid[paths.Count];

        for (var i = 0; i < paths.Count; i++)
        {
            ids[i] = await factory.IdOfAsync(paths[i]);
        }

        return ids;
    }

    private async Task<AggregationPreviewDto> PreviewAsync(AggregationRequest request)
    {
        using var client = factory.CreateCaller();
        var response = await client.PostAsJsonAsync("/api/aggregation/preview", request, Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<AggregationPreviewDto>(Json))!;
    }

    private static async Task<ISession> ReadAsync(string path) => (await new RecordFileReader().ReadAsync(path)).Session!;

    /// <summary>1.x's entry: the record's frame times of all runs, measured once.</summary>
    private static async Task<IMetricAnalysis> DesktopEntryAsync(string path, string second = "P1", string third = "P0dot2")
    {
        var session = await ReadAsync(path);
        var frametimes = session.Runs.SelectMany(run => run.CaptureData.MsBetweenPresents).ToArray();
        var displaytimes = session.Runs.SelectMany(run => run.CaptureData.MsBetweenDisplayChange).ToArray();

        return Provider.GetMetricAnalysis(new MetricSamples { Frametimes = frametimes, Displaytimes = displaytimes }, false, second, third);
    }

    private static async Task<IList<double>> FrametimesAsync(IEnumerable<string> paths)
    {
        var frametimes = new List<double>();

        foreach (var path in paths)
        {
            frametimes.AddRange((await ReadAsync(path)).Runs.SelectMany(run => run.CaptureData.MsBetweenPresents));
        }

        return frametimes;
    }
}
