using CapFrameX.Service.Api;
using CapFrameX.Service.Application.Aggregation;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Capture;
using CapFrameX.Service.Capture.FrameSource;
using CapFrameX.Service.Input;
using CapFrameX.Service.Application.Comparison;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Application.Report;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Core.Capabilities;
using Microsoft.Extensions.DependencyInjection;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Data;
using CapFrameX.Service.Core.Security;
using CapFrameX.Service.Windows.Host;
using CapFrameX.Service.Windows.Overlay;
using CapFrameX.Service.Windows.Platform;
using CapFrameX.Service.Monitoring.Telemetry;
using CapFrameX.Service.OverlayEditor;
using CapFrameX.Service.Rendering;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using System.Net;
using System.Net.Sockets;

// Composition root of the Windows service. It owns everything platform-specific; the API, the
// capture lifecycle and the records all come from CapFrameX.Service.Shared, so the Linux host maps
// exactly the same endpoints.

var privileges = new WindowsPrivilegeInfo();

if (!privileges.IsElevated)
{
    Console.Error.WriteLine(
        "CapFrameX service: not running with administrator rights. PresentMon needs a real-time "
        + "ETW session and PawnIO needs its device, so there is no unelevated mode. Start it "
        + "through its scheduled task, or repair the installation.");

    return ServiceExitCode.NotElevated;
}

IPlatformInfo platform = new WindowsPlatformInfo();
IAppPaths paths = new WindowsAppPaths(portableRoot: PortableMode.RootOrNull());

// Where the service was installed and by what: the installer says so in a file beside the binaries.
// Shared code looks for the files that ship with the service there, not beside its own assembly.
IInstallation installation = Installation.Describe(
    AppContext.BaseDirectory,
    isPortable: paths.IsPortable,
    manifest: InstallationManifest.Read(AppContext.BaseDirectory, out var manifestProblem));

if (manifestProblem is not null)
{
    Console.Error.WriteLine($"CapFrameX service: {manifestProblem} The installation counts as unmanaged.");
}

var tokenStore = new SessionTokenStore(paths, new WindowsSecretFileWriter());

// Default start order: the frontend starts first and hands the token to this process. Started on
// its own, the service issues one and publishes it for a frontend that attaches later.
var token = Environment.GetEnvironmentVariable("CAPFRAMEX_SERVICE_TOKEN") is { Length: > 0 } supplied
    ? new SessionToken(supplied)
    : SessionToken.Generate();

var port = CapFrameXApiOptions.ResolvePort();

if (IsPortTaken(port))
{
    Console.Error.WriteLine(
        $"CapFrameX service: port {port} is already in use - by another CapFrameX service, or by "
        + $"something else. Set {CapFrameXApiOptions.PortVariable} to put this one somewhere else.");

    return ServiceExitCode.PortInUse;
}

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options => options.ListenLocalhost(port));

builder.Services.AddSingleton(platform);
builder.Services.AddSingleton(paths);
builder.Services.AddSingleton(installation);
builder.Services.AddSingleton<IPrivilegeInfo>(privileges);
// CapFrameX 1.x is a Windows application; its capture folders are what a first import offers.
builder.Services.AddSingleton<ILegacyCaptureLocator>(new CapFrameX1CaptureLocator());
builder.Services.AddSingleton<ISecretFileWriter, WindowsSecretFileWriter>();
builder.Services.AddSingleton(tokenStore);
builder.Services.AddCapFrameXDatabase(paths);
builder.Services.AddCapFrameXRecordIndex(paths);
builder.Services.AddCapFrameXRecordWatcher();
builder.Services.AddCapFrameXAnalysis();
builder.Services.AddCapFrameXAggregation();
builder.Services.AddCapFrameXComparisons();
builder.Services.AddSingleton<IFileTrash>(new WindowsFileTrash());
// A factory, so the telemetry assembly is loaded - and the hardware detected - with the first
// question about sensors rather than with the service (architecture plan 8.2).
builder.Services.AddSingleton<ITelemetrySource>(provider => new LhmTelemetrySource(
    isElevated: () => privileges.IsElevated,
    logger: provider.GetRequiredService<ILogger<LhmTelemetrySource>>()));
builder.Services.AddCapFrameXTelemetry();
builder.Services.AddSingleton<ICapabilitySource, WindowsPlatformCapabilities>();

// PresentMon, started only while something watches the processes or a target's frames.
// Its trace session carries the port, which no two services share: nobody else ends it, and it ends nobody else's.
builder.Services.AddSingleton<IPresentMonLauncher>(provider => new PresentMonLauncher(
    provider.GetRequiredService<ILogger<PresentMonLauncher>>(),
    $"{PresentMonServiceConfiguration.DefaultSessionName}-{port}"));
builder.Services.AddSingleton<IProcessInspector, Win32ProcessInspector>();
builder.Services.AddSingleton<IFrameSource, PresentMonFrameSource>();
builder.Services.AddSingleton<IHotkeyBackend, Win32HotkeyBackend>();
builder.Services.AddSingleton<ISoundPlayer, WindowsSoundPlayer>();
builder.Services.AddCapFrameXCapture();
// The ways of CapFrameX 1.9 into the game; nothing of them is set up before a design is shown.
builder.Services.AddSingleton<IOverlayBackend>(provider => new WindowsOverlayBackend(
    provider.GetRequiredService<IAppPaths>().ConfigurationDirectory,
    provider.GetRequiredService<ILoggerFactory>()));
builder.Services.AddCapFrameXOverlay();
builder.Services.AddCapFrameXOverlayPreview("cfx_osd_core.dll");
builder.Services.AddSingleton<IOverlayFonts, DirectWriteFonts>();
builder.Services.AddCapFrameXOverlayEditor();
builder.Services.AddCapFrameXReport();
builder.Services.AddCapFrameXApi(new CapFrameXApiOptions { Token = token, Port = port });

var app = builder.Build();
app.MapCapFrameXApi();

// Before anything serves a request, so the first analysis already uses the user's options
// and the indexer watches the folder they chose rather than the platform default.
app.Services.GetRequiredService<SettingsStore>().Load();

tokenStore.Publish(token);

// So a frontend that did not start this process can still find it.
ServiceEndpointFile.Publish(paths, port);

// A token left behind after shutdown would keep authenticating; it goes when the service does.
app.Lifetime.ApplicationStopped.Register(tokenStore.Revoke);
app.Lifetime.ApplicationStopped.Register(() => ServiceEndpointFile.Revoke(paths));

try
{
    await app.RunAsync();
}
finally
{
    tokenStore.Revoke();
    ServiceEndpointFile.Revoke(paths);
}

return ServiceExitCode.Ok;

static bool IsPortTaken(int port)
{
    try
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        probe.Bind(new IPEndPoint(IPAddress.Loopback, port));
        return false;
    }
    catch (SocketException)
    {
        return true;
    }
}
