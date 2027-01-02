using System.Threading.Channels;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Application.Power;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Report;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Core.Security;
using CapFrameX.Service.Data;
using CapFrameX.Service.OverlayAuthoring;
using CapFrameX.Service.OverlayEditor;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// Hosts the API with the capture, as a composition root registers it, over a frame source and a
/// clock the tests drive.
/// </summary>
/// <remarks>
/// A factory of its own rather than a change to <see cref="GuardedApiFactory"/>: the capture brings a
/// clock and a frame source no other endpoint test wants.
/// </remarks>
public sealed class CaptureApiFactory : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cfx-capture-api-" + Guid.NewGuid().ToString("N"));

    private WebApplication? _app;

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 8, 16, 10, 0, TimeSpan.Zero));

    public ScriptedFrameSource Source { get; private set; } = null!;

    public IServiceProvider Services => _app!.Services;

    /// <summary>Set before <see cref="InitializeAsync"/> to host a source that cannot run.</summary>
    public string? UnavailableReason { get; init; }

    /// <summary>
    /// Set before <see cref="InitializeAsync"/> to host sensors as well, registered as a host
    /// registers them; without it the capture has no sensor log, as before there was one.
    /// </summary>
    public ITelemetrySource? Telemetry { get; init; }

    /// <summary>Set before <see cref="InitializeAsync"/> to register the overlay, as both hosts do.</summary>
    public bool Overlay { get; init; }

    /// <summary>The design that was active when the service ended the last time.</summary>
    public string? LastOverlay { get; init; }

    /// <summary>The host's overlay; without one the registered overlay is the one that says why there is none.</summary>
    public IOverlayBackend? OverlayBackend { get; init; }

    /// <summary>A power measurement device on the clock of this host; a host without one can speak to none.</summary>
    public Func<FakeTimeProvider, IPowerMeter>? PowerMeter { get; init; }

    /// <summary>What draws previews; a host without it says that it has none.</summary>
    public IOverlayPreviewRenderer? PreviewRenderer { get; init; }

    public async Task InitializeAsync()
    {
        Source = new ScriptedFrameSource(Time, UnavailableReason);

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
        builder.Services.AddCapFrameXAnalysis();

        var paths = new Paths(_root);
        builder.Services.AddSingleton<IAppPaths>(paths);

        if (LastOverlay is not null)
        {
            new OverlaySelection(paths).Write(new SelectedOverlay(LastOverlay));
        }

        builder.Services.AddCapFrameXRecordIndex(paths);
        builder.Services.AddCapFrameXReport();

        // The record routes, for the tests that follow a capture into the library.
        builder.Services.AddSingleton<IFileTrash>(new RecordingTrash());

        builder.Services.AddSingleton<TimeProvider>(Time);
        builder.Services.AddSingleton<IFrameSource>(Source);

        if (Telemetry is not null)
        {
            builder.Services.AddSingleton(Telemetry);
            builder.Services.AddCapFrameXTelemetry();
        }

        if (PowerMeter is not null)
        {
            builder.Services.AddSingleton(PowerMeter(Time));
        }

        builder.Services.AddCapFrameXPower();
        builder.Services.AddCapFrameXCapture();

        if (OverlayBackend is not null)
        {
            builder.Services.AddSingleton(OverlayBackend);
        }

        if (PreviewRenderer is not null)
        {
            builder.Services.AddSingleton(PreviewRenderer);
        }

        if (Overlay)
        {
            builder.Services.AddCapFrameXOverlay();
            builder.Services.AddCapFrameXOverlayEditor();
            builder.Services.AddCapFrameXOverlayAuthoring();
        }

        builder.Services.AddTestPlatform();


        _app = builder.Build();
        _app.MapCapFrameXApi();

        using (var scope = _app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<CapFrameXDbContext>().Database.MigrateAsync();
        }

        await _app.StartAsync();
    }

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

/// <summary>A frame source that presents what a test says, on the test's clock.</summary>
public sealed class ScriptedFrameSource(FakeTimeProvider time, string? unavailableReason) : IFrameSource
{
    private readonly Lock _gate = new();
    private readonly List<(int ProcessId, Channel<FrameSample> Channel)> _subscriptions = [];

    public FrameSourceInfo Info { get; } = new("ScriptedMon", "2.0", FrameMetrics.GpuBusy | FrameMetrics.PcLatency);

    public PlatformAvailability Availability { get; } = unavailableReason is null
        ? PlatformAvailability.Available
        : PlatformAvailability.Unavailable(unavailableReason);

    public List<PresentingProcess> Processes { get; } = [];

    public int ActiveWatches;

    public ValueTask<IAsyncDisposable> WatchAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref ActiveWatches);

        return ValueTask.FromResult<IAsyncDisposable>(new Release(() => Interlocked.Decrement(ref ActiveWatches)));
    }

    public ValueTask<IReadOnlyList<PresentingProcess>> GetPresentingProcessesAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return ValueTask.FromResult<IReadOnlyList<PresentingProcess>>([.. Processes]);
        }
    }

    public ValueTask<IFrameSubscription> SubscribeAsync(int processId, CancellationToken cancellationToken = default)
    {
        var channel = Channel.CreateUnbounded<FrameSample>();

        lock (_gate)
        {
            _subscriptions.Add((processId, channel));
        }

        return ValueTask.FromResult<IFrameSubscription>(new Subscription(processId, channel));
    }

    public bool IsSubscribed(int processId)
    {
        lock (_gate)
        {
            return _subscriptions.Any(s => s.ProcessId == processId && !s.Channel.Reader.Completion.IsCompleted);
        }
    }

    /// <summary>Presents at a steady rate for a while, moving the clock along.</summary>
    public void Present(int processId, double frameMs, TimeSpan duration)
    {
        var count = (int)Math.Round(duration.TotalMilliseconds / frameMs);

        for (var i = 0; i < count; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(frameMs));
            var frame = new FrameSample
            {
                ProcessId = processId,
                TimeInSeconds = time.GetTimestamp() / (double)time.TimestampFrequency,
                MsBetweenPresents = frameMs,
                MsGpuBusy = frameMs / 2,
            };

            lock (_gate)
            {
                foreach (var (pid, channel) in _subscriptions)
                {
                    if (pid == processId)
                    {
                        channel.Writer.TryWrite(frame);
                    }
                }
            }
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private sealed class Subscription(int processId, Channel<FrameSample> channel) : IFrameSubscription
    {
        public int ProcessId { get; } = processId;

        public IAsyncEnumerable<FrameSample> Frames => channel.Reader.ReadAllAsync();

        public ValueTask DisposeAsync()
        {
            channel.Writer.TryComplete();

            return ValueTask.CompletedTask;
        }
    }

    private sealed class Release(Action action) : IAsyncDisposable
    {
        private Action? _action = action;

        public ValueTask DisposeAsync()
        {
            Interlocked.Exchange(ref _action, null)?.Invoke();

            return ValueTask.CompletedTask;
        }
    }
}
