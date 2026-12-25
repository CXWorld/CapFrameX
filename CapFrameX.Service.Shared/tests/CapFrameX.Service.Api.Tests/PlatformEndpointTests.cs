using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Contracts.App;
using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Core.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// What the API says about the platform is what its host told it.
/// </summary>
/// <remarks>
/// The test hosts claim a platform that does not exist. An API that asked the operating system
/// itself - as it did before the platform ports - would answer "windows" or "linux" here,
/// depending on the machine the tests run on.
/// </remarks>
public sealed class PlatformEndpointTests(GuardedApiFactory factory) : IClassFixture<GuardedApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task The_version_names_the_platform_and_architecture_of_the_host()
    {
        using var client = factory.CreateCaller();

        var version = await client.GetFromJsonAsync<AppVersionDto>("/api/app/version", Json);

        Assert.Equal(TestPlatform.PlatformId, version!.Platform);
        Assert.Equal("Test64", version.ProcessArchitecture);
    }

    [Fact]
    public async Task The_capabilities_name_the_platform_of_the_host()
    {
        using var client = factory.CreateCaller();

        var capabilities = await client.GetFromJsonAsync<CapabilitiesResponse>("/api/capabilities", Json);

        Assert.Equal(TestPlatform.PlatformId, capabilities!.Platform);
        Assert.Equal("Test OS 1.0", capabilities.OSDescription);
        Assert.Equal("Test64", capabilities.ProcessArchitecture);
    }

    [Fact]
    public async Task The_API_itself_lists_only_the_bridge_and_leaves_platform_features_to_the_hosts()
    {
        // RTSS and PawnIO were fixed entries here once, each worded by a check of the operating
        // system. This host registers no module, so nothing but the bridge may be listed.
        using var client = factory.CreateCaller();

        var capabilities = await client.GetFromJsonAsync<CapabilitiesResponse>("/api/capabilities", Json);

        Assert.Equal(
            ["bridge.http", "bridge.events.sse"],
            capabilities!.Capabilities.Select(capability => capability.Id));
    }

    [Fact]
    public async Task The_paths_say_where_and_how_the_service_is_installed()
    {
        using var client = factory.CreateCaller();

        var paths = await client.GetFromJsonAsync<AppPathsDto>("/api/app/paths", Json);

        // The test host is a build output: no package declared it.
        Assert.Equal("unmanaged", paths!.Installation);
        Assert.Null(paths.Packaging);
        Assert.Equal(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory)),
            paths.ProgramDirectory);
    }

    [Theory]
    [InlineData(false, true, "IPlatformInfo")]
    [InlineData(true, false, "IInstallation")]
    public async Task A_host_that_forgot_a_platform_port_does_not_start(bool platform, bool installation, string missing)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddCapFrameXApi(new CapFrameXApiOptions
        {
            Token = new SessionToken(GuardedApiFactory.Token),
            Port = CapFrameXApiOptions.DefaultPort,
        });

        if (platform)
        {
            builder.Services.AddSingleton<IPlatformInfo>(new TestPlatform());
        }

        if (installation)
        {
            builder.Services.AddSingleton<IInstallation>(Installation.Describe(AppContext.BaseDirectory));
        }

        await using var app = builder.Build();

        var failure = Assert.Throws<InvalidOperationException>(() => app.MapCapFrameXApi());

        Assert.Contains(missing, failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_host_that_does_not_say_with_whose_rights_files_are_touched_does_not_start(bool registered)
    {
        // On Windows it would do it as an administrator. Registering it is not enough: it has to be in effect.
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddCapFrameXApi(new CapFrameXApiOptions
        {
            Token = new SessionToken(GuardedApiFactory.Token),
            Port = CapFrameXApiOptions.DefaultPort,
        });
        builder.Services.AddSingleton<IPlatformInfo>(new TestPlatform());
        builder.Services.AddSingleton<IInstallation>(Installation.Describe(AppContext.BaseDirectory));

        if (registered)
        {
            builder.Services.AddSingleton<IUserFileAccess>(new OwnFileAccess());
        }

        await using var app = builder.Build();

        var failure = Assert.Throws<InvalidOperationException>(() => app.MapCapFrameXApi());

        Assert.Contains(nameof(IUserFileAccess), failure.Message, StringComparison.Ordinal);
    }
}
