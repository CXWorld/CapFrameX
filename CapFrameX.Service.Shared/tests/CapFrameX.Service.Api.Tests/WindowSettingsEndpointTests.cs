using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// The app mode through <c>/api/settings</c>: what the frontend saves on a switch and reads at the
/// next start.
/// </summary>
public sealed class WindowSettingsEndpointTests(GuardedApiFactory factory)
    : IClassFixture<GuardedApiFactory>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task InitializeAsync() => SwitchAsync(AppModes.Full);

    public Task DisposeAsync() => SwitchAsync(AppModes.Full);

    [Fact]
    public async Task The_settings_name_the_full_window_until_the_user_switches()
    {
        using var client = factory.CreateCaller();

        var settings = await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json);

        Assert.Equal(AppModes.Full, settings!.Window.Mode);
        Assert.True(settings.Window.RememberPlacement);
    }

    [Fact]
    public async Task A_switch_is_kept_and_comes_back_at_the_next_read()
    {
        var response = await SwitchAsync(AppModes.Capture);
        var answered = await response.Content.ReadFromJsonAsync<AppSettingsDto>(Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AppModes.Capture, answered!.Window.Mode);

        using var client = factory.CreateCaller();
        var read = await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json);

        Assert.Equal(AppModes.Capture, read!.Window.Mode);
        Assert.Equal(AppModes.Capture, factory.Services.GetRequiredService<SettingsStore>().Current.Window.Mode);
    }

    [Fact]
    public async Task A_mode_nobody_built_is_refused()
    {
        var response = await SwitchAsync("kiosk");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var client = factory.CreateCaller();
        var read = await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json);

        Assert.Equal(AppModes.Full, read!.Window.Mode);
    }

    private async Task<HttpResponseMessage> SwitchAsync(string mode)
    {
        using var client = factory.CreateCaller();

        return await client.PatchAsJsonAsync(
            "/api/settings",
            new AppSettingsPatch(Window: new WindowSettingsPatch(mode)),
            Json);
    }
}
