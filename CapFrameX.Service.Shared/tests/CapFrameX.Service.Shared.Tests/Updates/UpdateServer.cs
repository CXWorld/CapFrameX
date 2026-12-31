using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Application.Updates;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Contracts.Updates;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Updates;

/// <summary>An update server, an installer and a service of some version, all played by the test.</summary>
public sealed class UpdateServer : HttpMessageHandler, IUpdateInstaller, IBridgeEventPublisher
{
    /// <summary>What a setup is made of here.</summary>
    public static readonly byte[] Setup = [.. Enumerable.Range(0, 300_000).Select(number => (byte)number)];

    private readonly string _root = Directory.CreateTempSubdirectory("cfx-updates-").FullName;
    private readonly List<JsonObject> _releases = [];
    private MemoryStream? _written;

    public UpdateServer(string installed = "2.0.1.0", Func<string?>? busy = null)
    {
        Settings = new SettingsStore(
            new Paths(_root), new AnalysisSettings(), new RecordIndexOptions { CaptureDirectory = _root }, new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            this, NullLogger<SettingsStore>.Instance);
        Updates = new AppUpdates(this, Settings, this, NullLogger<AppUpdates>.Instance, busy, this, Version.Parse(installed), Time);
    }

    public AppUpdates Updates { get; }

    public SettingsStore Settings { get; }

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero));

    /// <summary>What was asked for.</summary>
    public List<Uri> Asked { get; } = [];

    /// <summary>Every state that was told, with how much was downloaded.</summary>
    public List<UpdatesDto> Told { get; } = [];

    /// <summary>What answers instead of the list.</summary>
    public Func<HttpResponseMessage>? List { get; set; }

    /// <summary>Takes the request for the list and never says anything, as a network does that drops it.</summary>
    public bool Silent { get; set; }

    /// <summary>What answers instead of the setup.</summary>
    public Func<HttpResponseMessage>? Package { get; set; }

    /// <summary>What the installer finds wrong with a package that has the right checksum.</summary>
    public string? NotGenuine { get; set; }

    /// <summary>Why the installer does not start one.</summary>
    public string? NotStarted { get; set; }

    /// <summary>What was run, and how that ends.</summary>
    public List<(Version Version, bool Older)> Run { get; } = [];

    public TaskCompletionSource<string> Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The version whose package waits.</summary>
    public Version? Here { get; private set; }

    public PlatformAvailability Availability { get; set; } = PlatformAvailability.Available;

    /// <summary>Lists a release.</summary>
    public JsonObject Release(string version, string channel = "release", Action<JsonObject>? otherwise = null)
    {
        var release = new JsonObject
        {
            ["version"] = version,
            ["channel"] = channel,
            ["releaseDate"] = "2026-12-24T12:00:00+00:00",
            ["summary"] = $"About {version}.",
            ["highlights"] = new JsonArray("One", "Two"),
            ["package"] = new JsonObject
            {
                ["url"] = $"/packages/{version}/CapFrameXSetup.exe",
                ["sha256"] = Convert.ToHexString(SHA256.HashData(Setup)),
                ["size"] = Setup.Length,
                ["arguments"] = "/passive TRANSFORMS=evil.mst",
            },
        };
        otherwise?.Invoke(release);
        _releases.Add(release);

        return release;
    }

    public Task SetAsync(UpdateSettingsPatch patch) => Settings.ApplyAsync(new AppSettingsPatch(Updates: patch));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (Asked)
        {
            Asked.Add(request.RequestUri!);
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (Silent)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        var answer = request.RequestUri == AppUpdates.Address
            ? List?.Invoke() ?? Json(new JsonObject
            {
                ["schemaVersion"] = 2, ["minimumVersion"] = "1.9.0.0", ["releases"] = new JsonArray([.. _releases.Select(release => release.DeepClone())]),
            }.ToJsonString())
            : Package?.Invoke() ?? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Setup) };
        answer.RequestMessage ??= request;

        return answer;
    }

    public static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    public Stream Create(Version version)
    {
        Here = version;

        return _written = new MemoryStream();
    }

    public string? Check(Version version, string sha256) =>
        Here != version || _written is null ? "It has not been downloaded."
        : Convert.ToHexString(SHA256.HashData(_written.ToArray())).Equals(sha256, StringComparison.OrdinalIgnoreCase) ? NotGenuine
        : "What was downloaded is not what the update server announced.";

    public Task<string> InstallAsync(Version version, string sha256, bool older)
    {
        if (NotStarted is not null)
        {
            throw new InvalidOperationException(NotStarted);
        }

        Run.Add((version, older));

        return Ended.Task;
    }

    public void Clear(Version? only = null)
    {
        if (only is null || only == Here)
        {
            (Here, _written) = (null, null);
        }
    }

    public void Publish(string type, object payload, int version = 1)
    {
        if (payload is UpdatesDto updates)
        {
            lock (Told)
            {
                Told.Add(updates);
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        // Once by the client in there, and once by the test.
        if (disposing && Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
            Updates.Dispose();
        }

        base.Dispose(disposing);
    }

    private sealed class Paths(string root) : IAppPaths
    {
        public string ConfigurationDirectory => root;

        public string DataDirectory => root;

        public string CaptureDirectory => root;

        public string LogDirectory => root;

        public string RuntimeDirectory => root;

        public bool IsPortable => true;
    }
}
