using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Contracts.Comparison;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// Which saved set was open last, through <c>/api/settings</c>: what the comparison view writes
/// when a set is opened or let go, and reads at the next start.
/// </summary>
public sealed class ComparisonSettingsEndpointTests(GuardedApiFactory factory)
    : IClassFixture<GuardedApiFactory>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task InitializeAsync()
    {
        await ForgetAsync();

        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>().ComparisonSets.ExecuteDeleteAsync();
    }

    public Task DisposeAsync() => ForgetAsync();

    [Fact]
    public async Task No_set_is_remembered_until_one_is_opened()
    {
        using var client = factory.CreateCaller();

        var settings = await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json);

        Assert.NotNull(settings!.Comparison);
        Assert.Null(settings.Comparison!.LastSetId);
    }

    [Fact]
    public async Task The_open_set_is_kept_and_comes_back_at_the_next_read()
    {
        var set = Guid.NewGuid();
        using var client = factory.CreateCaller();

        var response = await RememberAsync(client, set);
        var answered = await response.Content.ReadFromJsonAsync<AppSettingsDto>(Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(set, answered!.Comparison!.LastSetId);

        var read = await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json);

        Assert.Equal(set, read!.Comparison!.LastSetId);
    }

    [Fact]
    public async Task Letting_go_of_the_set_forgets_it()
    {
        using var client = factory.CreateCaller();
        await RememberAsync(client, Guid.NewGuid());

        var response = await client.PatchAsJsonAsync(
            "/api/settings",
            new AppSettingsPatch(Comparison: new ComparisonSettingsPatch(ForgetLastSet: true)),
            Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null((await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json))!.Comparison!.LastSetId);
    }

    [Fact]
    public async Task The_wire_names_are_the_ones_the_frontend_sends()
    {
        var set = Guid.NewGuid();
        using var client = factory.CreateCaller();

        // Written out, not serialized from the types: this is what the page sends.
        using var remember = new StringContent($$"""{ "comparison": { "lastSetId": "{{set}}" } }""", System.Text.Encoding.UTF8, "application/json");
        using var forget = new StringContent("""{ "comparison": { "forgetLastSet": true } }""", System.Text.Encoding.UTF8, "application/json");

        var remembered = await client.PatchAsync("/api/settings", remember);
        var body = await remembered.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, remembered.StatusCode);
        Assert.Contains($"\"comparison\":{{\"lastSetId\":\"{set}\"}}", body);

        var forgotten = await client.PatchAsync("/api/settings", forget);

        Assert.Contains("\"comparison\":{\"lastSetId\":null}", await forgotten.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Deleting_the_remembered_set_forgets_it()
    {
        using var client = factory.CreateCaller();
        var kept = await CreateAsync(client, "Kept");
        var deleted = await CreateAsync(client, "Deleted");

        await RememberAsync(client, deleted);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/comparisons/{deleted}")).StatusCode);
        Assert.Null((await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json))!.Comparison!.LastSetId);

        // Deleting another set leaves the remembered one alone.
        await RememberAsync(client, kept);
        var other = await CreateAsync(client, "Another");

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/comparisons/{other}")).StatusCode);
        Assert.Equal(kept, (await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json))!.Comparison!.LastSetId);
    }

    [Fact]
    public async Task A_deletion_that_finds_no_set_changes_nothing()
    {
        var set = Guid.NewGuid();
        using var client = factory.CreateCaller();
        await RememberAsync(client, set);

        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/comparisons/{set}")).StatusCode);
        Assert.Equal(set, (await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json))!.Comparison!.LastSetId);
    }

    private static Task<HttpResponseMessage> RememberAsync(HttpClient client, Guid set) =>
        client.PatchAsJsonAsync(
            "/api/settings",
            new AppSettingsPatch(Comparison: new ComparisonSettingsPatch(set)),
            Json);

    private async Task ForgetAsync()
    {
        using var client = factory.CreateCaller();

        await client.PatchAsJsonAsync(
            "/api/settings",
            new AppSettingsPatch(Comparison: new ComparisonSettingsPatch(ForgetLastSet: true)),
            Json);
    }

    /// <summary>Saves a set of one record the library does not have, which a set may name.</summary>
    private static async Task<Guid> CreateAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/comparisons",
            new CreateComparisonSetRequest(name, [new ComparisonSetItemRequest(Guid.NewGuid())]),
            Json);

        response.EnsureSuccessStatusCode();

        return (await response.Content.ReadFromJsonAsync<ComparisonSetDto>(Json))!.Id;
    }
}
