using CapFrameX.Service.Api;
using CapFrameX.Service.Api.Hosting;
using CapFrameX.Service.Application.Aggregation;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Comparison;
using CapFrameX.Service.Application.Crashes;
using CapFrameX.Service.Application.Lifecycle;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Application.Power;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Report;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Application.Updates;
using CapFrameX.Service.Core.Capabilities;
using Microsoft.Extensions.DependencyInjection;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Data;
using CapFrameX.Service.Core.Security;
using CapFrameX.Service.Linux.Capture.Daemon;
using CapFrameX.Service.Linux.Capture.FrameSource;
using CapFrameX.Service.Linux.Capture.Hotkeys;
using CapFrameX.Service.Linux.Overlay;
using CapFrameX.Service.Linux.Platform;
using CapFrameX.Service.Linux.Pmd;
using CapFrameX.Service.Linux.SystemInfo;
using CapFrameX.Service.Linux.Telemetry;
using CapFrameX.Service.OverlayAuthoring;
using CapFrameX.Service.OverlayEditor;
using CapFrameX.Service.Pmd;
using CapFrameX.Service.Rendering;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using System.Net;
using System.Net.Sockets;

// Composition root of the Linux service. It maps the same endpoints as the Windows host, so one
// frontend serves either platform; what differs is behind the platform ports.
//
// Unlike the Windows service this one runs as the ordinary user: the Vulkan layer delivers presents
// without privileges, and the kernel exports its telemetry to everyone. The only privileged piece
// is the optional telemetry helper, which is a separate process.

// The service is the user, so its own rights are his.
IUserFileAccess access = new OwnFileAccess();
UserFiles.UseAccess(access);

IPlatformInfo platform = new LinuxPlatformInfo();
IAppPaths paths = new XdgAppPaths();

// Where the service was installed and by what. A package - a distribution's, an AppImage - says so
// in a file beside the binaries, and names the folder its shared files are in. Shared code looks
// for the shipped files there, not beside its own assembly.
IInstallation installation = Installation.Describe(
    AppContext.BaseDirectory,
    isPortable: paths.IsPortable,
    manifest: InstallationManifest.Read(AppContext.BaseDirectory, out var manifestProblem));

if (manifestProblem is not null)
{
    Console.Error.WriteLine($"CapFrameX service: {manifestProblem} The installation counts as unmanaged.");
}

// One service per runtime directory: a second one would replace the token and the port of the first. It ends here, before it
// has written anything.
using var instance = ServiceInstance.Claim(paths);

if (instance is null)
{
    Console.Error.WriteLine($"CapFrameX service: {ServiceInstance.DescribeRunning(paths)}");

    return ServiceExitCode.AlreadyRunning;
}

// The next one asks the user whether CapFrameX may hear of it. The log is in the journal, which is his to add.
AppDomain.CurrentDomain.UnhandledException += (_, end) => CrashReports.Keep(paths, platform, end.ExceptionObject.ToString() ?? "", "");

var tokenStore = new SessionTokenStore(paths, new PosixSecretFileWriter());

// Default start order: the frontend starts first and hands the token to this process. Started on
// its own, the service issues one and publishes it for a frontend that attaches later.
var token = Environment.GetEnvironmentVariable("CAPFRAMEX_SERVICE_TOKEN") is { Length: > 0 } supplied
    ? new SessionToken(supplied)
    : SessionToken.Generate();

// What a service that was killed left behind points at nothing, and a second start would read it.
tokenStore.Revoke();
ServiceEndpointFile.Revoke(paths);

var port = CapFrameXApiOptions.ResolvePort();

if (IsPortTaken(port))
{
    Console.Error.WriteLine(
        $"CapFrameX service: port {port} is already in use - by a CapFrameX service with other folders, or by "
        + $"something else. Set {CapFrameXApiOptions.PortVariable} to put this one somewhere else.");

    return ServiceExitCode.PortInUse;
}

var builder = WebApplication.CreateBuilder(args);

// To the console alone, which systemd keeps in the user's journal. The journal lives longer than the token of the session.
builder.Logging.AddCapFrameXLevels();

builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));

builder.Services.AddSingleton(platform);
builder.Services.AddSingleton(paths);
builder.Services.AddSingleton(access);
builder.Services.AddSingleton(installation);
builder.Services.AddSingleton<ISecretFileWriter, PosixSecretFileWriter>();
builder.Services.AddSingleton(tokenStore);
builder.Services.AddCapFrameXDatabase(paths);
builder.Services.AddCapFrameXRecordIndex(paths);
builder.Services.AddCapFrameXRecordWatcher();
builder.Services.AddCapFrameXAnalysis();
builder.Services.AddCapFrameXAggregation();
builder.Services.AddCapFrameXComparisons();
builder.Services.AddSingleton<IFileTrash>(new XdgFileTrash());
// The kernel's own files: /proc, /sys, hwmon. A factory, so the telemetry assembly is loaded with
// the first question about sensors rather than with the service, and nothing is read before that
// (architecture plan 8.2).
builder.Services.AddSingleton<ITelemetrySource>(provider => new LinuxTelemetrySource(
    time: provider.GetService<TimeProvider>()));
builder.Services.AddCapFrameXTelemetry();
builder.Services.AddSingleton<ISystemInfoProvider>(_ => new LinuxSystemInfoProvider());
builder.Services.AddSingleton<ICapabilitySource, LinuxPlatformCapabilities>();

