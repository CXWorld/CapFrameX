using CapFrameX.Service.Api;
using CapFrameX.Service.Application.Aggregation;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Comparison;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Report;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Core.Capabilities;
using Microsoft.Extensions.DependencyInjection;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Data;
using CapFrameX.Service.Core.Security;
using CapFrameX.Service.Linux.Platform;
using Microsoft.Extensions.Hosting;
using System.Net;
using System.Net.Sockets;

// Composition root of the Linux service. It maps the same endpoints as the Windows host, so one
// frontend serves either platform; what differs is behind the platform ports.
//
// Unlike the Windows service this one runs as the ordinary user: the Vulkan layer delivers presents
// without privileges, and the kernel exports its telemetry to everyone. The only privileged piece
// is the optional telemetry helper, which is a separate process.

IAppPaths paths = new XdgAppPaths();
var tokenStore = new SessionTokenStore(paths, new PosixSecretFileWriter());

// Default start order: the frontend starts first and hands the token to this process. Started on
// its own, the service issues one and publishes it for a frontend that attaches later.
var token = Environment.GetEnvironmentVariable("CAPFRAMEX_SERVICE_TOKEN") is { Length: > 0 } supplied
    ? new SessionToken(supplied)
    : SessionToken.Generate();

var port = CapFrameXApiOptions.ResolvePort();

if (IsPortTaken(port))
{
    Console.Error.WriteLine(
        $"CapFrameX service: port {port} is already in use, most likely "
        + "by another CapFrameX service.");

    return 3;
}

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options => options.ListenLocalhost(port));

builder.Services.AddSingleton(paths);
builder.Services.AddSingleton<ISecretFileWriter, PosixSecretFileWriter>();
builder.Services.AddSingleton(tokenStore);
builder.Services.AddCapFrameXDatabase(paths);
builder.Services.AddCapFrameXRecordIndex(paths);
builder.Services.AddCapFrameXRecordWatcher();
builder.Services.AddCapFrameXAnalysis();
builder.Services.AddCapFrameXAggregation();
builder.Services.AddCapFrameXComparisons();
builder.Services.AddSingleton<IFileTrash>(new XdgFileTrash());
builder.Services.AddCapFrameXTelemetry(
    "The Linux telemetry source (hwmon, RAPL, NVML) is not part of this service yet.");
builder.Services.AddSingleton<ICapabilitySource, LinuxSensorSourceCapabilities>();

builder.Services.AddSingleton<IFrameSource>(new UnavailableFrameSource(
    "Capture on Linux takes its frames from the CapFrameX Vulkan layer, and this service does not talk to it yet."));
builder.Services.AddSingleton<IHotkeyBackend>(new UnavailableHotkeyBackend(
    "Global hotkeys on Linux go through the desktop's global shortcuts portal, which this service does not use yet."));
builder.Services.AddCapFrameXCapture();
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

return 0;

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
