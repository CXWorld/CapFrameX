using System.Net;
using System.Net.Http.Headers;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Shared.Tests.Server;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Capture;

/// <summary>The list of programs that are no games, as the server has it, under the user's own changes.</summary>
public sealed class IgnoreListExchangeTests : IDisposable
{
    private const string Address = "https://updates.capframex.com/api/v1/ignored-processes";

    private readonly PlayedServer _server = new();
    private readonly FakeTimeProvider _time = new();
    private readonly Wanted _wanted = new();

    public void Dispose() => _server.Dispose();

    private CaptureIgnoreList List() => new(new ProcessCatalog(["steam", "Discord"], new Dictionary<string, string?>()), _server);

    private IgnoreListExchange Exchange(CaptureIgnoreList list) => new(list, _wanted, _server.Way, NullLogger<IgnoreListExchange>.Instance, _time);

    private void Serves(params string[] names) => _server.Answer = request =>
    {
        const string Tag = "\"one\"";
        var same = request.Headers.IfNoneMatch.Any(tag => tag.Tag == Tag);
        var answer = same
            ? new HttpResponseMessage(HttpStatusCode.NotModified)
            : PlayedServer.Json($$"""{ "schemaVersion": 1, "names": [{{string.Join(", ", names.Select(name => $"\"{name}\""))}}] }""");
        answer.Headers.ETag = new EntityTagHeaderValue(Tag);

        return answer;
    };

    [Fact]
    public async Task The_servers_list_stands_in_place_of_the_one_that_came_along_and_the_users_changes_on_top()
    {
        var list = List();
        list.Ignore("MyTool");
        list.Unignore("Discord");
        Serves("Discord", "EpicGamesLauncher.exe");
        using var exchange = Exchange(list);

        Assert.True(await exchange.RefreshAsync());

        // Off the server's list is off the list, and what the user has said stays.
        Assert.Equal(["capframex-ui", "CapFrameX.Service.Linux", "CapFrameX.Service.Windows", "EpicGamesLauncher", "MyTool"], list.Names);
        Assert.False(list.IsIgnored("steam.exe"));

        // The next service has it without asking, and asks only for another one.
        var next = List();
        Assert.Equal(list.Names, next.Names);
        using var again = Exchange(next);
        Assert.False(await again.RefreshAsync());
        Assert.Equal([("GET " + Address, ""), ("GET " + Address, "")], _server.Heard);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "")]
    [InlineData(HttpStatusCode.Redirect, "")]
    [InlineData(HttpStatusCode.OK, "<html>")]
    [InlineData(HttpStatusCode.OK, "null")]
    [InlineData(HttpStatusCode.OK, """{ "schemaVersion": 2, "names": ["a"] }""")]
    [InlineData(HttpStatusCode.OK, """{ "schemaVersion": 1, "names": [] }""")]
    [InlineData(HttpStatusCode.OK, """{ "schemaVersion": 1, "names": ["a", null] }""")]
    [InlineData(HttpStatusCode.OK, """{ "schemaVersion": 1, "names": ["a", "C:\\b"] }""")]
    public async Task What_is_no_list_changes_nothing(HttpStatusCode status, string body)
    {
        var list = List();
        var before = list.Names;
        _server.Answer = _ => new HttpResponseMessage(status) { Content = new StringContent(body) };
        using var exchange = Exchange(list);

        Assert.False(await exchange.RefreshAsync());
        _server.Answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[(1 << 20) + 1]) };
        Assert.False(await exchange.RefreshAsync());
        _server.Answer = _ => throw new HttpRequestException("No way there.");
        Assert.False(await exchange.RefreshAsync());

        Assert.Equal(before, list.Names);
        Assert.False(File.Exists(Path.Combine(_server.ConfigurationDirectory, CaptureIgnoreList.DefaultsFileName)));
    }

    [Fact]
    public void A_file_that_was_spoiled_is_left_out()
    {
        File.WriteAllText(Path.Combine(_server.ConfigurationDirectory, CaptureIgnoreList.DefaultsFileName), """{ "tag": "x", "names": ["../a"] }""");
        Assert.True(List().IsIgnored("steam"));
        Assert.Null(List().DefaultsTag);

        File.WriteAllText(Path.Combine(_server.ConfigurationDirectory, CaptureIgnoreList.DefaultsFileName), "{");
        Assert.True(List().IsIgnored("steam"));
    }

    [Fact]
    public async Task It_looks_soon_after_the_start_and_once_a_day_unless_the_user_does_not_want_that()
    {
        Serves("Discord");
        using var exchange = Exchange(List());
        await exchange.StartAsync(CancellationToken.None);
        Assert.Empty(_server.Heard);

        await PassAsync(IgnoreListExchange.After, 1);
        await PassAsync(IgnoreListExchange.Every, 2);
        _wanted.Current = _wanted.Current with { UpdateIgnoreList = false };
        _time.Advance(IgnoreListExchange.Every);
        await Task.Delay(50);
        Assert.Equal(2, _server.Heard.Count);

        await exchange.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task A_change_of_the_user_is_suggested_where_he_wants_that_and_by_its_name_alone()
    {
        var list = List();
        using var exchange = Exchange(list);
        await exchange.StartAsync(CancellationToken.None);

        list.Ignore("Before.exe");
        _wanted.Current = _wanted.Current with { SuggestIgnored = true };
        list.Ignore("NewLauncher.exe");
        list.Ignore("NewLauncher");
        list.Unignore("steam");
        await Until(() => _server.Heard.Count == 2);
        await exchange.StopAsync(CancellationToken.None);
        list.Ignore("After");

        Assert.Equal(
            [
                ("POST " + Address, """{"schemaVersion":1,"consentVersion":1,"name":"NewLauncher","ignored":true}"""),
                ("POST " + Address, """{"schemaVersion":1,"consentVersion":1,"name":"steam","ignored":false}"""),
            ],
            _server.Heard.OrderBy(heard => heard.Body, StringComparer.Ordinal));
    }

    [Fact]
    public void Nothing_is_suggested_unless_the_user_has_said_so()
    {
        var fresh = CaptureSettingsValidator.Describe(null);
        Assert.Equal((true, false), (fresh.UpdateIgnoreList, fresh.SuggestIgnored));

        var stored = new PersistedCaptureSettings();
        CaptureSettingsValidator.Apply(new CaptureSettingsPatch(UpdateIgnoreList: false, SuggestIgnored: true), stored, []);
        CaptureSettingsValidator.Apply(new CaptureSettingsPatch(LogSensors: true), stored, []);
        Assert.Equal((false, true), (stored.UpdateIgnoreList, stored.SuggestIgnored));
    }

    private async Task PassAsync(TimeSpan time, int heard)
    {
        // The wait may begin a moment after the start.
        for (var tries = 0; tries < 100 && _server.Heard.Count < heard; tries++)
        {
            _time.Advance(tries == 0 ? time : TimeSpan.FromSeconds(1));
            await Task.Delay(20);
        }

        Assert.Equal(heard, _server.Heard.Count);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var tries = 0; tries < 200 && !condition(); tries++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    private sealed class Wanted : ICaptureSettings
    {
        public CaptureSettingsDto Current { get; set; } = CaptureSettingsValidator.Describe(null);

        public event Action<CaptureSettingsDto>? Changed
        {
            add { }
            remove { }
        }

        public Task<(IReadOnlyList<string> Errors, CaptureSettingsDto Settings)> ApplyAsync(CaptureSettingsPatch patch, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
