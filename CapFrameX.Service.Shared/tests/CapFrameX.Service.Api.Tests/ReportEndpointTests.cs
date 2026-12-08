using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Service.Contracts.Report;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Data;
using CapFrameX.Service.Data.Models;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using LegacyRun = CapFrameX.Data.Session.Classes.SessionRun;
using LegacySession = CapFrameX.Data.Session.Classes.Session;
using RecordRow = CapFrameX.Service.Data.Models.Session;

namespace CapFrameX.Service.Api.Tests;

/// <summary>A report of several records in one request, and its settings section.</summary>
public sealed class ReportEndpointTests(ReportApiFactory factory) : IClassFixture<ReportApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task One_request_answers_every_record_in_the_order_asked_with_the_row_of_averages()
    {
        var withSensors = await SeedAsync("Doom: The Dark Ages", 16.6, sensors: true, comment: "Native");
        var withoutSensors = await SeedAsync("Cyberpunk 2077", 9.5, sensors: false, comment: "8P + 16E");
        var unknown = Guid.NewGuid();
        using var client = factory.CreateCaller();

        var report = await PostAsync(client, new ReportRequest([withoutSensors, unknown, withSensors]));

        Assert.Equal(40, report.Columns.Count);
        Assert.Equal("game", report.Columns[0].Key);
        Assert.Equal([withoutSensors, unknown, withSensors], report.Rows.Select(row => row.Id));

        var cyberpunk = report.Rows[0];
        Assert.Null(cyberpunk.Error);
        Assert.Equal("Cyberpunk 2077", Text(cyberpunk, "game"));
        Assert.Equal("8P + 16E", Text(cyberpunk, "comment"));
        Assert.Equal(Math.Round(1000 / 9.5, 1), Number(cyberpunk, "average"));
        Assert.Equal(120, Number(cyberpunk, "frames"));
        Assert.Null(Number(cyberpunk, "cpuPower"));
        Assert.Null(Number(cyberpunk, "cpuFpsPerTenWatts"));

        Assert.Contains("is indexed", report.Rows[1].Error);

        var doom = report.Rows[2];
        Assert.Equal(118.4, Number(doom, "cpuPower"));
        Assert.Equal(71, Number(doom, "gpuTemperature"));
        Assert.Equal(Math.Round(1000 / 16.6 / 118.4 * 10, 2), Number(doom, "cpuFpsPerTenWatts"));

        // Averaged over the two rows that could be read; the power only one of them has, not at all.
        Assert.NotNull(report.Average);
        Assert.Equal(Math.Round((Math.Round(1000 / 9.5, 1) + Math.Round(1000 / 16.6, 1)) / 2, 1), ((JsonElement)report.Average!["average"]!).GetDouble());
        Assert.Equal(JsonValueKind.Null, ((JsonElement?)report.Average["cpuPower"])?.ValueKind ?? JsonValueKind.Null);
    }

    [Fact]
    public async Task A_record_named_twice_is_one_row()
    {
        var id = await SeedAsync("Doom: The Dark Ages", 16.6, sensors: false);
        using var client = factory.CreateCaller();

        var report = await PostAsync(client, new ReportRequest([id, id]));

        Assert.Single(report.Rows);
        Assert.Null(report.Average);
    }

    [Fact]
    public async Task No_records_are_a_report_of_columns_alone()
    {
        using var client = factory.CreateCaller();

        var report = await PostAsync(client, new ReportRequest([]));

        Assert.Equal(40, report.Columns.Count);
        Assert.Empty(report.Rows);
        Assert.Null(report.Average);
    }

    [Fact]
    public async Task A_request_without_ids_or_with_too_many_is_refused()
    {
        using var client = factory.CreateCaller();

        var empty = await client.PostAsJsonAsync("/api/report", new { }, Json);
        var many = await client.PostAsJsonAsync("/api/report", new ReportRequest([.. Enumerable.Range(0, 1001).Select(_ => Guid.NewGuid())]), Json);

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, many.StatusCode);
    }

    [Fact]
    public async Task The_report_refuses_a_caller_without_the_token()
    {
        using var client = factory.CreateCaller(token: null);

        var response = await client.PostAsJsonAsync("/api/report", new ReportRequest([]), Json);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_columns_shown_and_their_order_are_a_settings_section_of_their_own()
    {
        using var client = factory.CreateCaller();

        var before = (await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json))!;
        var patched = await client.PatchAsJsonAsync(
            "/api/settings",
            new AppSettingsPatch(Report: new ReportSettingsPatch(Columns: ["p1", "average", "cpuPower"], ShowAverageRow: true)),
            Json);
        var refused = await client.PatchAsJsonAsync(
            "/api/settings",
            new AppSettingsPatch(Report: new ReportSettingsPatch(Columns: ["frameRate"])),
            Json);
        var after = (await client.GetFromJsonAsync<AppSettingsDto>("/api/settings", Json))!;
        var reset = await client.PatchAsJsonAsync(
            "/api/settings",
            new AppSettingsPatch(Report: new ReportSettingsPatch(ResetColumns: true, ShowAverageRow: false)),
            Json);
        var defaults = (await client.GetFromJsonAsync<AppSettingsDto>("/api/settings/defaults", Json))!;

        Assert.Equal(21, before.Report.Columns.Count);
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(["p1", "average", "cpuPower"], after.Report.Columns);
        Assert.True(after.Report.ShowAverageRow);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

        var resetTo = (await reset.Content.ReadFromJsonAsync<AppSettingsDto>(Json))!.Report;
        Assert.Equal(defaults.Report.Columns, resetTo.Columns);
        Assert.Equal(before.Report.Columns, resetTo.Columns);
        Assert.False(resetTo.ShowAverageRow);
    }

    private static async Task<ReportResponse> PostAsync(HttpClient client, ReportRequest request)
    {
        var response = await client.PostAsJsonAsync("/api/report", request, Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<ReportResponse>(Json))!;
    }

    private static string? Text(ReportRowDto row, string key) =>
        row.Values.TryGetValue(key, out var value) && value is JsonElement { ValueKind: JsonValueKind.String } text ? text.GetString() : null;

    private static double? Number(ReportRowDto row, string key) =>
        row.Values.TryGetValue(key, out var value) && value is JsonElement { ValueKind: JsonValueKind.Number } number ? number.GetDouble() : null;

    private async Task<Guid> SeedAsync(string game, double frametime, bool sensors, string? comment = null)
    {
        var path = Path.Combine(factory.Captures, $"{Guid.NewGuid():N}.json");
        var frames = Enumerable.Range(0, 120).Select(_ => frametime).ToArray();
        var elapsed = 0d;
        var session = new LegacySession
        {
            Hash = "0123456789abcdef",
            Info = new SessionInfo { Id = Guid.NewGuid(), GameName = game, Processor = "Core Ultra 9 285K", GPU = "GeForce RTX 5090", Comment = comment },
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
                        GpuActive = [],
                        AnimationError = [],
                    },
                    SensorData2 = sensors ? Sensors() : null,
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
            GameName = game,
            ProcessName = "game.exe",
            Comment = comment,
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

    private static SessionSensorData2 Sensors()
    {
        var sensors = new SessionSensorData2();
        var power = new SessionSensorEntry("CPU Package", "Power");
        var temperature = new SessionSensorEntry("GPU Core", "Temperature");

        foreach (var (time, watts, degrees) in new[] { (0.25, 110.2, 68d), (0.5, 118.4, 71d), (0.75, 126.6, 74d) })
        {
            sensors.MeasureTime.Values.AddLast(time);
            sensors.BetweenMeasureTime.Values.AddLast(0.25);
            power.Values.AddLast(watts);
            temperature.Values.AddLast(degrees);
        }

        sensors.Add("/intelcpu/0/power/0", power);
        sensors.Add("/gpu-nvidia/0/temperature/0", temperature);

        return sensors;
    }
}
