using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Contracts.Telemetry;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// A capture with sensors through everything a host composes: the capture and the telemetry as
/// their registrations wire them, the record file, the index and the record's sensor statistics.
/// </summary>
public sealed class CaptureSensorEndpointTests : IAsyncLifetime
{
    private const int Game = 4242;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly CountingTelemetrySource _telemetry = new();
    private readonly CaptureApiFactory _factory;

    public CaptureSensorEndpointTests()
    {
        _factory = new CaptureApiFactory { Telemetry = _telemetry };
    }

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => _factory.DisposeAsync();

    private CaptureOrchestrator Capture => _factory.Services.GetRequiredService<CaptureOrchestrator>();

    private async Task PresentAsync(TimeSpan duration)
    {
        var expected = Capture.FramesReceived + (long)(duration.TotalMilliseconds / 10);
        _factory.Source.Present(Game, 10, duration);
        await Until(() => Capture.FramesReceived >= expected);
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "the condition never held");
            await Task.Delay(5);
        }
    }

    [Fact]
    public async Task A_capture_is_a_record_with_the_sensors_that_were_read_during_it()
    {
        using var client = _factory.CreateCaller();

        await client.PatchAsJsonAsync("/api/capture/settings", new CaptureSettingsPatch(CaptureTimeSeconds: 0));

        _factory.Source.Processes.Add(new PresentingProcess(Game, "Game", "DXGI"));
        await client.GetFromJsonAsync<CaptureProcessesDto>("/api/capture/processes", Json);
        await Until(() => Capture.Status.State == CaptureStates.Armed && _factory.Source.IsSubscribed(Game));
        await PresentAsync(TimeSpan.FromSeconds(1));

        // A game that presents is no reason to read a sensor.
        Assert.Equal(0, _telemetry.Reads);
        Assert.False(_factory.Services.GetRequiredService<SensorHub>().IsPolling);

        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync("/api/capture/start", null)).StatusCode);

        // The log starts off the request's thread; the fake clock must not run ahead of its first read.
        var sensorLog = Assert.IsType<CaptureSensorLog>(_factory.Services.GetRequiredService<ICaptureSensorLog>());
        await Until(() => sensorLog.IsRecording);
        Assert.Equal(1, _telemetry.Reads);

        await PresentAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync("/api/capture/stop", null)).StatusCode);

        await PresentAsync(CaptureOrchestrator.GatherLateFrames);
        await Capture.Work;

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<RecordIndex>().ScanAsync();
        }

        var record = Assert.Single((await client.GetFromJsonAsync<RecordsListResponse>("/api/records", Json))!.Records);
        var sensors = (await client.GetFromJsonAsync<RecordSensorsResponse>($"/api/records/{record.Id}/sensors", Json))!;

        // The source offers three sensors and logs one by default; its hardware is named by the
        // sensor, because a capture of 2.0 has no system information to name it.
        var device = Assert.Single(sensors.Devices);
        Assert.Equal(("/gpu/0", "GeForce RTX 5090", "gpu"), (device.Id, device.Name, device.Kind));

        var temperature = Assert.Single(device.Sensors);
        Assert.Equal(("/gpu/0/temperature/0", "GPU Core", "temperature", "°C"), (temperature.Id, temperature.Name, temperature.Type, temperature.Unit));
        Assert.Equal(43, temperature.Average);

        // Two seconds at four reads a second.
        Assert.InRange(temperature.Samples, 7, 9);

        var log = await client.GetFromJsonAsync<List<CaptureLogEntryDto>>("/api/capture/log", Json);
        Assert.DoesNotContain(log!, entry => entry.Level == "warning");
    }
}
