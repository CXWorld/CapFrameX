using CapFrameX.Data.Session.Classes;
using CapFrameX.Service.Application.Aggregation;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Core.Security;
using CapFrameX.Service.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Newtonsoft.Json;
using LegacyRun = CapFrameX.Data.Session.Classes.SessionRun;
using LegacySession = CapFrameX.Data.Session.Classes.Session;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// Hosts the API with the aggregation, as a composition root registers it, over a capture folder of
/// its own and a clock the tests set.
/// </summary>
/// <remarks>
/// A factory of its own rather than a change to <see cref="GuardedApiFactory"/>: the aggregation
/// writes into the capture folder and indexes what it wrote, and the tests read that folder back.
/// The folder watcher is left out, as everywhere in these tests; the index runs when a test or the
/// aggregation asks it to.
/// </remarks>
public sealed class AggregationApiFactory : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cfx-aggregation-api-" + Guid.NewGuid().ToString("N"));

    private WebApplication? _app;

    /// <summary>The clock the new record's name and date come from.</summary>
    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 8, 15, 58, 12, TimeSpan.Zero));

    /// <summary>The hosted services.</summary>
    public IServiceProvider Services => _app!.Services;

    /// <summary>The folder the index watches and the aggregation writes into.</summary>
    public string CaptureDirectory => Path.Combine(_root, "Captures");

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        builder.Services.AddCapFrameXApi(new CapFrameXApiOptions
        {
            Token = new SessionToken(GuardedApiFactory.Token),
            Port = CapFrameXApiOptions.DefaultPort,
        });

        Directory.CreateDirectory(CaptureDirectory);
        builder.Services.AddDbContext<CapFrameXDbContext>(
            options => options.UseSqlite($"Data Source={Path.Combine(_root, CapFrameXDatabaseExtensions.FileName)}"));
        builder.Services.AddCapFrameXAnalysis();
        builder.Services.AddSingleton<IFileTrash>(new RecordingTrash());

        var paths = new Paths(_root);
        builder.Services.AddSingleton<IAppPaths>(paths);
        builder.Services.AddCapFrameXRecordIndex(paths);

        builder.Services.AddSingleton<TimeProvider>(Time);
        builder.Services.AddCapFrameXAggregation();

        builder.Services.AddTestPlatform();


        _app = builder.Build();
        _app.MapCapFrameXApi();

        using (var scope = _app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>().Database.MigrateAsync();
        }

        await _app.StartAsync();
    }

    public HttpClient CreateCaller()
    {
        var client = _app!.GetTestClient();
        client.DefaultRequestHeaders.Host = GuardedApiFactory.OwnHost;
        client.DefaultRequestHeaders.Add(LocalApiGuard.TokenHeaderName, GuardedApiFactory.Token);

        return client;
    }

    /// <summary>Indexes the capture folder, as the watcher would.</summary>
    public async Task<RecordIndexResult> ScanAsync()
    {
        using var scope = _app!.Services.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<RecordIndex>().ScanAsync();
    }

    /// <summary>The identity the index gave the record of a file.</summary>
    /// <param name="path">The file.</param>
    public async Task<Guid> IdOfAsync(string path)
    {
        using var scope = _app!.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>();

        return await context.Sessions.Where(session => session.SourceFilePath == path).Select(session => session.Id).SingleAsync();
    }

    /// <summary>Empties the folder and the index between tests.</summary>
    public async Task ClearAsync()
    {
        foreach (var file in Directory.GetFiles(CaptureDirectory))
        {
            File.Delete(file);
        }

        using var scope = _app!.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>();

        await context.Sessions.ExecuteDeleteAsync();
        await context.Suites.ExecuteDeleteAsync();
    }

    public async Task DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }

        try
        {
            // A pooled connection keeps the database open, and the folder with it.
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A temp folder that outlives the run is not a test failure.
        }
    }

    private sealed class Paths(string root) : IAppPaths
    {
        public string ConfigurationDirectory { get; } = Path.Combine(root, "Configuration");

        public string DataDirectory { get; } = root;

        public string CaptureDirectory { get; } = Path.Combine(root, "Captures");

        public string LogDirectory { get; } = Path.Combine(root, "Logs");

        public string RuntimeDirectory { get; } = Path.Combine(root, "run");

        public bool IsPortable => true;
    }
}

