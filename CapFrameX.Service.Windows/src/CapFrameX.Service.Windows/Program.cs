using CapFrameX.Service.Api;
using CapFrameX.Service.Api.Hosting;
using CapFrameX.Service.Application.Aggregation;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Capture;
using CapFrameX.Service.Capture.FrameSource;
using CapFrameX.Service.Input;
using CapFrameX.Service.Application.Comparison;
using CapFrameX.Service.Application.Crashes;
using CapFrameX.Service.Application.Lifecycle;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Application.Power;
using CapFrameX.Service.Application.Report;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Application.Updates;
using CapFrameX.Service.Core.Capabilities;
using Microsoft.Extensions.DependencyInjection;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Data;
using CapFrameX.Service.Core.Security;
using CapFrameX.Service.Windows.Host;
using CapFrameX.Service.Windows.Overlay;
using CapFrameX.Service.Windows.Pmd;
using CapFrameX.Service.Windows.Platform;
using CapFrameX.Service.Windows.Platform.Files;
using CapFrameX.Service.Windows.Platform.Lifecycle;
using CapFrameX.Service.Windows.Platform.Updates;
using CapFrameX.Service.Windows.SystemInfo;
using CapFrameX.Service.Monitoring.Telemetry;
using CapFrameX.Service.OverlayAuthoring;
using CapFrameX.Service.OverlayEditor;
using CapFrameX.Service.Pmd;
using CapFrameX.Service.Rendering;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using System.Net;
using System.Net.Sockets;
using System.Reflection;

// Composition root of the Windows service. It owns everything platform-specific; the API, the
// capture lifecycle and the records all come from CapFrameX.Service.Shared, so the Linux host maps
// exactly the same endpoints.

var switches = ServiceSwitches.Parse(args);
var privileges = new WindowsPrivilegeInfo();

if (!privileges.IsElevated)
{
    Console.Error.WriteLine(
        "CapFrameX service: not running with administrator rights. PresentMon needs a real-time "
        + "ETW session and PawnIO needs its device, so there is no unelevated mode. Start it "
        + "through its scheduled task, or repair the installation.");

    return ServiceExitCode.NotElevated;
}

// For the installer and for repairs: registers or removes the scheduled task of this very program, and ends.
if (switches.RunTaskCommand(
    new ServiceTask(AppContext.BaseDirectory), Console.Out, Console.Error, () => WindowsLifecycle.OpenWindowOf(AppContext.BaseDirectory)) is { } done)
{
    return done;
}

IPlatformInfo platform = new WindowsPlatformInfo();
IAppPaths paths = new WindowsAppPaths(portableRoot: PortableMode.RootOrNull());

// Where the service was installed and by what: the installer says so in a file beside the binaries.
// Shared code looks for the files that ship with the service there, not beside its own assembly.
IInstallation installation = Installation.Describe(
    AppContext.BaseDirectory,
    isPortable: paths.IsPortable,
    manifest: InstallationManifest.Read(AppContext.BaseDirectory, out var manifestProblem));

// The service is an administrator and the user's programs are not, and the folders it writes to are theirs. So it touches them as the
// user, from here on (plan 4, rule 9). Without that it does not run.
IUserFileAccess access;

try
{
    access = WindowsUserFileAccess.Create(paths);
}
catch (InvalidOperationException exception)
{
    Console.Error.WriteLine($"CapFrameX service: {exception.Message}");

    return ServiceExitCode.Failed;
}

UserFiles.UseAccess(access);

// One service per runtime directory: a second one would replace the token and the port of the first. It ends here, before it
// has written anything. A portable copy has a directory of its own and runs beside an installed service.
ServiceInstance? claimed;

try
{
    claimed = ServiceInstance.Claim(paths);
}
catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
{
    // Not even a log could be written there.
    Console.Error.WriteLine($"CapFrameX service: nothing can be written to '{paths.RuntimeDirectory}' without administrator rights. {exception.Message}");

    return ServiceExitCode.Failed;
}

using var instance = claimed;

