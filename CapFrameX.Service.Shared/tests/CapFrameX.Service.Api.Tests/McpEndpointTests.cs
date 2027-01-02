using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Contracts.Analysis;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Core.Security;

namespace CapFrameX.Service.Api.Tests;

/// <summary>Who reaches the MCP server, how it answers, and what it does with the records.</summary>
public sealed class McpEndpointTests(GuardedApiFactory factory) : IClassFixture<GuardedApiFactory>, IAsyncLifetime
{
    private const string Ping = """{"jsonrpc":"2.0","id":1,"method":"ping"}""";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(factory.CaptureDirectory);

        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        using var window = factory.CreateCaller();
        await window.PatchAsJsonAsync("/api/settings", new AppSettingsPatch(Mcp: new McpSettingsPatch(Enabled: false)), Json);
        await RecordSeed.ClearAsync(factory);
    }

    private async Task<HttpStatusCode> PostAsync(string? authorization, string host = GuardedApiFactory.OwnHost, string? origin = null)
    {
        using var client = factory.CreateCaller(token: null, host: host, origin: origin);

        if (authorization is not null)
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", authorization);
        }

        using var answer = await client.PostAsync(McpCaller.Path, McpCaller.Body(Ping));

        return answer.StatusCode;
    }

    private async Task<McpCaller> ClientAsync()
    {
        using var window = factory.CreateCaller();

        return McpCaller.With(factory.CreateCaller(token: null), await McpCaller.EnableAsync(window));
    }

    [Fact]
    public async Task It_is_off_until_it_is_switched_on_and_its_token_stays_until_it_is_renewed()
    {
        using var window = factory.CreateCaller();
        Assert.False((await window.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json))!.Mcp!.Enabled);
        Assert.Equal(HttpStatusCode.NotFound, await PostAsync("Bearer x"));

        var token = await McpCaller.EnableAsync(window);
        Assert.Matches("^[0-9a-f]{64}$", token);
        Assert.Equal(HttpStatusCode.OK, await PostAsync("Bearer " + token));

        // Off and on again, no client has to be set up anew.
        await window.PatchAsJsonAsync("/api/settings", new AppSettingsPatch(Mcp: new McpSettingsPatch(Enabled: false)), Json);
        Assert.Equal(HttpStatusCode.NotFound, await PostAsync("Bearer " + token));
        Assert.Equal(token, await McpCaller.EnableAsync(window));

        var renewed = await (await window.PatchAsJsonAsync("/api/settings", new AppSettingsPatch(Mcp: new McpSettingsPatch(RenewToken: true)), Json)).Content.ReadFromJsonAsync<AppSettingsDto>(Json);
        Assert.NotEqual(token, renewed!.Mcp!.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync("Bearer " + token));
        Assert.Equal(HttpStatusCode.OK, await PostAsync("Bearer " + renewed.Mcp.AccessToken));
    }

    [Fact]
    public async Task Neither_token_opens_the_door_of_the_other()
    {
        using var window = factory.CreateCaller();
        var token = await McpCaller.EnableAsync(window);

        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(null));
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync("Bearer"));
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync("Bearer " + token[..^1]));
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync("Basic " + token));
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync("Bearer " + GuardedApiFactory.Token));
        Assert.Equal(HttpStatusCode.Unauthorized, (await window.PostAsync(McpCaller.Path, McpCaller.Body(Ping))).StatusCode);

        using var client = factory.CreateCaller(token: null);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/settings")).StatusCode);
        client.DefaultRequestHeaders.Add(LocalApiGuard.TokenHeaderName, token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/settings")).StatusCode);
    }

    [Theory]
    [InlineData(GuardedApiFactory.OwnHost, "https://evil.example.com")]
    [InlineData(GuardedApiFactory.OwnHost, "null")]
    [InlineData(GuardedApiFactory.OwnHost, "http://localhost:4200")]
    [InlineData("evil.example.com:17337", null)]
    [InlineData("127.0.0.1:80", null)]
    public async Task No_web_page_gets_in_even_with_the_token(string host, string? origin)
    {
        using var window = factory.CreateCaller();
        var token = await McpCaller.EnableAsync(window);

        Assert.Equal(HttpStatusCode.Forbidden, await PostAsync("Bearer " + token, host, origin));

        // Nor is a page told that it may ask.
        using var page = factory.CreateCaller(token: null, host: host, origin: origin);
        using var asked = new HttpRequestMessage(HttpMethod.Options, McpCaller.Path);
        asked.Headers.Add("Access-Control-Request-Method", "POST");
        using var answer = await page.SendAsync(asked);
        Assert.Equal(HttpStatusCode.Forbidden, answer.StatusCode);
        Assert.DoesNotContain(answer.Headers, header => header.Key.StartsWith("Access-Control", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task It_speaks_the_protocol_as_1_9_does()
    {
        using var window = factory.CreateCaller();
        var token = await McpCaller.EnableAsync(window);
        using var bare = factory.CreateCaller(token: null);
        bare.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // No stream to listen at, no session to end.
        using var listened = await bare.GetAsync(McpCaller.Path);
        Assert.Equal((HttpStatusCode.MethodNotAllowed, "POST"), (listened.StatusCode, listened.Content.Headers.Allow.Single()));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await bare.DeleteAsync(McpCaller.Path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bare.PostAsync(McpCaller.Path + "/other", McpCaller.Body(Ping))).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await bare.PostAsync(McpCaller.Path, McpCaller.Body(Ping, "text/plain"))).StatusCode);

        // A notification gets no answer, and what is no request is told so.
        using var noted = await bare.PostAsync(McpCaller.Path, McpCaller.Body("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));
        Assert.Equal((HttpStatusCode.Accepted, string.Empty), (noted.StatusCode, await noted.Content.ReadAsStringAsync()));
        Assert.Contains("-32700", await (await bare.PostAsync(McpCaller.Path, McpCaller.Body("{"))).Content.ReadAsStringAsync());
        Assert.Contains("-32600", await (await bare.PostAsync(McpCaller.Path, McpCaller.Body("{}"))).Content.ReadAsStringAsync());

        // A client that reads streams gets its answer as one.
        bare.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/event-stream");
        using var streamed = await bare.PostAsync(McpCaller.Path, McpCaller.Body(Ping));
        Assert.Equal("text/event-stream", streamed.Content.Headers.ContentType!.MediaType);
        Assert.Equal("event: message\ndata: {\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}\n\n", await streamed.Content.ReadAsStringAsync());

        using var client = McpCaller.With(factory.CreateCaller(token: null), token);
        var hello = (await client.AskAsync("initialize", new { protocolVersion = "2025-06-18", capabilities = new { } }))["result"]!;
        Assert.Equal("CapFrameX", hello["serverInfo"]!["name"]!.GetValue<string>(), ignoreCase: true);
        Assert.NotNull(hello["capabilities"]!["tools"]);
        Assert.Equal(-32601, (await client.AskAsync("resources/list"))["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32602, (await client.AskAsync("tools/call", new { name = "cfx_unheard_of" }))["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task A_host_offers_the_tools_it_has_something_for()
    {
        using var client = await ClientAsync();
        var tools = (await client.AskAsync("tools/list"))["result"]!["tools"]!.AsArray();
        var names = tools.Select(tool => tool!["name"]!.GetValue<string>()).ToArray();

        Assert.Equal(names.Order(StringComparer.Ordinal), names);
        Assert.Contains("cfx_get_metrics", names);

        // This host has no capture and no overlay.
        Assert.DoesNotContain("cfx_start_capture", names);
        Assert.DoesNotContain("cfx_list_tile_profiles", names);
    }

    [Fact]
    public async Task The_records_are_listed_measured_compared_and_annotated()
    {
        var first = await RecordSeed.WriteAsync(factory, factory.CaptureDirectory, comment: "before the driver", runs: 2);
        var second = await RecordSeed.WriteAsync(factory, factory.CaptureDirectory, comment: "after the driver");
        await RecordSeed.WriteAsync(factory, factory.CaptureDirectory, game: "Portal");
        using var client = await ClientAsync();

        Assert.StartsWith("pong", (await client.UseAsync("cfx_ping")).Content[0]!["text"]!.GetValue<string>());
        Assert.Equal(3, (await client.CallAsync("cfx_list_records")).AsArray().Count);
        var listed = (await client.CallAsync("cfx_list_records", new { filter = "cyberpunk 2077" })).AsArray();
        Assert.Equal(new[] { first.Id, second.Id }.Order(), listed.Select(record => Guid.Parse(Id(record!))).Order());

        var record = await client.CallAsync("cfx_get_record", new { id = first.Id });
        Assert.Equal(2, Property(record, "runs").GetValue<int>());

        // The number of the page in the window.
        var metrics = await client.CallAsync("cfx_get_metrics", new { id = first.Id });
        using var window = factory.CreateCaller();
        var page = await window.GetFromJsonAsync<AnalysisDto>($"/api/records/{first.Id}/analysis", Json);
        var average = metrics["runs"]![0]!["metrics"]!.AsArray().Single(metric => metric!["metric"]!.GetValue<string>() == "Average")!["value"]!.GetValue<double>();
        Assert.Equal(page!.Metrics.Single(metric => metric.Key == "average").Value, average);

        foreach (var (tool, arguments) in new (string, object)[]
        {
            ("cfx_compare_records", new { ids = new[] { first.Id, second.Id } }),
            ("cfx_get_frametimes", new { id = first.Id }),
            ("cfx_find_stutters", new { id = first.Id }),
            ("cfx_find_freezes", new { id = first.Id }),
            ("cfx_get_low_fps_windows", new { id = first.Id }),
            ("cfx_get_metric_over_time", new { id = first.Id }),
            ("cfx_get_runs_consistency", new { id = first.Id }),
            ("cfx_search_records", new { query = "Cyberpunk" }),
        })
        {
            Assert.NotEmpty((await client.CallAsync(tool, arguments)).ToJsonString());
        }

        var changed = await client.CallAsync("cfx_set_record_comment", new { id = first.Id, comment = "baseline" });
        Assert.Equal("before the driver", Property(changed, "oldComment").GetValue<string>());
        Assert.Equal("baseline", Property(await client.CallAsync("cfx_get_record", new { id = first.Id }), "comment").GetValue<string>());

        Assert.Contains("There is no record", await client.RefusedAsync("cfx_get_record", new { id = Guid.NewGuid() }));
        Assert.NotEmpty(await client.RefusedAsync("cfx_get_metrics", new { id = @"C:\Windows\win.ini" }));
    }

    private static string Id(System.Text.Json.Nodes.JsonNode record) => Property(record, "id").GetValue<string>();

    private static System.Text.Json.Nodes.JsonNode Property(System.Text.Json.Nodes.JsonNode of, string name) =>
        of.AsObject().First(property => string.Equals(property.Key, name, StringComparison.OrdinalIgnoreCase)).Value!;
}
