using System.Net;
using System.Net.Http.Json;
using System.Text;
using CapFrameX.Service.Contracts.App;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Core.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Api.Tests;

/// <summary>Starting with the system: asked, switched, and refused with a reason. Never a word about what is started.</summary>
public sealed class AutostartEndpointTests
{
    private static async Task<(WebApplication App, HttpClient Client)> Host(IPlatformLifecycle? lifecycle)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddTestPlatform();
        builder.Services.AddCapFrameXApi(new CapFrameXApiOptions { Token = new SessionToken(GuardedApiFactory.Token), Port = CapFrameXApiOptions.DefaultPort });

        if (lifecycle is not null)
        {
            builder.Services.AddSingleton(lifecycle);
        }

        var app = builder.Build();
        app.MapCapFrameXApi();
        await app.StartAsync();

        var client = app.GetTestClient();
        client.DefaultRequestHeaders.Host = GuardedApiFactory.OwnHost;
        client.DefaultRequestHeaders.Add(LocalApiGuard.TokenHeaderName, GuardedApiFactory.Token);

        return (app, client);
    }

    [Fact]
    public async Task It_is_off_until_it_is_switched_on_and_says_what_the_system_has()
    {
        var lifecycle = new Lifecycle();
        var (app, client) = await Host(lifecycle);
        await using var _ = app;

        Assert.Equal(new AutostartDto(false, true, null), await client.GetFromJsonAsync<AutostartDto>("/api/app/autostart"));

        var answer = await client.PutAsJsonAsync("/api/app/autostart", new AutostartRequest(true));

        Assert.Equal(new AutostartDto(true, true, null), await answer.Content.ReadFromJsonAsync<AutostartDto>());

        // Switched off by somebody else, for example in the Task Scheduler.
        lifecycle.StartsWithSystem = false;
        Assert.False((await client.GetFromJsonAsync<AutostartDto>("/api/app/autostart"))!.Enabled);
    }

    [Fact]
    public async Task Where_it_is_not_possible_it_says_why_and_a_change_is_refused_with_the_same_words()
    {
        const string reason = "Only from Program Files.";
        var (app, client) = await Host(new Lifecycle { Reason = reason });
        await using var _ = app;

        Assert.Equal(new AutostartDto(false, false, reason), await client.GetFromJsonAsync<AutostartDto>("/api/app/autostart"));

        var answer = await client.PutAsJsonAsync("/api/app/autostart", new AutostartRequest(true));

        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
        Assert.Contains(reason, await answer.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_program_in_the_request_is_not_even_read()
    {
        var lifecycle = new Lifecycle();
        var (app, client) = await Host(lifecycle);
        await using var _ = app;

        (await client.PutAsync("/api/app/autostart", new StringContent(
            """{"enabled":true,"program":"C:\\Users\\Public\\evil.exe","path":"C:\\Users\\Public\\evil.exe"}""", Encoding.UTF8, "application/json")))
            .EnsureSuccessStatusCode();

        Assert.Equal(["SetAutostart(True)"], lifecycle.Calls);
        Assert.Equal(["Enabled"], typeof(AutostartRequest).GetProperties().Select(property => property.Name));
    }

    [Fact]
    public async Task A_host_without_any_of_it_says_so()
    {
        var (app, client) = await Host(null);
        await using var _ = app;

        var state = await client.GetFromJsonAsync<AutostartDto>("/api/app/autostart");

        Assert.False(state!.Available);
        Assert.NotNull(state.Reason);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync("/api/app/autostart", new AutostartRequest(true))).StatusCode);
    }

    private sealed class Lifecycle : IPlatformLifecycle
    {
        public List<string> Calls { get; } = [];

        public string? Reason { get; init; }

        public PlatformAvailability Autostart => Reason is null ? PlatformAvailability.Available : PlatformAvailability.Unavailable(Reason);

        public bool StartsWithSystem { get; set; }

        public void SetAutostart(bool enabled)
        {
            if (Reason is not null)
            {
                throw new InvalidOperationException(Reason);
            }

            Calls.Add($"SetAutostart({enabled})");
            StartsWithSystem = enabled;
        }

        public PlatformAvailability Window => PlatformAvailability.Unavailable("Not here.");

        public void OpenWindow() => throw new InvalidOperationException(Window.Reason);

        public IDisposable? ShowTrayIcon(TrayMenu menu) => null;
    }
}
