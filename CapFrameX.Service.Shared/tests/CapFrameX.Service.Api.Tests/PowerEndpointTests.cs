using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Contracts.Power;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Contracts.Report;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Shared.Tests.Power;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Tests;

/// <summary>A power measurement device through everything a host composes: its routes, a capture, the record and what is made of it.</summary>
public sealed class PowerEndpointTests : IAsyncLifetime
{
    private const int Game = 4242;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly CaptureApiFactory _factory;
    private PlayedMeter? _meter;

    public PowerEndpointTests() => _factory = new CaptureApiFactory { Overlay = true, Telemetry = new CountingTelemetrySource(), PowerMeter = time => _meter = new PlayedMeter(time) };

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task It_is_started_and_stopped_and_says_why_it_was_not()
    {
        using var client = _factory.CreateCaller();
        var capabilities = await client.GetFromJsonAsync<CapabilitiesResponse>("/api/capabilities", Json);
        Assert.Equal(CapabilityStates.Available, Assert.Single(capabilities!.Capabilities, capability => capability.Id == CapabilityIds.Pmd).State);

        var status = (await client.GetFromJsonAsync<PowerStatusDto>("/api/power", Json))!;
        Assert.Equal(PowerStates.Off, status.State);
        var meter = Assert.Single(status.Meters);
        Assert.Equal(("played", true, 10), (meter.Id, meter.NeedsPort, meter.DefaultSampleMs));
        Assert.Equal(["COM3", "COM7"], meter.Ports);

        var refused = await client.PostAsJsonAsync("/api/power/start", new StartPowerRequest("played", "COM9"));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("There is no serial port COM9.", await refused.Content.ReadAsStringAsync());

        var started = await client.PostAsJsonAsync("/api/power/start", new StartPowerRequest("played", "COM7"));
        Assert.Equal(PowerStates.Measuring, (await started.Content.ReadFromJsonAsync<PowerStatusDto>(Json))!.State);
        _meter!.Measure(TimeSpan.FromSeconds(1), _ => (300, 120));
        Assert.Equal(300, (await client.GetFromJsonAsync<PowerReadingsDto>("/api/power/readings?seconds=30", Json))!.GpuStatistics.Now);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/power/readings?seconds=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/power/readings?seconds=100000")).StatusCode);

        // The overlay can show it, by 1.x's names.
        var sources = (await client.GetFromJsonAsync<OverlaySourcesResponse>("/api/overlay/sources", Json))!.Sources;
        Assert.All(["pmdGpuPower", "pmdCpuPower", "pmdSystemPower"], key => Assert.True(sources.Single(source => source.Key == key).Available));

        var stopped = await client.PostAsync("/api/power/stop", null);
        Assert.Equal(PowerStates.Off, (await stopped.Content.ReadFromJsonAsync<PowerStatusDto>(Json))!.State);
    }

    [Fact]
    public async Task A_capture_takes_in_what_is_measured_and_the_record_shows_it()
    {
        using var client = _factory.CreateCaller();
        var capture = _factory.Services.GetRequiredService<CaptureOrchestrator>();
        await client.PatchAsJsonAsync("/api/capture/settings", new CaptureSettingsPatch(CaptureTimeSeconds: 0));
        await client.PostAsJsonAsync("/api/power/start", new StartPowerRequest("played", "COM7"));

        _factory.Source.Processes.Add(new PresentingProcess(Game, "Game", "DXGI"));
        await client.GetFromJsonAsync<CaptureProcessesDto>("/api/capture/processes", Json);
        await Until(() => capture.Status.State == CaptureStates.Armed && _factory.Source.IsSubscribed(Game));

        // The source moves the clock with its frames; the device measures along with it.
        async Task PresentAsync(TimeSpan duration, float gpu)
        {
            var expected = capture.FramesReceived + (long)(duration.TotalMilliseconds / 10);
            var from = _meter!.Seconds;
            _factory.Source.Present(Game, 10, duration);
            await Until(() => capture.FramesReceived >= expected);
            _meter.MeasureFrom(from, duration, _ => (gpu, 120));
        }

        await PresentAsync(TimeSpan.FromSeconds(1), 50);
        await client.PostAsync("/api/capture/start", null);

        // The sensors are begun off the request's thread; the fake clock must not run ahead of their first read.
        var sensorLog = Assert.IsType<CaptureSensorLog>(_factory.Services.GetRequiredService<ICaptureSensorLog>());
        await Until(() => sensorLog.IsRecording);
        await PresentAsync(TimeSpan.FromSeconds(2), 300);
        await client.PostAsync("/api/capture/stop", null);
        await PresentAsync(CaptureOrchestrator.GatherLateFrames, 50);
        await capture.Work;

        var record = Assert.Single((await client.GetFromJsonAsync<RecordsListResponse>("/api/records", Json))!.Records);
        var device = Assert.Single((await client.GetFromJsonAsync<RecordSensorsResponse>($"/api/records/{record.Id}/sensors", Json))!.Devices, device => device.Id == "/pmd");
        Assert.Equal("Power measurement device", device.Name);
        Assert.Equal(["GPU power, measured", "CPU power, measured", "System power, measured"], device.Sensors.Select(sensor => sensor.Name));

        // The two seconds of the capture and nothing around them, at a reading every ten milliseconds.
        Assert.InRange(device.Sensors[0].Average!.Value, 297, 300);
        Assert.InRange(device.Sensors[0].Samples, 195, 205);

        var curves = (await client.GetFromJsonAsync<RecordPowerResponse>($"/api/records/{record.Id}/power", Json))!.Curves;
        Assert.Equal(["gpu", "cpu", "system"], curves.Select(curve => curve.Key));
        Assert.All(curves, curve => Assert.True(curve.Measured));
        Assert.InRange(curves[0].Times[^1], 1.9, 2.05);

        // And the report has its power from it.
        var report = (await (await client.PostAsJsonAsync("/api/report", new ReportRequest([record.Id], UsePmdValues: true))).Content.ReadFromJsonAsync<ReportResponse>(Json))!;
        Assert.Equal(120, ((JsonElement)Assert.Single(report.Rows).Values["cpuPower"]!).GetDouble());
        Assert.Equal([], (await client.GetFromJsonAsync<List<CaptureLogEntryDto>>("/api/capture/log", Json))!.Where(entry => entry.Level == "warning").Select(entry => entry.Text));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/records/{Guid.NewGuid()}/power")).StatusCode);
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
}
