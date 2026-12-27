using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Contracts.Aggregation;
using CapFrameX.Service.Records;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// The aggregation over captures somebody recorded: the running user's own, copied into the test's
/// capture folder.
/// </summary>
/// <remarks>
/// The hand-written captures of <see cref="AggregationEndpointTests"/> have the shape the tests need;
/// these have the shape real files have - several runs, sensor data, present modes, frame
/// generation, whatever the machine recorded. The test reports itself skipped where the folder has
/// no two captures of one game, so a green run on a build agent is no evidence that it ran.
/// </remarks>
public sealed class AggregationRealCaptureTests(AggregationApiFactory factory)
    : IClassFixture<AggregationApiFactory>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task InitializeAsync() => factory.ClearAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [RequiresRealCaptureSetFact]
    public async Task Real_captures_aggregate_to_the_numbers_of_the_desktop_app_and_are_written_as_it_writes_them()
    {
        foreach (var files in RealCaptureSet.Games)
        {
            await factory.ClearAsync();
            await AggregateAsync(files);
        }
    }

    private async Task AggregateAsync(IReadOnlyList<string> files)
    {
        var provider = new FrametimeStatisticProvider(new AnalysisSettings());
        var copies = files.Select(file =>
        {
            var copy = Path.Combine(factory.CaptureDirectory, Path.GetFileName(file));
            File.Copy(file, copy);

            return copy;
        }).ToList();

        await factory.ScanAsync();
        var ids = new List<Guid>();

        foreach (var copy in copies)
        {
            ids.Add(await factory.IdOfAsync(copy));
        }

        using var client = factory.CreateCaller();
        var response = await client.PostAsJsonAsync("/api/aggregation/preview", new AggregationRequest(ids), Json);
        var preview = (await response.Content.ReadFromJsonAsync<AggregationPreviewDto>(Json))!;

        // 1.x's aggregation page, step by step (AggregationViewModel).
        var sessions = new List<ISession>();
        foreach (var copy in copies)
        {
            sessions.Add((await new RecordFileReader().ReadAsync(copy)).Session!);
        }

        var entries = sessions
            .Select(session => provider.GetMetricAnalysis(
                new MetricSamples
                {
                    Frametimes = session.Runs.SelectMany(run => run.CaptureData.MsBetweenPresents).ToArray(),
                    Displaytimes = session.Runs.SelectMany(run => run.CaptureData.MsBetweenDisplayChange).ToArray(),
                },
                false,
                "P1",
                "P0dot2"))
            .ToList();
        var flags = provider.GetOutlierAnalysis(entries, "Second", 3);

        Assert.Equal(copies.Count, preview.Counted);
        Assert.Equal(entries.Select(entry => (double?)entry.Average), preview.Runs.Select(run => run.Average));
        Assert.Equal(entries.Select(entry => Number(entry.Second)), preview.Runs.Select(run => run.Second));
        Assert.Equal(entries.Select(entry => Number(entry.Third)), preview.Runs.Select(run => run.Third));
        Assert.Equal(flags, preview.Runs.Select(run => run.Outlier));

        var all = sessions.SelectMany(session => session.Runs).SelectMany(run => run.CaptureData.MsBetweenPresents).ToArray();
        var together = provider.GetMetricAnalysis(new MetricSamples { Frametimes = all, Displaytimes = all }, false, "P1", "P0dot2");
        Assert.Equal(together.Average, preview.Result!.Average);
        Assert.Equal(Number(together.Second), preview.Result.Second);
        Assert.Equal(Number(together.Third), preview.Result.Third);

        // Written with every run, as 1.x's "Aggregate including outliers" writes it.
        var saved = await client.PostAsJsonAsync("/api/aggregation", new AggregationRequest(ids, IncludeOutliers: true), Json);
        Assert.Equal(HttpStatusCode.Created, saved.StatusCode);
        var result = (await saved.Content.ReadFromJsonAsync<AggregationSavedDto>(Json))!;
        var written = new RecordFileReader().Parse(await client.GetStringAsync($"/api/records/{result.Record!.Id}/file")).Session!;
        var runs = sessions.SelectMany(session => session.Runs).ToList();

        Assert.Equal(runs.Count, written.Runs.Count);
        Assert.Equal(all, written.Runs.SelectMany(run => run.CaptureData.MsBetweenPresents));
        Assert.Equal(sessions[0].Info.Processor, written.Info.Processor);
        Assert.Equal(sessions[0].Info.GPU, written.Info.GPU);
        // 1.x's NormalizeStartTimesOfSessionRuns.
        var start = 0d;
        var times = new List<double>();
        foreach (var frametime in all)
        {
            times.Add(start);
            start += 1E-03 * frametime;
        }

        Assert.Equal(times, written.Runs.SelectMany(run => run.CaptureData.TimeInSeconds));

        if (runs.All(run => run.SensorData2 is not null))
        {
            var measured = 0d;
            var measures = new List<double>();
            foreach (var interval in runs.SelectMany(run => run.SensorData2.BetweenMeasureTimes))
            {
                measured += interval;
                measures.Add(measured);
            }

            Assert.Equal(measures, written.Runs.SelectMany(run => run.SensorData2.MeasureTime.Values));
        }
        else
        {
            Assert.All(written.Runs, run => Assert.Null(run.SensorData2));
        }
    }

    private static double? Number(double value) => double.IsFinite(value) ? value : null;
}

/// <summary>Up to four captures of every game with two or more in the running user's folder.</summary>
internal static class RealCaptureSet
{
    /// <summary>The folder CapFrameX 1.x writes its captures into.</summary>
    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "CapFrameX",
        "Captures");

    /// <summary>The captures, grouped by game; none where there are none.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Games { get; } = Find();

    private static List<IReadOnlyList<string>> Find()
    {
        if (!Directory.Exists(Folder))
        {
            return [];
        }

        var reader = new RecordFileReader();
        var readable = new List<(string Path, string Process, string? Hash)>();

        foreach (var file in Directory.GetFiles(Folder, "*" + RecordFileReader.Extension, SearchOption.TopDirectoryOnly))
        {
            var session = reader.ReadAsync(file).GetAwaiter().GetResult().Session;

            if (session?.Info?.ProcessName is { Length: > 0 } process
                && session.Runs.Any(run => run.CaptureData?.TimeInSeconds?.Length > 0))
            {
                readable.Add((file, process.ToLowerInvariant(), session.Hash));
            }
        }

        // A file that repeats another's identity is one the index leaves out.
        return readable
            .DistinctBy(capture => capture.Hash)
            .GroupBy(capture => capture.Process)
            .Where(group => group.Count() >= 2)
            .Select(group => (IReadOnlyList<string>)[.. group.Take(4).Select(capture => capture.Path)])
            .ToList();
    }
}

/// <summary>A test that needs two captures of one game in the running user's folder.</summary>
public sealed class RequiresRealCaptureSetFactAttribute : FactAttribute
{
    /// <summary>Creates the attribute and skips the test when there are no such captures.</summary>
    public RequiresRealCaptureSetFactAttribute()
    {
        if (RealCaptureSet.Games.Count == 0)
        {
            Skip = $"No two captures of one game under '{RealCaptureSet.Folder}'.";
        }
    }
}