if (instance is null)
{
    Console.Error.WriteLine($"CapFrameX service: {ServiceInstance.DescribeRunning(paths)}");

    return ServiceExitCode.AlreadyRunning;
}

var tokenStore = new SessionTokenStore(paths, new WindowsSecretFileWriter());

// Default start order: the frontend starts first and hands the token to this process. Started on
// its own, the service issues one and publishes it for a frontend that attaches later.
var token = Environment.GetEnvironmentVariable("CAPFRAMEX_SERVICE_TOKEN") is { Length: > 0 } supplied
    ? new SessionToken(supplied)
    : SessionToken.Generate();

// One that ended in order took its port back. Of one that did not, Windows may know why; it is asked before this one writes into the same log.
if (ServiceEndpointFile.LeftBehind(paths) is { } since && !CrashReports.HasOneSince(paths, since)
    && WindowsCrash.Find(Environment.ProcessPath!, since) is { } crash)
{
    CrashReports.Keep(paths, platform, crash.Error, ServiceLogFile.Tail(paths, CrashReports.MostLog), crash.At, crash.Version);
}

// What a service that was killed left behind points at nothing, and a second start would read it.
tokenStore.Revoke();
ServiceEndpointFile.Revoke(paths);

using var log = new ServiceLogFile(paths, token);

log.Write(LogLevel.Information, $"Started: version {Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}, "
    + $"{platform.Description}, PID {Environment.ProcessId}, '{AppContext.BaseDirectory}' {string.Join(' ', args)}");
AppDomain.CurrentDomain.UnhandledException += (_, end) => EndsWith(end.ExceptionObject as Exception);

if (manifestProblem is not null)
{
    Say(LogLevel.Warning, $"{manifestProblem} The installation counts as unmanaged.");
}

// Where the overlay's own code writes with administrator rights. Before any of it is loaded.
using var overlayFolders = OverlayFolders.Hold(paths, line => log.Write(LogLevel.Warning, line));

var port = CapFrameXApiOptions.ResolvePort();

if (IsPortTaken(port))
{
    Say(LogLevel.Error, $"port {port} is already in use - by a CapFrameX service with other folders, or by "
        + $"something else. Set {CapFrameXApiOptions.PortVariable} to put this one somewhere else.");

    return ServiceExitCode.PortInUse;
}

// The program's own folder and not the current one: settings for the web server that lie wherever somebody started an elevated
// program from are not its settings.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = [.. switches.Rest],
    ContentRootPath = AppContext.BaseDirectory,
});

// Instead of the framework's own choice: console, debugger, and the event log of Windows, where warnings of ours stood as those of
// the source ".NET Runtime". The file has them; a crash still gets its entry there, from the runtime itself.
builder.Logging.ClearProviders();
builder.Logging.AddCapFrameXLevels();
builder.Logging.AddProvider(log.CreateProvider());

if (ServiceConsole.IsRead(switches.Background))
{
    builder.Logging.AddConsole();
}

builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));

builder.Services.AddSingleton(platform);
builder.Services.AddSingleton(paths);
builder.Services.AddSingleton(access);
builder.Services.AddSingleton(installation);
builder.Services.AddSingleton<IPrivilegeInfo>(privileges);
// CapFrameX 1.x is a Windows application; its capture folders are what a first import offers.
builder.Services.AddSingleton<ILegacyCaptureLocator>(new CapFrameX1CaptureLocator());
// And what it leaves in the user's folders is tidied up once it is gone, which its setup and ours do not do.
builder.Services.AddHostedService(provider => new CapFrameX1Leftovers(installation, provider.GetRequiredService<ILogger<CapFrameX1Leftovers>>()));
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
// Asked in the background when a capture could start; a factory, so that its bindings load then.
builder.Services.AddSingleton<ISystemInfoProvider>(provider => new WindowsSystemInfoProvider(provider.GetRequiredService<ILoggerFactory>()));
builder.Services.AddSingleton<IPowerMeter>(provider => new PoweneticsMeter(
    WindowsSerialPorts.Open, WindowsSerialPorts.Names, provider.GetRequiredService<ILogger<PoweneticsMeter>>()));
