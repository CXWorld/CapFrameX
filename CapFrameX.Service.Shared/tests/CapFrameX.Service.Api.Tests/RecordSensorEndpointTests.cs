using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Data;
using CapFrameX.Service.Data.Models;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using LegacyRun = CapFrameX.Data.Session.Classes.SessionRun;
using LegacySession = CapFrameX.Data.Session.Classes.Session;
using RecordRow = CapFrameX.Service.Data.Models.Session;

namespace CapFrameX.Service.Api.Tests;

/// <summary>The sensor statistics of a recorded capture, read from its file.</summary>
public sealed class RecordSensorEndpointTests(SensorApiFactory factory) : IClassFixture<SensorApiFactory>, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _folder = Directory.CreateTempSubdirectory("cfx-record-sensors-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A temp folder that outlives the run is not a test failure.
        }
    }

    [Fact]
    public async Task The_statistics_of_every_logged_sensor_come_from_the_capture_file()
    {
        var id = await SeedAsync();
        using var client = factory.CreateCaller();

        var response = (await client.GetFromJsonAsync<RecordSensorsResponse>($"/api/records/{id}/sensors", Json))!;

        Assert.Equal(id, response.RecordId);
        Assert.Equal(new[] { "cpu", "gpu" }, response.Devices.Select(device => device.Kind));
        Assert.Equal("Core Ultra 9 285K", response.Devices[0].Name);

        var temperature = response.Devices[1].Sensors.Single();
        Assert.Equal(("GPU Core", "temperature", "°C"), (temperature.Name, temperature.Type, temperature.Unit));
        Assert.Equal((68d, 71d, 74d, 3), (temperature.Minimum!.Value, temperature.Average!.Value, temperature.Maximum!.Value, temperature.Samples));
    }

    [Fact]
    public async Task A_record_nobody_indexed_is_not_found()
    {
        using var client = factory.CreateCaller();

        var response = await client.GetAsync($"/api/records/{Guid.NewGuid()}/sensors");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_statistics_refuse_a_caller_without_the_token()
    {
        using var client = factory.CreateCaller(token: null);

        var response = await client.GetAsync($"/api/records/{Guid.NewGuid()}/sensors");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task<Guid> SeedAsync()
    {
        var sensors = new SessionSensorData2();
        var load = new SessionSensorEntry("CPU Total", "Load");
        var temperature = new SessionSensorEntry("GPU Core", "Temperature");

        foreach (var (time, cpu, gpu) in new[] { (0.25, 30d, 68d), (0.5, 40d, 71d), (0.75, 50d, 74d) })
        {
            sensors.MeasureTime.Values.AddLast(time);
            sensors.BetweenMeasureTime.Values.AddLast(0.25);
            load.Values.AddLast(cpu);
            temperature.Values.AddLast(gpu);
        }

        sensors.Add("/intelcpu/0/load/0", load);
        sensors.Add("/gpu-nvidia/0/temperature/0", temperature);

        var path = Path.Combine(_folder, "capture.json");
        var frames = Enumerable.Range(0, 120).Select(_ => 16.6).ToArray();
        var elapsed = 0d;
        var session = new LegacySession
        {
            Hash = "0123456789abcdef",
            Info = new SessionInfo { Id = Guid.NewGuid(), GameName = "Doom", Processor = "Core Ultra 9 285K", GPU = "GeForce RTX 5090" },
            Runs =
            [
                new LegacyRun
                {
                    PresentMonRuntime = "DXGI",
                    SampleTime = 2,
                    CaptureData = new SessionCaptureData(frames.Length)
                    {
                        MsBetweenPresents = frames,
                        TimeInSeconds = [.. frames.Select(frame => elapsed += frame / 1000)],
                    },
                    SensorData2 = sensors,
                },
            ],
        };

        await File.WriteAllTextAsync(path, JsonConvert.SerializeObject(session));

        var id = Guid.NewGuid();
        var info = new FileInfo(path);

        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>();
        var suite = new Suite { Id = Guid.NewGuid(), Name = "Captures", Type = SuiteType.Miscellaneous, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };

        context.Suites.Add(suite);
        context.Sessions.Add(new RecordRow
        {
            Id = id,
            SuiteId = suite.Id,
            GameName = "Doom",
            ProcessName = "doom.exe",
            CreatedAt = DateTime.UtcNow,
            SourceFilePath = path,
            SourceFileSize = info.Length,
            SourceModifiedUtc = info.LastWriteTimeUtc,
            IndexVersion = 2,
            RunCount = 1,
            FrameCount = frames.Length,
            SparklineJson = "[16.6,16.6]",
        });

        await context.SaveChangesAsync();

        return id;
    }
}
