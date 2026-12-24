using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Core.Security;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// Who is turned away, asked of every route there is and not of a list of them (Windows service plan 4, rule 6): a route that is added later is
/// tried by itself.
/// </summary>
public sealed partial class EveryRouteTests(GuardedApiFactory factory) : IClassFixture<GuardedApiFactory>
{
    private const string Token = GuardedApiFactory.Token;

    /// <summary>Who asks, and what is wrong with him.</summary>
    public static TheoryData<string, string?, string, string?, string?, HttpStatusCode> Strangers => new()
    {
        { "no token", null, GuardedApiFactory.OwnHost, null, null, HttpStatusCode.Unauthorized },
        { "an empty token", "", GuardedApiFactory.OwnHost, null, null, HttpStatusCode.Unauthorized },
        { "a wrong token", "TestTokenTestTokenTestTokenTestTokenTestToX", GuardedApiFactory.OwnHost, null, null, HttpStatusCode.Unauthorized },
        { "a wrong token of another length", Token + "x", GuardedApiFactory.OwnHost, null, null, HttpStatusCode.Unauthorized },
        { "the token in another case", "TESTTOKENTESTTOKENTESTTOKENTESTTOKENTESTTOK", GuardedApiFactory.OwnHost, null, null, HttpStatusCode.Unauthorized },
        { "a wrong token in the address", null, GuardedApiFactory.OwnHost, null, "wrong", HttpStatusCode.Unauthorized },
        { "a page whose name leads here", Token, "evil.example.com:17337", null, null, HttpStatusCode.Forbidden },
        { "another port", Token, "127.0.0.1:80", null, null, HttpStatusCode.Forbidden },
        { "no port", Token, "127.0.0.1", null, null, HttpStatusCode.Forbidden },
        { "another address of this PC", Token, "[::1]:17337", null, null, HttpStatusCode.Forbidden },
        { "a page of the web", Token, GuardedApiFactory.OwnHost, "https://evil.example.com", null, HttpStatusCode.Forbidden },
        { "a page out of a file or a sandbox", Token, GuardedApiFactory.OwnHost, "null", null, HttpStatusCode.Forbidden },
        { "a page of another server on this PC", Token, GuardedApiFactory.OwnHost, "http://localhost:3000", null, HttpStatusCode.Forbidden },
        { "a name that begins like ours", Token, GuardedApiFactory.OwnHost, "app://capframex.evil.example.com", null, HttpStatusCode.Forbidden },
        { "a page of the web with the token in the address", null, GuardedApiFactory.OwnHost, "https://evil.example.com", Token, HttpStatusCode.Forbidden },
    };

    [GeneratedRegex(@"\{[^}]*:guid\}")]
    private static partial Regex Guids();

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex Others();

    private static string Fill(string pattern) => Others().Replace(Guids().Replace(pattern, "6a0f3f0e-0000-4000-8000-000000000001"), "x");

    [Theory]
    [MemberData(nameof(Strangers))]
    public async Task Nobody_gets_in(string who, string? token, string host, string? origin, string? inAddress, HttpStatusCode answer)
    {
        var routes = RouteReviewTests.RoutesOf(factory.Services).ToArray();
        var settings = factory.Services.GetRequiredService<SettingsStore>().Current;
        using var client = factory.CreateCaller(token: null, host: host, origin: origin);

        Assert.True(routes.Length > 70);

        foreach (var (method, pattern, _) in routes)
        {
            using var request = new HttpRequestMessage(
                new HttpMethod(method), Fill(pattern) + (inAddress is null ? string.Empty : $"?{LocalApiGuard.TokenQueryName}={inAddress}"));

            if (token is not null)
            {
                request.Headers.TryAddWithoutValidation(LocalApiGuard.TokenHeaderName, token);
            }

            if (method is not "GET")
            {
                request.Content = JsonContent.Create(new { appearance = new { theme = "dark" }, enabled = true, name = "x", path = @"C:\", profileId = "x" });
            }

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            var said = await response.Content.ReadAsStringAsync();

            Assert.True(answer == response.StatusCode, $"{who}: {method} {pattern} answered {(int)response.StatusCode}");
            Assert.Contains("This API only serves the CapFrameX frontend on this machine.", said);
            Assert.DoesNotContain(Token, said);
        }

        Assert.Equal(settings.Appearance, factory.Services.GetRequiredService<SettingsStore>().Current.Appearance);
        Assert.False(factory.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested);
    }

    [Fact]
    public async Task The_token_in_the_address_opens_the_two_streams_and_nothing_else()
    {
        using var client = factory.CreateCaller(token: null);

        foreach (var (method, pattern, _) in RouteReviewTests.RoutesOf(factory.Services).Where(route => route.Pattern is not ("/api/events" or "/api/stream")))
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), $"{Fill(pattern)}?{LocalApiGuard.TokenQueryName}={Token}");
            using var response = await client.SendAsync(request);

            Assert.True(HttpStatusCode.Unauthorized == response.StatusCode, $"{method} {pattern} answered {(int)response.StatusCode}");
        }

