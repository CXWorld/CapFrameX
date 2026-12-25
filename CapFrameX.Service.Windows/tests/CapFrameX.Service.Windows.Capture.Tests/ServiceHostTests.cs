using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using CapFrameX.Service.Api;
using CapFrameX.Service.Api.Hosting;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Capture.FrameSource;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Core.Security;
using CapFrameX.Service.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Capture.Tests;

/// <summary>
/// The service on a real web server, with its capture, a hotkey and the frontend's two open connections, on the stand-in for
/// PresentMon: what <c>Program.cs</c> puts together, without what needs administrator rights - sensors, overlay, PresentMon.
/// </summary>
[SupportedOSPlatform("windows")]
[Collection(StandInTests.Collection)]
public sealed class ServiceHostTests : IAsyncLifetime
{
    private const string Token = "TestTokenTestTokenTestTokenTestTokenTestTok";

    private readonly StandIn _installation = new();
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("CfxServiceHost_");
    private readonly Hotkeys _hotkeys = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private int _port;

    public async Task InitializeAsync()
    {
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            _port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }

        var paths = new Paths(_root.FullName);
        var builder = WebApplication.CreateBuilder();

        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.ListenLocalhost(_port));
        builder.Services.AddSingleton<IPlatformInfo>(new Platform());
        builder.Services.AddSingleton<IInstallation>(Installation.Describe(AppContext.BaseDirectory));
        builder.Services.AddSingleton(UserFiles.Access);
        builder.Services.AddSingleton<IAppPaths>(paths);
        builder.Services.AddCapFrameXDatabase(paths);
        builder.Services.AddCapFrameXRecordIndex(paths);
        builder.Services.AddCapFrameXRecordWatcher();
        builder.Services.AddCapFrameXAnalysis();
        builder.Services.AddSingleton<IPresentMonLauncher>(provider => new PresentMonLauncher(
            provider.GetRequiredService<ILogger<PresentMonLauncher>>(), _installation.SessionName, _installation.Folder));
        builder.Services.AddSingleton<IProcessInspector, Win32ProcessInspector>();
        builder.Services.AddSingleton<IFrameSource, PresentMonFrameSource>();
        builder.Services.AddSingleton<IHotkeyBackend>(_hotkeys);
        builder.Services.AddCapFrameXCapture();
        builder.Services.AddCapFrameXApi(new CapFrameXApiOptions { Token = new SessionToken(Token), Port = _port });

        _app = builder.Build();
        _app.MapCapFrameXApi();
        _app.Services.GetRequiredService<SettingsStore>().Load();
        await _app.StartAsync();

        _client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_port}") };
        _client.DefaultRequestHeaders.Add(LocalApiGuard.TokenHeaderName, Token);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        _installation.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        try
        {
            _root.Delete(recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A temporary folder that outlives the run is not a test failure.
        }
    }

    private async Task<JsonElement> Get(string path) => await _client.GetFromJsonAsync<JsonElement>("/api/" + path);

    private async Task<JsonElement> Reaches(string state, string otherwise)
    {
        var clock = Stopwatch.StartNew();
        JsonElement now;

        while ((now = await Get("capture/state")).GetProperty("state").GetString() != state)
        {
            Assert.True(clock.Elapsed.TotalSeconds < 15, $"{otherwise}: {now}");
            await Task.Delay(20);
        }

        return now;
    }

    [Fact]
    public async Task A_PresentMon_that_is_ended_from_outside_ends_the_capture_and_comes_back_by_itself()
    {
        // The hotkey keeps PresentMon running, with no view open.
        await Reaches("armed", "the capture never armed");
        await _client.PatchAsJsonAsync("/api/settings", new { capture = new { captureTimeSeconds = 0 } });
        (await _client.PostAsync("/api/capture/start", null)).EnsureSuccessStatusCode();
        await Task.Delay(1500);
        var before = Assert.Single(_installation.Running).Id;

        Assert.True(_installation.EndSession(_installation.SessionName));

        // Before it is there again, the service says why there is nothing.
        var clock = Stopwatch.StartNew();
        var reason = string.Empty;

        while (reason.Length == 0 && clock.Elapsed.TotalSeconds < 5)
        {
            var state = await Get("capture/state");
            reason = state.GetProperty("available").GetBoolean() ? string.Empty : state.GetProperty("unavailableReason").GetString()!;
        }

        Assert.Equal("PresentMon ended unexpectedly (exit code 0), so there are no frames. CapFrameX starts it again by itself.", reason);

        var back = await Reaches("armed", "it did not come back");

        Assert.True(back.GetProperty("available").GetBoolean());
        Assert.NotEqual(before, Assert.Single(_installation.Running).Id);
        Assert.Equal("available", (await Get("capabilities")).GetProperty("capabilities").EnumerateArray()
            .First(entry => entry.GetProperty("id").GetString() == "capture").GetProperty("state").GetString());
        Assert.Contains("saved", back.GetProperty("message").GetString());
        Assert.Contains("It ended early: PresentMon ended", back.GetProperty("message").GetString());
        await using var context = CapFrameXDbContextFactory.Create(Path.Combine(_root.FullName, CapFrameXDatabaseExtensions.FileName));
        Assert.Single(context.Sessions);
        Assert.Empty(Directory.GetFiles(Path.Combine(_root.FullName, "Captures")));
    }

    [Fact]
    public async Task The_service_is_gone_at_once_with_the_frontend_open_and_gives_everything_back()
    {
        await Reaches("armed", "the capture never armed");

        // What an open frontend holds: the event stream, and the live stream of the capture view.
        using var events = await _client.GetAsync("/api/events", HttpCompletionOption.ResponseHeadersRead);
        await using var news = await events.Content.ReadAsStreamAsync();
        Assert.True(await news.ReadAsync(new byte[256]) > 0);

        using var live = new ClientWebSocket();
        await live.ConnectAsync(new Uri($"ws://127.0.0.1:{_port}/api/stream?{LocalApiGuard.TokenQueryName}={Token}"), default);
        await live.SendAsync(Encoding.UTF8.GetBytes("""{"subscribe":"capture.live"}"""), WebSocketMessageType.Text, true, default);
        Assert.True((await live.ReceiveAsync(new byte[16384], default)).Count > 0);
        Assert.Equal(2, _hotkeys.Registered);

        // As Program.cs waits for its end: whatever a service throws at its stop comes out here.
        var ended = _app.WaitForShutdownAsync();
        var clock = Stopwatch.StartNew();
        (await _client.PostAsync("/api/app/shutdown", null)).EnsureSuccessStatusCode();
        await ended.WaitAsync(TimeSpan.FromSeconds(40));
        var took = clock.Elapsed;

        await _app.DisposeAsync();

        Assert.True(took < TimeSpan.FromSeconds(2), $"the end took {took.TotalSeconds:0.0} s");
        Assert.Equal(0, _hotkeys.Registered);
        Assert.Empty(_installation.Running);
        Assert.False(_installation.EndSession(_installation.SessionName), "its session was left behind");
    }

    [Fact]
    public async Task A_capture_that_runs_when_the_service_ends_is_stored_and_nothing_is_left()
    {
        // Windows gives a program five seconds at the end of the session, for all of this.
        await Reaches("armed", "the capture never armed");
        await _client.PatchAsJsonAsync("/api/settings", new { capture = new { captureTimeSeconds = 0 } });
        (await _client.PostAsync("/api/capture/start", null)).EnsureSuccessStatusCode();
        await Task.Delay(2000);

        using var end = new ServiceEnd(_app.Lifetime.StopApplication);
        var stopped = _app.WaitForShutdownAsync().ContinueWith(_ => _app.DisposeAsync().AsTask()).Unwrap().ContinueWith(_ => end.Completed());
        var clock = Stopwatch.StartNew();

        Assert.True(await Task.Run(() => end.StopAndWait()), "it was not through in time");
        await stopped;

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"the end took {clock.Elapsed.TotalSeconds:0.0} s");
        Assert.Empty(_installation.Running);
        Assert.Equal(0, _hotkeys.Registered);

        // The database is what is left of the service.
        Assert.Empty(Directory.GetFiles(Path.Combine(_root.FullName, "Captures")));
        await using var context = CapFrameXDbContextFactory.Create(Path.Combine(_root.FullName, CapFrameXDatabaseExtensions.FileName));
        using var data = JsonDocument.Parse(PackedText.Unpack(Assert.Single(context.SessionRuns.Select(run => run.CaptureData).ToList()))!);
        var times = data.RootElement.GetProperty("TimeInSeconds");
        Assert.InRange(times[times.GetArrayLength() - 1].GetDouble(), 1.8, 2.6);
    }

    [Fact]
    public async Task An_end_that_takes_too_long_is_no_crash_and_gives_everything_back()
    {
        // A connection nobody ends: the host's patience runs out, and it stops the rest with a cancelled token.
        await Reaches("armed", "the capture never armed");
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _port);
        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes("POST /api/capture/start HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 10\r\n\r\n"));

        using var patience = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        await _app.StopAsync(patience.Token);
        await _app.DisposeAsync();

        Assert.Equal(0, _hotkeys.Registered);
        Assert.Empty(_installation.Running);
    }

    private sealed class Hotkeys : IHotkeyBackend
    {
        public int Registered;

        public PlatformAvailability Availability => PlatformAvailability.Available;

        public string Describe(string gesture) => gesture;

        public ValueTask<IAsyncDisposable> RegisterAsync(string gesture, Action onPressed, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Registered);

            return ValueTask.FromResult<IAsyncDisposable>(new Registration(this));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private sealed class Registration(Hotkeys owner) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                Interlocked.Decrement(ref owner.Registered);

                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class Platform : IPlatformInfo
    {
        public string Id => "testos";

        public string Description => "Test OS 1.0";

        public string Architecture => "x64";

        public string ExecutableExtension => ".exe";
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