builder.Services.AddSingleton<IPowerMeter, BenchlabMeter>();
builder.Services.AddCapFrameXPower();
builder.Services.AddCapFrameXCapture();
// The ways of CapFrameX 1.9 into the game; nothing of them is set up before a design is shown.
builder.Services.AddSingleton<IOverlayBackend>(provider => new WindowsOverlayBackend(
    overlayFolders.Configuration,
    provider.GetRequiredService<ILoggerFactory>(),
    hookProblem: overlayFolders.HookProblem,
    whoElseCanChange: AdministratorsFolder.WhoElseCanChange));
builder.Services.AddCapFrameXOverlay();
builder.Services.AddCapFrameXOverlayPreview("cfx_osd_core.dll");
builder.Services.AddSingleton<IOverlayFonts, DirectWriteFonts>();
builder.Services.AddCapFrameXOverlayEditor();
builder.Services.AddCapFrameXOverlayAuthoring();
builder.Services.AddCapFrameXReport();
builder.Services.AddSingleton<IUpdateInstaller>(new WindowsUpdateInstaller(installation));
builder.Services.AddCapFrameXUpdates();
builder.Services.AddSingleton<IDesktopCrashes>(new WindowsDesktopCrashes(AppContext.BaseDirectory, paths));
builder.Services.AddCapFrameXCrashReports();

// The end of the session and the taskbar are told to a window, which this has only for that.
ServiceEnd? end = null;
builder.Services.AddSingleton(provider => new ServiceWindow(
    () => end?.StopAndWait(), provider.GetRequiredService<ILogger<ServiceWindow>>()));
builder.Services.AddSingleton<IPlatformLifecycle>(provider => new WindowsLifecycle(
    provider.GetRequiredService<ServiceWindow>(),
    new ServiceTask(AppContext.BaseDirectory),
    AppContext.BaseDirectory,
    provider.GetRequiredService<ILogger<WindowsLifecycle>>()));
builder.Services.AddCapFrameXLifecycle(switches.TrayIcon);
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

// Closing the console, logging off and shutting down wait for the same end as every other way to it.
end = new ServiceEnd(app.Lifetime.StopApplication);
app.Services.GetRequiredService<ServiceWindow>();
ServiceWindow.HearOfTheEndFirst();
var stopping = app.Lifetime.ApplicationStopping;

try
{
    await app.RunAsync();

    return ServiceExitCode.Ok;
}
catch (DatabaseUnusableException exception)
{
    // It is the only place the captures are in. The window says what to do about it, by the code.
    log.Write(LogLevel.Critical, exception.Message);
    Console.Error.WriteLine($"CapFrameX service: {exception.Message}");

    return exception.ExitCode;
}
catch (OperationCanceledException exception) when (stopping.IsCancellationRequested)
{
    // Told to end before it was up: a database that is copied and changed for an update takes a while.
    log.Write(LogLevel.Information, $"Ended before it was up. {exception.Message}");

    return ServiceExitCode.Ok;
}
catch (Exception exception)
{
    EndsWith(exception);
    Console.Error.WriteLine($"CapFrameX service: {exception.Message}");

    return ServiceExitCode.Failed;
}
finally
{
    tokenStore.Revoke();
    ServiceEndpointFile.Revoke(paths);
    log.Write(LogLevel.Information, "Ended.");
    log.Dispose();
    instance.Dispose();
    end.Completed();
}

// The next one asks the user whether CapFrameX may hear of it.
void EndsWith(Exception? exception)
{
    log.Write(LogLevel.Critical, "The service ends with an error.", exception);
    CrashReports.Keep(paths, platform, exception?.ToString() ?? "The service ended with an error that is no exception.", ServiceLogFile.Tail(paths, CrashReports.MostLog));
}

void Say(LogLevel level, string line)
{
    log.Write(level, line);
    Console.Error.WriteLine($"CapFrameX service: {line}");
}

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
