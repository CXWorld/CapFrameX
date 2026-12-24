using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Contracts.Comparison;
using CapFrameX.Service.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// The saved comparison sets, through <c>/api/comparisons</c>.
/// </summary>
/// <remarks>
/// What a set is for is that it comes back as it was saved: its records in their order, their names
/// in the set, and the view's options. And what it must never do is lose a record without saying
/// so - a capture deleted from the library stays in the set, reported as missing.
/// </remarks>
public sealed class ComparisonEndpointTests(GuardedApiFactory factory)
    : IClassFixture<GuardedApiFactory>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _root = Path.Combine(factory.CaptureDirectory, "cfx-comparison-" + Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        factory.Trash.Refuse = false;
        await RecordSeed.ClearAsync(factory);

        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>().ComparisonSets.ExecuteDeleteAsync();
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
    public async Task A_set_comes_back_as_it_was_saved()
    {
        var first = await RecordSeed.WriteAsync(factory, _root, game: "Cyberpunk 2077");
        var second = await RecordSeed.WriteAsync(factory, _root, game: "Doom: The Dark Ages");
        using var client = factory.CreateCaller();

        var options = new ComparisonOptionsDto(
            Metrics: ["average", "p1", "p0dot2"],
            LabelFirst: "comment",
            LabelSecond: "gpu",
            Sort: "metric-2",
            Descending: false,
            Grouped: true,
            Baseline: second.Id,
            Tab: "lshape",
            RangeStart: 2.5,
            RangeEnd: 8,
            Curve: "fps");

        var response = await client.PostAsJsonAsync(
            "/api/comparisons",
            new CreateComparisonSetRequest(
                "285K core configurations",
                // The order chosen, not the order of the library: the second record first.
                [new ComparisonSetItemRequest(second.Id, Label: "Half the E-cores"), new ComparisonSetItemRequest(first.Id, Caption: "Cyberpunk 2077 · 8P + 16E")],
                "Cores switched off one way and another",
                options),
            Json);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<ComparisonSetDto>(Json);
        Assert.Equal($"/api/comparisons/{created!.Id}", response.Headers.Location?.AbsolutePath);

        var set = await client.GetFromJsonAsync<ComparisonSetDto>($"/api/comparisons/{created.Id}", Json);

        Assert.Equal("285K core configurations", set!.Name);
        Assert.Equal("Cores switched off one way and another", set.Description);
        Assert.Equal(1, set.Revision);
        Assert.Equal([second.Id, first.Id], set.Items.Select(item => item.RecordId));
        Assert.Equal([0, 1], set.Items.Select(item => item.Position));
        Assert.Equal("Half the E-cores", set.Items[0].Label);
        Assert.Equal("Cyberpunk 2077 · 8P + 16E", set.Items[1].Caption);
        Assert.Equal("Doom: The Dark Ages", set.Items[0].Record!.GameName);
        Assert.Equal(options with { Metrics = null }, set.Options with { Metrics = null });
        Assert.Equal(options.Metrics, set.Options.Metrics);
    }

    [Fact]
    public async Task The_list_is_A_to_Z_and_counts_what_each_set_names()
    {
        var record = await RecordSeed.WriteAsync(factory, _root);
        using var client = factory.CreateCaller();

        await CreateAsync(client, "RTX 5090 vs RX 9070 XT", record.Id);
        await CreateAsync(client, "Driver 32.0.101.9175", record.Id, Guid.NewGuid());

        var sets = (await client.GetFromJsonAsync<ComparisonSetSummaryDto[]>("/api/comparisons", Json))!;

        Assert.Equal(["Driver 32.0.101.9175", "RTX 5090 vs RX 9070 XT"], sets.Select(set => set.Name));
        Assert.Equal(2, sets[0].RecordCount);
        Assert.Equal(1, sets[0].MissingCount);
        Assert.Equal(0, sets[1].MissingCount);
    }

    [Fact]
    public async Task A_record_deleted_from_the_library_stays_in_the_set_as_missing()
    {
        // Decided: the set keeps the item, read back without a record and with the caption it was
        // saved with, so the user sees which capture is gone and takes it out - or not. Dropping it
        // silently would change a saved comparison behind the user's back.
        var kept = await RecordSeed.WriteAsync(factory, _root, comment: "kept");
        var gone = await RecordSeed.WriteAsync(factory, _root, comment: "gone");
        using var client = factory.CreateCaller();

        var set = await CreateAsync(
            client,
            "Before and after",
            [new ComparisonSetItemRequest(kept.Id), new ComparisonSetItemRequest(gone.Id, Caption: "Cyberpunk 2077 · gone")]);

        (await client.DeleteAsync($"/api/records/{gone.Id}")).EnsureSuccessStatusCode();

        var read = await client.GetFromJsonAsync<ComparisonSetDto>($"/api/comparisons/{set.Id}", Json);

        Assert.Equal(2, read!.Items.Count);
        Assert.NotNull(read.Items[0].Record);
        Assert.Null(read.Items[1].Record);
        Assert.Equal(gone.Id, read.Items[1].RecordId);
        Assert.Equal("Cyberpunk 2077 · gone", read.Items[1].Caption);

        var listed = await client.GetFromJsonAsync<ComparisonSetSummaryDto[]>("/api/comparisons", Json);
        Assert.Equal(1, listed!.Single().MissingCount);

        // Taking it out is a save of the records that are left.
        var saved = await client.PatchAsJsonAsync(
            $"/api/comparisons/{set.Id}",
            new UpdateComparisonSetRequest(Items: [new ComparisonSetItemRequest(kept.Id)], ExpectedRevision: read.Revision),
            Json);

        saved.EnsureSuccessStatusCode();
        Assert.Equal([kept.Id], (await saved.Content.ReadFromJsonAsync<ComparisonSetDto>(Json))!.Items.Select(item => item.RecordId));
    }

    [Fact]
    public async Task Saving_replaces_the_records_and_counts_the_revision()
    {
        var a = await RecordSeed.WriteAsync(factory, _root);
        var b = await RecordSeed.WriteAsync(factory, _root);
        var c = await RecordSeed.WriteAsync(factory, _root);
        using var client = factory.CreateCaller();
        var set = await CreateAsync(client, "Three", a.Id, b.Id);

        var response = await client.PatchAsJsonAsync(
            $"/api/comparisons/{set.Id}",
            new UpdateComparisonSetRequest(
                Items: [new ComparisonSetItemRequest(c.Id), new ComparisonSetItemRequest(a.Id, Label: "first")],
                Options: new ComparisonOptionsDto(Metrics: ["median"]),
                ExpectedRevision: 1),
            Json);

        response.EnsureSuccessStatusCode();
        var saved = await response.Content.ReadFromJsonAsync<ComparisonSetDto>(Json);

        Assert.Equal(2, saved!.Revision);
        Assert.Equal([c.Id, a.Id], saved.Items.Select(item => item.RecordId));
        Assert.Equal("first", saved.Items[1].Label);
        Assert.Equal(["median"], saved.Options.Metrics);
        Assert.Equal("Three", saved.Name);
    }

    [Fact]
    public async Task Renaming_leaves_the_records_alone()
    {
        var record = await RecordSeed.WriteAsync(factory, _root);
        using var client = factory.CreateCaller();
        var set = await CreateAsync(client, "Old name", record.Id);

        var response = await client.PatchAsJsonAsync($"/api/comparisons/{set.Id}", new UpdateComparisonSetRequest(Name: "  New name  "), Json);

        response.EnsureSuccessStatusCode();
        var renamed = await response.Content.ReadFromJsonAsync<ComparisonSetDto>(Json);

        Assert.Equal("New name", renamed!.Name);
        Assert.Equal([record.Id], renamed.Items.Select(item => item.RecordId));
    }

    [Fact]
    public async Task A_save_against_an_older_revision_is_refused_rather_than_written_over()
    {
        var record = await RecordSeed.WriteAsync(factory, _root);
        using var client = factory.CreateCaller();
        var set = await CreateAsync(client, "Shared", record.Id);

        // Another window saves first.
        (await client.PatchAsJsonAsync($"/api/comparisons/{set.Id}", new UpdateComparisonSetRequest(Description: "changed", ExpectedRevision: 1), Json))
            .EnsureSuccessStatusCode();

        var stale = await client.PatchAsJsonAsync($"/api/comparisons/{set.Id}", new UpdateComparisonSetRequest(Description: "mine", ExpectedRevision: 1), Json);

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("saved meanwhile", await stale.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var read = await client.GetFromJsonAsync<ComparisonSetDto>($"/api/comparisons/{set.Id}", Json);
        Assert.Equal("changed", read!.Description);
    }

    [Fact]
    public async Task Names_are_unique_whatever_their_case()
    {
        var record = await RecordSeed.WriteAsync(factory, _root);
        using var client = factory.CreateCaller();
        var first = await CreateAsync(client, "Driver test", record.Id);
        var second = await CreateAsync(client, "Other", record.Id);

        var created = await client.PostAsJsonAsync(
            "/api/comparisons",
            new CreateComparisonSetRequest("DRIVER TEST", [new ComparisonSetItemRequest(record.Id)]),
            Json);
        var renamed = await client.PatchAsJsonAsync($"/api/comparisons/{second.Id}", new UpdateComparisonSetRequest(Name: "driver test"), Json);
        var copied = await client.PostAsJsonAsync($"/api/comparisons/{first.Id}/duplicate", new DuplicateComparisonSetRequest("Driver Test"), Json);

        Assert.Equal(HttpStatusCode.Conflict, created.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, renamed.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, copied.StatusCode);

        // Its own name, in another case, is not taken.
        var recased = await client.PatchAsJsonAsync($"/api/comparisons/{first.Id}", new UpdateComparisonSetRequest(Name: "Driver Test"), Json);
        Assert.Equal(HttpStatusCode.OK, recased.StatusCode);
    }

    [Fact]
    public async Task A_copy_has_the_records_names_and_options_of_its_original()
    {
        var a = await RecordSeed.WriteAsync(factory, _root);
        var b = await RecordSeed.WriteAsync(factory, _root);
        using var client = factory.CreateCaller();
        var original = await CreateAsync(
            client,
            "Original",
            [new ComparisonSetItemRequest(b.Id, Label: "B"), new ComparisonSetItemRequest(a.Id)],
            new ComparisonOptionsDto(Metrics: ["p1"], Tab: "table"));

        var response = await client.PostAsJsonAsync($"/api/comparisons/{original.Id}/duplicate", new DuplicateComparisonSetRequest("Copy"), Json);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var copy = await response.Content.ReadFromJsonAsync<ComparisonSetDto>(Json);

        Assert.NotEqual(original.Id, copy!.Id);
        Assert.Equal("Copy", copy.Name);
        Assert.Equal(1, copy.Revision);
        Assert.Equal([b.Id, a.Id], copy.Items.Select(item => item.RecordId));
        Assert.Equal("B", copy.Items[0].Label);
        Assert.Equal("table", copy.Options.Tab);
        Assert.Equal(["p1"], copy.Options.Metrics);
    }

    [Fact]
    public async Task Deleting_a_set_deletes_no_record()
    {
        var record = await RecordSeed.WriteAsync(factory, _root);
        using var client = factory.CreateCaller();
        var set = await CreateAsync(client, "Gone soon", record.Id);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/comparisons/{set.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/comparisons/{set.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/comparisons/{set.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/records/{record.Id}")).StatusCode);

        using var scope = factory.Services.CreateScope();
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>().ComparisonSetItems.CountAsync());
    }

    [Theory]
    [InlineData("", "a")]
    [InlineData("Empty", "none")]
    [InlineData("Twice", "twice")]
    [InlineData("Metric", "loudness")]
    [InlineData("Range", "backwards")]
    public async Task What_cannot_be_a_set_is_refused_with_the_reason(string name, string fault)
    {
        var record = await RecordSeed.WriteAsync(factory, _root);
        using var client = factory.CreateCaller();

        IReadOnlyList<ComparisonSetItemRequest> items = fault switch
        {
            "none" => [],
            "twice" => [new ComparisonSetItemRequest(record.Id), new ComparisonSetItemRequest(record.Id)],
            _ => [new ComparisonSetItemRequest(record.Id)],
        };

        var options = fault switch
        {
            "loudness" => new ComparisonOptionsDto(Metrics: ["average", "loudness"]),
            "backwards" => new ComparisonOptionsDto(RangeStart: 9, RangeEnd: 3),
            _ => null,
        };

        var response = await client.PostAsJsonAsync("/api/comparisons", new CreateComparisonSetRequest(name, items, Options: options), Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Empty(await client.GetFromJsonAsync<ComparisonSetSummaryDto[]>("/api/comparisons", Json) ?? []);
    }

    [Fact]
    public async Task An_unknown_set_is_not_found()
    {
        using var client = factory.CreateCaller();

        var response = await client.GetAsync($"/api/comparisons/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task The_sets_are_behind_the_guard()
    {
        using var anonymous = factory.CreateCaller(token: null);
        using var foreign = factory.CreateCaller(origin: "https://evil.example");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/comparisons")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonymous.PostAsJsonAsync("/api/comparisons", new CreateComparisonSetRequest("x", [new ComparisonSetItemRequest(Guid.NewGuid())]), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await foreign.DeleteAsync($"/api/comparisons/{Guid.NewGuid()}")).StatusCode);
    }

    private static Task<ComparisonSetDto> CreateAsync(HttpClient client, string name, params Guid[] records) =>
        CreateAsync(client, name, [.. records.Select(id => new ComparisonSetItemRequest(id))]);

    private static async Task<ComparisonSetDto> CreateAsync(
        HttpClient client,
        string name,
        IReadOnlyList<ComparisonSetItemRequest> items,
        ComparisonOptionsDto? options = null)
    {
        var response = await client.PostAsJsonAsync("/api/comparisons", new CreateComparisonSetRequest(name, items, Options: options), Json);

        response.EnsureSuccessStatusCode();

        return (await response.Content.ReadFromJsonAsync<ComparisonSetDto>(Json))!;
    }
}
