using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Contracts.App;
using CapFrameX.Service.Contracts.Settings;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// What the settings pages read besides the settings: the defaults "Reset this page" goes back to,
/// and the folders the About page names.
/// </summary>
public sealed class SettingsPagesEndpointTests(GuardedApiFactory factory)
    : IClassFixture<GuardedApiFactory>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        using var client = factory.CreateCaller();

        await client.PatchAsJsonAsync(
            "/api/settings",
            new AppSettingsPatch(
                Analysis: new AnalysisSettingsPatch(StutteringFactor: 2.5),
                Appearance: new AppearanceSettingsPatch("system"),
                Window: new WindowSettingsPatch(AppModes.Full)),
            Json);
    }

    [Fact]
    public async Task The_defaults_are_what_a_fresh_installation_has_whatever_was_changed()
    {
        using var client = factory.CreateCaller();

        await client.PatchAsJsonAsync(
            "/api/settings",
            new AppSettingsPatch(
                Analysis: new AnalysisSettingsPatch(StutteringFactor: 4),
                Appearance: new AppearanceSettingsPatch("dark"),
                Window: new WindowSettingsPatch(AppModes.Capture)),
            Json);

        var defaults = await client.GetFromJsonAsync<AppSettingsDto>("/api/settings/defaults", Json);
        var current = await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json);

        Assert.Equal(2.5, defaults!.Analysis.StutteringFactor);
        Assert.Equal("system", defaults.Appearance.Theme);
        Assert.True(defaults.Appearance.AdaptToDesktop);
        Assert.Equal(AppModes.Full, defaults.Window.Mode);
        Assert.NotEmpty(defaults.Analysis.Metrics);

        // Asking for them changes nothing.
        Assert.Equal(4, current!.Analysis.StutteringFactor);
        Assert.Equal(AppModes.Capture, current.Window.Mode);
    }

    [Fact]
    public async Task The_service_names_its_folders()
    {
        using var client = factory.CreateCaller();

        var paths = await client.GetFromJsonAsync<AppPathsDto>("/api/app/paths", Json);

        Assert.EndsWith("Configuration", paths!.ConfigurationDirectory);
        Assert.False(string.IsNullOrWhiteSpace(paths.DataDirectory));
        Assert.False(string.IsNullOrWhiteSpace(paths.LogDirectory));
    }

    [Fact]
    public async Task Neither_answers_without_the_token()
    {
        using var client = factory.CreateCaller(token: null);

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await client.GetAsync("/api/app/paths")).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await client.GetAsync("/api/settings/defaults")).StatusCode);
    }
}
