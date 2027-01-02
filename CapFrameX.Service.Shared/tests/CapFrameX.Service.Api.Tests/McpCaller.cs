using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CapFrameX.Service.Contracts.Settings;

namespace CapFrameX.Service.Api.Tests;

/// <summary>An MCP client as an assistant on this PC is one: it has the access token and nothing of the window's.</summary>
/// <param name="client">What it asks with.</param>
internal sealed class McpCaller(HttpClient client) : IDisposable
{
    /// <summary>Where the server answers.</summary>
    public const string Path = "/mcp";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private int _id;

    /// <summary>Switches the server on as the settings page does, and hands out the token.</summary>
    /// <param name="window">The window.</param>
    public static async Task<string> EnableAsync(HttpClient window)
    {
        using var answer = await window.PatchAsJsonAsync("/api/settings", new AppSettingsPatch(Mcp: new McpSettingsPatch(Enabled: true)), Json);
        answer.EnsureSuccessStatusCode();

        return (await answer.Content.ReadFromJsonAsync<AppSettingsDto>(Json))!.Mcp!.AccessToken!;
    }

    /// <summary>A client with the token.</summary>
    /// <param name="client">A bare client of the host.</param>
    /// <param name="token">The token.</param>
    public static McpCaller With(HttpClient client, string token)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return new McpCaller(client);
    }

    /// <summary>Sends a request and returns the whole answer.</summary>
    public async Task<JsonObject> AskAsync(string method, object? parameters = null)
    {
        using var answer = await client.PostAsJsonAsync(Path, new { jsonrpc = "2.0", id = ++_id, method, @params = parameters }, Json);
        answer.EnsureSuccessStatusCode();
        var said = (await answer.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(_id, said["id"]!.GetValue<int>());

        return said;
    }

    /// <summary>Calls a tool and returns its content, and whether it refused.</summary>
    public async Task<(JsonArray Content, bool Refused)> UseAsync(string tool, object? arguments = null)
    {
        var said = await AskAsync("tools/call", new { name = tool, arguments = arguments ?? new { } });
        Assert.True(said["error"] is null, said.ToJsonString());

        return (said["result"]!["content"]!.AsArray(), said["result"]!["isError"]?.GetValue<bool>() == true);
    }

    /// <summary>Calls a tool that has to work, and returns its JSON.</summary>
    public async Task<JsonNode> CallAsync(string tool, object? arguments = null)
    {
        var (content, refused) = await UseAsync(tool, arguments);
        var text = content[0]!["text"]!.GetValue<string>();
        Assert.False(refused, $"{tool}: {text}");

        return JsonNode.Parse(text)!;
    }

    /// <summary>Calls a tool that has to refuse, and returns what it says.</summary>
    public async Task<string> RefusedAsync(string tool, object? arguments = null)
    {
        var (content, refused) = await UseAsync(tool, arguments);
        Assert.True(refused, $"{tool}: {content.ToJsonString()}");

        return content[0]!["text"]!.GetValue<string>();
    }

    public static StringContent Body(string text, string type = "application/json") => new(text, Encoding.UTF8, type);

    public void Dispose() => client.Dispose();
}