/// <summary>
/// Capture files in 1.x's format whose frame times differ from file to file, so an aggregation over
/// them has a median to compare with and an outlier to find.
/// </summary>
internal static class AggregationCaptures
{
    /// <summary>Writes a capture into the folder.</summary>
    /// <param name="folder">The capture folder.</param>
    /// <param name="name">The file name, without extension.</param>
    /// <param name="seed">Seeds the frame times, and makes the capture's identity.</param>
    /// <param name="frameMs">The frame time the run hovers around.</param>
    /// <param name="spikeEvery">Puts a 25 ms frame at every n-th place, 0 for none.</param>
    /// <param name="runs">How many runs.</param>
    /// <param name="process">The executable it was recorded from.</param>
    /// <param name="game">The game's name.</param>
    /// <param name="processor">The processor the capture says it ran on.</param>
    /// <param name="sensors">Whether the runs carry sensor data, logged every 250 ms.</param>
    public static string Write(
        string folder,
        string name,
        int seed,
        double frameMs,
        int spikeEvery = 0,
        int runs = 1,
        string process = "Cyberpunk2077.exe",
        string game = "Cyberpunk 2077",
        string processor = "Core Ultra 9 285K",
        bool sensors = false)
    {
        var path = Path.Combine(folder, name + ".json");
        var session = new LegacySession
        {
            Hash = $"session-{seed}",
            Info = new SessionInfo
            {
                Id = Guid.NewGuid(),
                GameName = game,
                ProcessName = process,
                Comment = "RT Ultra, DLSS Q",
                Processor = processor,
                GPU = "RTX 5090",
                SystemRam = "32 GB",
                Motherboard = "Z890",
                OS = "Windows 11",
                ApiInfo = "D3D12",
                GPUDriverVersion = "581.15",
                ResizableBar = "Enabled",
                HAGS = "Enabled",
                WinGameMode = "Enabled",
                ResolutionInfo = "3840x2160",
                CreationDate = new DateTime(2026, 12, 8, 15, 0, 0, DateTimeKind.Utc).AddMinutes(seed),
            },
            Runs = [.. Enumerable.Range(0, runs).Select(run => Run(seed * 10 + run, frameMs, spikeEvery, sensors))],
        };

        File.WriteAllText(path, JsonConvert.SerializeObject(session));

        return path;
    }

    private static LegacyRun Run(int seed, double frameMs, int spikeEvery, bool sensors)
    {
        const int frames = 1500;
        var random = new Random(seed);
        var frametimes = new double[frames];
        var times = new double[frames];
        var elapsed = 0d;

        for (var i = 0; i < frames; i++)
        {
            frametimes[i] = spikeEvery > 0 && i % spikeEvery == spikeEvery - 1
                ? 25d
                : Math.Round(frameMs + (random.NextDouble() - 0.5) * 1.6, 3);
            times[i] = elapsed;
            elapsed += frametimes[i] / 1000d;
        }

        var run = new LegacyRun
        {
            Hash = $"run-{seed}",
            PresentMonRuntime = "DXGI",
            SampleTime = (int)Math.Ceiling(elapsed),
            CaptureData = new SessionCaptureData(frames)
            {
                TimeInSeconds = times,
                MsBetweenPresents = frametimes,
                MsBetweenDisplayChange = [.. frametimes],
            },
        };

        if (sensors)
        {
            var data = new SessionSensorData2();
            var gpu = new SessionSensorEntry("GPU Core", "Load");
            data.Add("GPU Core", gpu);

            for (var t = 0.25; t <= elapsed; t += 0.25)
            {
                data.BetweenMeasureTime.Values.AddLast(0.25);
                data.MeasureTime.Values.AddLast(t);
                gpu.Values.AddLast(90 + seed % 7);
            }

            run.SensorData2 = data;
        }

        return run;
    }
}