        // Without an upgrade the live stream says what it is, which shows that the guard let it pass.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/stream?{LocalApiGuard.TokenQueryName}={Token}")).StatusCode);
    }

    [Fact]
    public async Task With_the_token_the_same_requests_get_past_the_guard()
    {
        // Else the test above would be content with a service that turns everybody away. Only what changes nothing and ends.
        using var client = factory.CreateCaller();

        foreach (var (_, pattern, _) in RouteReviewTests.RoutesOf(factory.Services).Where(route => route.Method == "GET" && route.Pattern != "/api/events"))
        {
            HttpStatusCode answer;

            try
            {
                answer = (await client.GetAsync(Fill(pattern))).StatusCode;
            }
            catch (InvalidOperationException)
            {
                // The route is reached and asks for a service this host has not.
                continue;
            }

            Assert.False(answer is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, $"{pattern} answered {(int)answer}");
        }
    }

    [Theory]
    [InlineData("/api")]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/api/records/../../api/health")]
    [InlineData("/API/HEALTH")]
    [InlineData("/api//health")]
    public async Task What_is_no_route_says_nothing_either(string path)
    {
        using var client = factory.CreateCaller(token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
    }

    [Theory]
    [InlineData("https://evil.example.com")]
    [InlineData("http://localhost:3000")]
    [InlineData("null")]
    public async Task A_browser_is_not_told_that_a_foreign_page_may_ask(string origin)
    {
        // What it asks before a request with a header of ours. Without this answer it does not send the request.
        using var client = factory.CreateCaller(token: null);

        foreach (var (method, pattern, _) in RouteReviewTests.RoutesOf(factory.Services))
        {
            using var request = new HttpRequestMessage(HttpMethod.Options, Fill(pattern));
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", method);
            request.Headers.Add("Access-Control-Request-Headers", LocalApiGuard.TokenHeaderName);
            using var response = await client.SendAsync(request);

            Assert.DoesNotContain(response.Headers, header => header.Key.StartsWith("Access-Control-Allow", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Theory]
    [InlineData(null, GuardedApiFactory.OwnHost, null, "401")]
    [InlineData("", GuardedApiFactory.OwnHost, null, "401")]
    [InlineData("wrong", GuardedApiFactory.OwnHost, null, "401")]
    [InlineData(Token + "x", GuardedApiFactory.OwnHost, "app://capframex", "401")]
    [InlineData(Token, "evil.example.com:17337", null, "403")]
    [InlineData(Token, "[::1]:17337", null, "403")]
    [InlineData(Token, "127.0.0.1:80", null, "403")]
    [InlineData(Token, GuardedApiFactory.OwnHost, "https://evil.example.com", "403")]
    [InlineData(Token, GuardedApiFactory.OwnHost, "http://localhost:3000", "403")]
    [InlineData(Token, GuardedApiFactory.OwnHost, "null", "403")]
    public async Task No_WebSocket_opens_for_a_stranger(string? token, string host, string? origin, string answer)
    {
        // A browser lets any page open one, and asks nobody before.
        var client = ((TestServer)factory.Services.GetRequiredService<IServer>()).CreateWebSocketClient();
        client.ConfigureRequest = request =>
        {
            request.Headers.Host = host;

            if (origin is not null)
            {
                request.Headers.Origin = origin;
            }
        };

        var address = new Uri($"ws://localhost/api/stream{(token is null ? string.Empty : $"?{LocalApiGuard.TokenQueryName}={token}")}");
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => client.ConnectAsync(address, CancellationToken.None));

        Assert.Contains(answer, refused.Message);
    }

    [Fact]
    public async Task A_developers_page_counts_only_for_a_service_out_of_a_build()
    {
        Assert.Equal(4200, CapFrameXApiOptions.DevPortOf(Kind(null)));
        Assert.Null(CapFrameXApiOptions.DevPortOf(Kind(new(Core.Platform.InstallationKind.System))));
        Assert.Null(CapFrameXApiOptions.DevPortOf(Kind(null, portable: true)));

        using var client = factory.CreateCaller(origin: "http://localhost:4200");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/health")).StatusCode);

        static Core.Platform.IInstallation Kind(Core.Platform.InstallationManifest? manifest, bool portable = false) =>
            Core.Platform.Installation.Describe(AppContext.BaseDirectory, isPortable: portable, manifest: manifest);
    }
}
