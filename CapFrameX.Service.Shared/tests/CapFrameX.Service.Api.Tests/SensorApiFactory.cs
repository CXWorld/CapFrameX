using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Core.Security;
using CapFrameX.Service.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// The API as a host composes it, with sensors from a fake source instead of hardware.
/// </summary>
/// <remarks>
/// A factory of its own rather than <see cref="GuardedApiFactory"/>: the sensor endpoints need a
/// telemetry source, and the others are better off without one.
/// </remarks>
public class SensorApiFactory : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cfx-sensors-" + Guid.NewGuid().ToString("N"));

    private WebApplication? _app;

    /// <summary>The source the hub reads.</summary>
    public CountingTelemetrySource Source { get; } = new();

    /// <summary>The hosted services.</summary>
    public IServiceProvider Services => _app!.Services;

    /// <summary>What the source says about itself.</summary>
    protected virtual PlatformAvailability Availability => PlatformAvailability.Available;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        Source.Availability = Availability;

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        builder.Services.AddCapFrameXApi(new CapFrameXApiOptions
        {
            Token = new SessionToken(GuardedApiFactory.Token),
            Port = CapFrameXApiOptions.DefaultPort,
        });

        Directory.CreateDirectory(_root);
        builder.Services.AddDbContext<CapFrameXDbContext>(
            options => options.UseSqlite($"Data Source={Path.Combine(_root, CapFrameXDatabaseExtensions.FileName)}"));
        builder.Services.AddSingleton<IAppPaths>(new Paths(_root));
        builder.Services.AddCapFrameXRecordIndex(new Paths(_root));
        builder.Services.AddCapFrameXAnalysis();
        builder.Services.AddSingleton<ITelemetrySource>(Source);
        builder.Services.AddCapFrameXTelemetry();

        builder.Services.AddTestPlatform();


        _app = builder.Build();
        _app.MapCapFrameXApi();

        using (var scope = _app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>().Database.MigrateAsync();
        }

        await _app.StartAsync();
    }

    /// <summary>A client whose requests look like they come from the frontend.</summary>
    /// <param name="token">Token to present, or <c>null</c> to present none.</param>
    public HttpClient CreateCaller(string? token = GuardedApiFactory.Token)
    {
        var client = _app!.GetTestClient();
        client.DefaultRequestHeaders.Host = GuardedApiFactory.OwnHost;

        if (token is not null)
        {
            client.DefaultRequestHeaders.Add(LocalApiGuard.TokenHeaderName, token);
        }

        return client;
    }

    /// <inheritdoc />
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
        catch (Exception exception) when (exception is IOException or DirectoryNotFoundException)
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

/// <summary>The same host on a machine where sensors cannot be read.</summary>
public sealed class UnavailableSensorApiFactory : SensorApiFactory
{
    /// <summary>What the source says.</summary>
    public const string Reason = "PawnIO is not installed.";

    /// <inheritdoc />
    protected override PlatformAvailability Availability => PlatformAvailability.Unavailable(Reason);
}

/// <summary>Three sensors of two pieces of hardware, and a count of every read.</summary>
public sealed class CountingTelemetrySource : ITelemetrySource
{
    private int _reads;

    /// <summary>The sensors it offers.</summary>
    public static readonly SensorDescriptor[] Sensors =
    [
        new("/gpu/0/temperature/0", "GPU Core", "GeForce RTX 5090", "°C", "gpu.temp")
        {
            HardwareId = "/gpu/0", HardwareKind = SensorHardwareKinds.Gpu, Type = "temperature", LoggedByDefault = true,
        },
        new("/gpu/0/fan/0", "GPU Fan", "GeForce RTX 5090", "RPM")
        {
            HardwareId = "/gpu/0", HardwareKind = SensorHardwareKinds.Gpu, Type = "fan",
        },
        new("/cpu/0/load/2", "Core #1 P Thread #1", "Core Ultra 9 285K", "%")
        {
            HardwareId = "/cpu/0", HardwareKind = SensorHardwareKinds.Cpu, Type = "load", Topology = new CpuTopology("P", 1, 1),
        },
    ];

    /// <summary>How many reads it answered.</summary>
    public int Reads => Volatile.Read(ref _reads);

    /// <inheritdoc />
    public PlatformAvailability Availability { get; set; } = PlatformAvailability.Available;

    /// <inheritdoc />
    public PlatformAvailability LowLevelAvailability => Availability;

    /// <inheritdoc />
    public string? Description => "Test source";

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SensorDescriptor>> GetSensorsAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<SensorDescriptor>>(Sensors);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SensorSample>> ReadAsync(
        IReadOnlyCollection<string> sensorIds,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _reads);
        var now = DateTimeOffset.UtcNow;

        return ValueTask.FromResult<IReadOnlyList<SensorSample>>([.. sensorIds.Select(id => new SensorSample(id, 42.5, now))]);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
