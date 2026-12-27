using System.Net;
using System.Net.Http.Json;
using CapFrameX.Service.Application.Crashes;
using CapFrameX.Service.Contracts.Crashes;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Tests;

/// <summary>The routes of the crash report. That it is sent, and what of it, is tried in <c>CrashReportsTests</c>: from here it would go to the real server.</summary>
public sealed class CrashReportEndpointTests(GuardedApiFactory factory) : IClassFixture<GuardedApiFactory>
{
    [Fact]
    public async Task It_is_shown_and_thrown_away()
    {
        var client = factory.CreateCaller();
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync("/api/crash-report")).StatusCode);

        CrashReports.Keep(factory.Services.GetRequiredService<IAppPaths>(), factory.Services.GetRequiredService<IPlatformInfo>(), "error", "log");
        var report = (await client.GetFromJsonAsync<CrashReportDto>("/api/crash-report"))!;
        Assert.Equal(("error", "log"), (report.Error, report.Log));

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"/api/crash-report/{Guid.NewGuid()}/send", new SendCrashReportRequest())).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/crash-report/{report.ReportId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync("/api/crash-report")).StatusCode);
    }
}
