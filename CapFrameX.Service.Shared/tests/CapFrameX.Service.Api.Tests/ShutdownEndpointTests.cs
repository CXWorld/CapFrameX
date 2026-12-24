using System.Net;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// Stopping the service is what releases PresentMon, the overlay and the session token in order;
/// a killed process leaves all three behind.
/// </summary>
public sealed class ShutdownEndpointTests(GuardedApiFactory factory) : IClassFixture<GuardedApiFactory>
{
    [Fact]
    public async Task Shutdown_is_refused_without_a_token()
    {
        // Stopping an elevated service is exactly the kind of thing the guard exists for.
        using var client = factory.CreateCaller(token: null);

        var response = await client.PostAsync("/api/app/shutdown", content: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(File.Exists(ExitFile(factory)));
    }

    [Fact]
    public async Task Shutdown_says_that_it_was_the_user_so_the_window_goes_too()
    {
        // One of its own: the others go on.
        var ending = new GuardedApiFactory();
        await ending.InitializeAsync();

        try
        {
            using var client = ending.CreateCaller();
            var file = ExitFile(ending);

            var response = await client.PostAsync("/api/app/shutdown", content: null);

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            Assert.True(File.Exists(file));
        }
        finally
        {
            await ending.DisposeAsync();
        }
    }

    private static string ExitFile(GuardedApiFactory factory) =>
        Path.Combine(factory.Services.GetRequiredService<IAppPaths>().RuntimeDirectory, ServiceExitFile.FileName);

    [Fact]
    public async Task Shutdown_is_not_reachable_by_a_get()
    {
        using var client = factory.CreateCaller();

        var response = await client.GetAsync("/api/app/shutdown");

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }
}
