using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Security;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// The sensor endpoints: the catalogue, the selection, and live values on demand through the event
/// stream.
/// </summary>
public sealed class SensorEndpointTests(SensorApiFactory factory) : IClassFixture<SensorApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData("GET", "/api/sensors")]
    [InlineData("PATCH", "/api/sensors")]
    [InlineData("POST", "/api/sensors/refresh")]
    [InlineData("POST", "/api/sensors/leases")]
    [InlineData("PUT", "/api/sensors/leases/any")]
    [InlineData("DELETE", "/api/sensors/leases/any")]
    [InlineData("GET", "/api/sensors/history")]
    public async Task Every_sensor_endpoint_refuses_a_caller_without_the_token(string method, string path)
    {
        using var client = factory.CreateCaller(token: null);
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method is "GET" or "DELETE" ? null : JsonContent.Create(new { }),
        };

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_catalogue_lists_the_hardware_with_its_sensors_and_what_is_logged()
    {
        using var client = factory.CreateCaller();

        var catalog = (await client.GetFromJsonAsync<SensorsResponse>("/api/sensors", Json))!;

        Assert.Equal("available", catalog.Telemetry.State);
        Assert.Equal("Test source", catalog.Source);
        Assert.Equal(new[] { "/cpu/0", "/gpu/0" }, catalog.Devices.Select(device => device.Id));
        Assert.Equal(new[] { "cpu", "gpu" }, catalog.Devices.Select(device => device.Kind));

        var thread = catalog.Devices[0].Sensors.Single();
        Assert.Equal(("P", 1, (int?)1), (thread.CoreType, thread.Core, thread.Thread));

        var temperature = catalog.Devices[1].Sensors[0];
        Assert.True(temperature.Logged);
        Assert.Equal("gpu.temp", temperature.MetricKey);
        Assert.Equal("°C", temperature.Unit);
    }

    [Fact]
    public async Task The_selection_and_the_polling_interval_change_through_the_sensors_and_land_in_the_settings()
    {
        using var client = factory.CreateCaller();

        try
        {
            var response = await client.PatchAsJsonAsync(
                "/api/sensors",
                new SensorSettingsPatch(500, new Dictionary<string, bool> { ["/gpu/0/fan/0"] = true }),
                Json);

            response.EnsureSuccessStatusCode();
            var catalog = (await response.Content.ReadFromJsonAsync<SensorsResponse>(Json))!;
            var settings = (await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json))!;

            Assert.Equal(500, catalog.PollingIntervalMs);
            Assert.True(catalog.Devices[1].Sensors.Single(sensor => sensor.Id == "/gpu/0/fan/0").Logged);
            Assert.Equal(500, settings.Sensors.PollingIntervalMs);
            Assert.True(settings.Sensors.Logged["/gpu/0/fan/0"]);
        }
        finally
        {
            await client.PatchAsJsonAsync("/api/sensors", new SensorSettingsPatch(250, ResetLogged: true), Json);
        }
    }

    [Fact]
    public async Task A_polling_interval_out_of_range_is_a_problem_and_changes_nothing()
    {
        using var client = factory.CreateCaller();

        var response = await client.PatchAsJsonAsync("/api/sensors", new SensorSettingsPatch(5), Json);
        var catalog = (await client.GetFromJsonAsync<SensorsResponse>("/api/sensors", Json))!;

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("pollingIntervalMs", await response.Content.ReadAsStringAsync());
        Assert.Equal(250, catalog.PollingIntervalMs);
    }

    [Fact]
    public async Task A_lease_puts_snapshots_on_the_event_stream_and_its_release_ends_it()
    {
        using var events = factory.CreateCaller(token: null);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var stream = await events.SendAsync(
            new HttpRequestMessage(HttpMethod.Get, $"/api/events?{LocalApiGuard.TokenQueryName}={GuardedApiFactory.Token}"),
            HttpCompletionOption.ResponseHeadersRead,
            cancellation.Token);
        using var reader = new StreamReader(await stream.Content.ReadAsStreamAsync(cancellation.Token));

        // The stream opens with its retry line; from then on it is subscribed.
        Assert.StartsWith("retry:", await reader.ReadLineAsync(cancellation.Token));

        using var client = factory.CreateCaller();
        var response = await client.PostAsJsonAsync("/api/sensors/leases", new SensorLeaseRequest(WindowSeconds: 30), Json);
        response.EnsureSuccessStatusCode();
        var lease = (await response.Content.ReadFromJsonAsync<SensorLeaseDto>(Json))!;

        Assert.Equal(3, lease.SensorCount);
        Assert.Equal(30, lease.WindowSeconds);
        Assert.Equal((int)SensorHub.LeaseLifetime.TotalMilliseconds, lease.ExpiresInMs);

        // The real service names the event, as an EventSource listener needs it.
        string? line;
        while ((line = await reader.ReadLineAsync(cancellation.Token)) != "event: sensors.snapshot")
        {
            Assert.NotNull(line);
        }

        var data = (await reader.ReadLineAsync(cancellation.Token))!;
        using var envelope = JsonDocument.Parse(data["data: ".Length..]);
        var snapshot = envelope.RootElement.GetProperty("payload").Deserialize<SensorSnapshotDto>(Json)!;

        Assert.Equal(3, snapshot.Values.Count);
        Assert.All(snapshot.Values, value => Assert.Equal(42.5, value.Value));
        Assert.Equal(30, Assert.Single(snapshot.Windows).Seconds);

        var history = (await client.GetFromJsonAsync<SensorHistoryDto>("/api/sensors/history?seconds=30&ids=/gpu/0/fan/0", Json))!;
        Assert.NotEmpty(history.Times);
        Assert.Equal("/gpu/0/fan/0", Assert.Single(history.Series).Id);

        var renewed = await client.PutAsJsonAsync($"/api/sensors/leases/{lease.Id}", new SensorLeaseRequest(WindowSeconds: 600), Json);
        Assert.Equal(600, (await renewed.Content.ReadFromJsonAsync<SensorLeaseDto>(Json))!.WindowSeconds);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/sensors/leases/{lease.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/sensors/leases/{lease.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"/api/sensors/leases/{lease.Id}", new SensorLeaseRequest(), Json)).StatusCode);
    }

    [Fact]
    public async Task A_window_out_of_range_is_the_callers_mistake()
    {
        using var client = factory.CreateCaller();

        var response = await client.PostAsJsonAsync("/api/sensors/leases", new SensorLeaseRequest(WindowSeconds: 0), Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_capabilities_say_what_the_source_says_about_itself()
    {
        using var client = factory.CreateCaller();

        var response = (await client.GetFromJsonAsync<CapabilitiesResponse>("/api/capabilities", Json))!;

        Assert.Equal("available", response.Capabilities.Single(capability => capability.Id == CapabilityIds.Telemetry).State);
        Assert.Equal("available", response.Capabilities.Single(capability => capability.Id == CapabilityIds.TelemetryLowLevel).State);
    }

    [Fact]
    public void The_hub_is_one_for_the_whole_service()
    {
        Assert.Same(factory.Services.GetRequiredService<SensorHub>(), factory.Services.GetRequiredService<SensorHub>());
    }
}

/// <summary>The sensor endpoints where nothing can be read.</summary>
public sealed class UnavailableSensorEndpointTests(UnavailableSensorApiFactory factory) : IClassFixture<UnavailableSensorApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task The_catalogue_and_the_capabilities_carry_the_reason()
    {
        using var client = factory.CreateCaller();

        var catalog = (await client.GetFromJsonAsync<SensorsResponse>("/api/sensors", Json))!;
        var capabilities = (await client.GetFromJsonAsync<CapabilitiesResponse>("/api/capabilities", Json))!;
        var telemetry = capabilities.Capabilities.Single(capability => capability.Id == CapabilityIds.Telemetry);

        Assert.Equal(new SensorAccessDto("unavailable", UnavailableSensorApiFactory.Reason), catalog.Telemetry);
        Assert.Empty(catalog.Devices);
        Assert.Equal(("unavailable", UnavailableSensorApiFactory.Reason), (telemetry.State, telemetry.Reason));
    }

    [Fact]
    public async Task No_lease_is_taken_and_nothing_is_read()
    {
        using var client = factory.CreateCaller();

        var response = await client.PostAsJsonAsync("/api/sensors/leases", new SensorLeaseRequest(), Json);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(UnavailableSensorApiFactory.Reason, await response.Content.ReadAsStringAsync());
        Assert.Equal(0, factory.Source.Reads);
    }
}
