using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Report;
using CapFrameX.Service.Application.Telemetry;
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
/// The API as a host composes it for reports: the analysis, the sensors (without a source, since a
/// report reads recorded sensors only) and the report.
/// </summary>
public sealed class ReportApiFactory : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cfx-report-" + Guid.NewGuid().ToString("N"));

    private WebApplication? _app;

    /// <summary>The hosted services.</summary>
    public IServiceProvider Services => _app!.Services;

    /// <summary>Where the tests write their capture files.</summary>
    public string Captures => Path.Combine(_root, "Captures");

    /// <inheritdoc />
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

        Directory.CreateDirectory(Captures);
        builder.Services.AddDbContext<CapFrameXDbContext>(
            options => options.UseSqlite($"Data Source={Path.Combine(_root, CapFrameXDatabaseExtensions.FileName)}"));
        builder.Services.AddSingleton<IAppPaths>(new Paths(_root));
        builder.Services.AddCapFrameXRecordIndex(new Paths(_root));
        builder.Services.AddCapFrameXAnalysis();
        builder.Services.AddCapFrameXTelemetry();
        builder.Services.AddCapFrameXReport();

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
        catch (Exception exception) when (exception is IOException or DirectoryNotFoundException or UnauthorizedAccessException)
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
