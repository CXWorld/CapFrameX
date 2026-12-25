using System.Net;
using System.Net.Http.Json;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Contracts.Updates;
using Microsoft.AspNetCore.Mvc;

namespace CapFrameX.Service.Api.Tests;

/// <summary>The routes of the updates, on a host that was built and not installed: what is behind them is tried in <c>AppUpdatesTests</c>.</summary>
public sealed class UpdatesEndpointTests(GuardedApiFactory factory) : IClassFixture<GuardedApiFactory>
{
    [Fact]
    public async Task Where_CapFrameX_does_not_update_itself_it_says_who_does()
    {
        var now = await factory.CreateCaller().GetFromJsonAsync<UpdatesDto>("/api/updates");

        Assert.Equal((UpdateStates.Unavailable, "This CapFrameX was built and not installed."), (now!.State, now.Detail));
        Assert.NotEmpty(now.Installed);
    }

    [Theory]
    [InlineData("check", null)]
    [InlineData("download", "2.1.0.0")]
    [InlineData("install", "2.1.0.0")]
    public async Task What_it_cannot_do_is_refused_with_the_reason(string what, string? version)
    {
        var answer = await factory.CreateCaller().PostAsync("/api/updates/" + what, version is null ? null : JsonContent.Create(new UpdateRequest(version)));

        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
        Assert.Equal("This CapFrameX was built and not installed.", (await answer.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
    }

    [Fact]
    public async Task A_download_that_is_not_there_can_be_stopped() =>
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateCaller().DeleteAsync("/api/updates/download")).StatusCode);

    [Fact]
    public async Task Whether_it_looks_by_itself_is_a_setting()
    {
        var client = factory.CreateCaller();
        Assert.Equal(new UpdateSettingsDto(true, false), (await client.GetFromJsonAsync<AppSettingsDto>("/api/settings/defaults"))!.Updates);

        var answer = await client.PatchAsJsonAsync("/api/settings", new AppSettingsPatch(Updates: new UpdateSettingsPatch(Automatic: false)));
        Assert.Equal(new UpdateSettingsDto(false, false), (await answer.Content.ReadFromJsonAsync<AppSettingsDto>())!.Updates);

        answer = await client.PatchAsJsonAsync("/api/settings", new AppSettingsPatch(Updates: new UpdateSettingsPatch(Betas: true)));
        Assert.Equal(new UpdateSettingsDto(false, true), (await answer.Content.ReadFromJsonAsync<AppSettingsDto>())!.Updates);
        Assert.Equal(new UpdateSettingsDto(false, true), (await client.GetFromJsonAsync<AppSettingsDto>("/api/settings"))!.Updates);
    }
}
