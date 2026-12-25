using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Records;

namespace CapFrameX.Service.Api.Tests;

/// <summary>Captures as files, by the two routes the page asks: one by its record, several or all as an archive.</summary>
public sealed class RecordExportEndpointTests(GuardedApiFactory factory) : IClassFixture<GuardedApiFactory>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _root = Path.Combine(factory.CaptureDirectory, "cfx-export-" + Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        await RecordSeed.ClearAsync(factory);
    }

    public Task DisposeAsync()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A temp folder that outlives the run is not a test failure.
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task One_capture_comes_as_a_file_of_its_name()
    {
        var seeded = await RecordSeed.WriteAsync(factory, _root);
        using var client = factory.CreateCaller();
        client.DefaultRequestHeaders.Add("Origin", "app://capframex");

        var response = await client.GetAsync($"/api/records/{seeded.Id}/file");

        Assert.Equal((HttpStatusCode.OK, "application/json"), (response.StatusCode, response.Content.Headers.ContentType?.MediaType));
        Assert.Equal(("attachment", Path.GetFileName(seeded.Path)), (response.Content.Headers.ContentDisposition?.DispositionType, response.Content.Headers.ContentDisposition?.FileName));
        Assert.Contains("Content-Disposition", string.Join(",", response.Headers.GetValues("Access-Control-Expose-Headers")));
        Assert.Equal(await File.ReadAllBytesAsync(seeded.Path), await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task What_is_not_there_is_no_file()
    {
        var seeded = await RecordSeed.WriteAsync(factory, _root);
        File.Delete(seeded.Path);
        using var client = factory.CreateCaller();

        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync($"/api/records/{seeded.Id}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/records/{Guid.NewGuid()}/file")).StatusCode);
    }

    [Fact]
    public async Task All_captures_come_in_one_archive_or_those_that_were_chosen()
    {
        var one = await RecordSeed.WriteAsync(factory, _root);
        using var client = factory.CreateCaller();

        var response = await client.PostAsJsonAsync("/api/records/export", new RecordExportRequest(), Json);

        Assert.Equal((HttpStatusCode.OK, "application/zip"), (response.StatusCode, response.Content.Headers.ContentType?.MediaType));
        Assert.Matches(@"^CapFrameX-captures-\d{4}-\d{2}-\d{2}T\d{6}\.zip$", response.Content.Headers.ContentDisposition?.FileName);
        using (var archive = new ZipArchive(await response.Content.ReadAsStreamAsync()))
        {
            var entry = Assert.Single(archive.Entries);
            Assert.Equal(Path.GetFileName(one.Path), entry.Name);
            Assert.Equal("CapFrameX export: 1 of 1", archive.Comment);
            using var text = new StreamReader(entry.Open());
            Assert.True(new RecordFileReader().Parse(await text.ReadToEndAsync()).IsSuccess);
        }

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/records/export", new RecordExportRequest([one.Id]), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/records/export", new RecordExportRequest([Guid.NewGuid()]), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/records/export", new RecordExportRequest([]), Json)).StatusCode);
    }

    [Fact]
    public async Task Without_captures_there_is_nothing_to_export()
    {
        using var client = factory.CreateCaller();

        var response = await client.PostAsJsonAsync("/api/records/export", new RecordExportRequest(), Json);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("There are no captures yet.", await response.Content.ReadAsStringAsync());
    }
}
