using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Contracts.Records;

namespace CapFrameX.Service.Api.Tests;

/// <summary>The three routes captures are handed over by.</summary>
public sealed class ShareEndpointTests(GuardedApiFactory factory) : IClassFixture<GuardedApiFactory>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _root = Path.Combine(factory.CaptureDirectory, "cfx-share-" + Guid.NewGuid().ToString("N"));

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
    public async Task A_file_is_made_looked_into_and_taken_over()
    {
        var seeded = await RecordSeed.WriteAsync(factory, _root);
        using var client = factory.CreateCaller();

        var made = await client.PostAsJsonAsync("/api/share", new ShareRequest([seeded.Id], "Für dich"), Json);

        Assert.Equal((HttpStatusCode.OK, "application/octet-stream"), (made.StatusCode, made.Content.Headers.ContentType?.MediaType));
        Assert.Equal("Für dich.capframex", made.Content.Headers.ContentDisposition?.FileNameStar);
        var file = await made.Content.ReadAsByteArrayAsync();

        using (var archive = new ZipArchive(new MemoryStream(file)))
        {
            Assert.Equal([Path.GetFileName(seeded.Path), SharedFile.AboutName], archive.Entries.Select(entry => entry.FullName));
            Assert.Equal("CapFrameX export: 1 of 1", archive.Comment);
        }

        var seen = await LookAsync();
        Assert.Equal(("Für dich", null), (seen.Title, Assert.Single(seen.Captures).RecordId));

        await RecordSeed.ClearAsync(factory);
        var none = await (await client.PostAsync("/api/share/import?captures=5", new ByteArrayContent(file))).Content.ReadFromJsonAsync<SharedImportDto>(Json);
        Assert.Equal((0, 0, 0), (none!.Imported, none.AlreadyKnown, none.Failed));

        var done = await (await client.PostAsync("/api/share/import?captures=0&comparison=true", new ByteArrayContent(file))).Content.ReadFromJsonAsync<SharedImportDto>(Json);
        Assert.Equal((1, null), (done!.Imported, done.ComparisonId));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/records/{Assert.Single(done.RecordIds)}")).StatusCode);
        Assert.Equal(done.RecordIds[0], Assert.Single((await LookAsync()).Captures).RecordId);

        async Task<SharedFileDto> LookAsync() =>
            (await (await client.PostAsync("/api/share/look", new ByteArrayContent(file))).Content.ReadFromJsonAsync<SharedFileDto>(Json))!;
    }

    [Fact]
    public async Task What_cannot_be_shared_or_opened_is_said()
    {
        using var client = factory.CreateCaller();

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/share", new ShareRequest([Guid.NewGuid()]), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/share", new ShareRequest(), Json)).StatusCode);

        foreach (var route in new[] { "/api/share/look", "/api/share/import" })
        {
            var refused = await client.PostAsync(route, new ByteArrayContent("hello"u8.ToArray()));

            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("This is no file of CapFrameX.", await refused.Content.ReadAsStringAsync());
        }
    }
}