// Frames come from the CapFrameX Vulkan layer inside the game, by way of capframex-daemon, which
// runs in the user's session and passes them on to its clients. The link is that client; the
// socket is where the daemon and the layers put it, CAPFRAMEX_SOCKET_DIR included. Factories, so
// the capture assembly is loaded - and nothing connects - before something watches the processes
// (architecture plan 8.2).
builder.Services.AddSingleton(provider => new DaemonLayerLink(
    DaemonSocket(),
    provider.GetService<TimeProvider>(),
    provider.GetRequiredService<ILogger<DaemonLayerLink>>()));
builder.Services.AddSingleton<ILayerLink>(provider => provider.GetRequiredService<DaemonLayerLink>());
builder.Services.AddSingleton<IProcessInspector>(_ => new ProcFsProcessInspector());
builder.Services.AddSingleton<IFrameSource>(provider => new LayerFrameSource(
    provider.GetRequiredService<ILayerLink>(),
    provider.GetRequiredService<IProcessInspector>(),
    provider.GetService<TimeProvider>(),
    provider.GetRequiredService<ILogger<LayerFrameSource>>()));

// The hotkeys come over the same link: the layer reads them inside the game, while the game has the
// focus (Linux plan, section 6). What also works with another window in front, the desktop's
// portal, is not built yet.
builder.Services.AddSingleton<IHotkeyBackend>(provider => new LayerHotkeyBackend(
    provider.GetRequiredService<DaemonLayerLink>(),
    provider.GetService<TimeProvider>(),
    provider.GetRequiredService<ILogger<LayerHotkeyBackend>>()));
// Power measurement devices, both at a serial port. Nothing looks for a port before somebody asks which there are.
builder.Services.AddSingleton(_ => new LinuxSerialPorts());
builder.Services.AddSingleton<IPowerMeter>(provider => new PoweneticsMeter(
    // It sends a thousand times a second, and is heard a hundred times.
    port => provider.GetRequiredService<LinuxSerialPorts>().Open(port, PoweneticsMeter.BaudRate, gather: 10),
    () => provider.GetRequiredService<LinuxSerialPorts>().Names(),
    provider.GetRequiredService<ILogger<PoweneticsMeter>>()));
builder.Services.AddSingleton<IPowerMeter>(provider => new BenchlabSerialMeter(
    () => provider.GetRequiredService<LinuxSerialPorts>().Names(BenchlabSerialMeter.UsbVendor, BenchlabSerialMeter.UsbProduct),
    port => provider.GetRequiredService<LinuxSerialPorts>().Open(port, BenchlabSerialMeter.BaudRate, ruled: true),
    provider.GetRequiredService<ILogger<BenchlabSerialMeter>>()));
builder.Services.AddCapFrameXPower();
builder.Services.AddCapFrameXCapture();

// The overlay is drawn by CapFrameX's Vulkan overlay layer inside the game. It hangs on the same
// daemon, over a connection of its own that exists only while a design is shown.
builder.Services.AddSingleton<IOverlayBackend>(provider => new DaemonOverlayBackend(
    new UnixSocketDaemonEndpoint(DaemonSocket()),
    provider.GetService<TimeProvider>(),
    provider.GetRequiredService<ILogger<DaemonOverlayBackend>>()));
builder.Services.AddCapFrameXOverlay();
builder.Services.AddCapFrameXOverlayPreview("libcfx_osd_core.so");
builder.Services.AddSingleton<IOverlayFonts, EmbeddedOverlayFonts>();
builder.Services.AddCapFrameXOverlayEditor();
builder.Services.AddCapFrameXOverlayAuthoring();
builder.Services.AddCapFrameXReport();
builder.Services.AddCapFrameXUpdates();
builder.Services.AddCapFrameXCrashReports();
builder.Services.AddSingleton<IPlatformLifecycle, LinuxLifecycle>();
builder.Services.AddCapFrameXLifecycle();
builder.Services.AddCapFrameXApi(new CapFrameXApiOptions
{
    Token = token,
    Port = port,
    FrontendDevPort = CapFrameXApiOptions.DevPortOf(installation),
});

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

// A terminal that is closed waits for the same end as every other way to it.
var end = new ServiceEnd(app.Lifetime.StopApplication);
var stopping = app.Lifetime.ApplicationStopping;

try
{
    await app.RunAsync();
}
catch (DatabaseUnusableException exception)
{
    // It is the only place the captures are in, and is left as it is.
    Console.Error.WriteLine($"CapFrameX service: {exception.Message}");

    return exception.ExitCode;
}
catch (OperationCanceledException exception) when (stopping.IsCancellationRequested)
{
    // Told to end before it was up: a database that is copied and changed for an update takes a while.
    Console.Error.WriteLine($"CapFrameX service: ended before it was up. {exception.Message}");
}
finally
{
    tokenStore.Revoke();
    ServiceEndpointFile.Revoke(paths);
    instance.Dispose();
    end.Completed();
}

return ServiceExitCode.Ok;

static string DaemonSocket() => DaemonSocketPath.For(
    Environment.GetEnvironmentVariable("HOME") is { Length: > 0 } home
        ? home
        : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
    Environment.GetEnvironmentVariable(DaemonSocketPath.DirectoryVariable));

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
