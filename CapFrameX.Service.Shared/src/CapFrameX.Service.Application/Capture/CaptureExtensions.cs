using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Application.Server;
using CapFrameX.Service.Application.SystemInfo;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Capabilities;
using CapFrameX.Service.Records;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Capture;

/// <summary>Registers the capture with a composition root.</summary>
public static class CaptureExtensions
{
    /// <summary>
    /// Registers the capture lifecycle, which stores its records in the database of the record index
    /// (so the host registers that and the analysis too). A host registers its <see cref="IFrameSource"/> first - the
    /// Windows host PresentMon, a host without one an <see cref="UnavailableFrameSource"/> with its
    /// reason; without either the capture reports itself unavailable.
    /// </summary>
    /// <remarks>
    /// Everything is a singleton, and what is expensive is not started with the service: the frame source starts only
    /// when the process list is demanded (architecture plan 8).
    /// </remarks>
    /// <param name="services">The host's service collection.</param>
    public static IServiceCollection AddCapFrameXCapture(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<DemandRegistry>(provider => new DemandRegistry(provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IFrameSource>(new UnavailableFrameSource("This service has no frame source."));
        services.TryAddSingleton<RecordFileWriter>();
        services.TryAddSingleton<LegacyCaptureRecordWriter>();
        services.TryAddSingleton<CaptureRecorder>();
        services.TryAddSingleton<ICaptureRecordWriter>(provider => provider.GetRequiredService<CaptureRecorder>());
        services.TryAddSingleton(_ => ProcessCatalog.LoadEmbedded());
        services.TryAddSingleton<CaptureIgnoreList>();
        services.TryAddSingleton<ICaptureSettings, StoredCaptureSettings>();
        services.TryAddSingleton<RunHistory>();
        services.TryAddSingleton<CaptureSounds>();
        services.TryAddSingleton<CaptureProcessList>();

        // What the PC is: the host's ISystemInfoProvider, and the names of the sensors' hardware where it has sensors. Read with
        // the first question.
        services.TryAddSingleton(provider => new SystemInformation(
            provider.GetService<ISystemInfoProvider>(),
            provider.GetService<IServiceProviderIsService>()?.IsService(typeof(SensorHub)) == true
                ? cancellationToken => provider.GetRequiredService<SensorHub>().GetSensorsAsync(cancellationToken)
                : null,
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<SystemInformation>>()));
        services.TryAddSingleton<CaptureOrchestrator>();
        services.AddSingleton<ICapabilitySource, CaptureCapabilities>();
        services.AddSingleton<ILiveTopic, CaptureLiveTopic>();

        // Registers the capture and reset hotkeys when the host has a backend; without one it does nothing.
        services.TryAddSingleton<CaptureHotkeys>();
        services.AddHostedService(provider => provider.GetRequiredService<CaptureHotkeys>());

        // The list of programs that are no games, from CapFrameX' server.
        services.TryAddSingleton(_ => new ProjectServer());
        services.AddHostedService<IgnoreListExchange>();

        // A capture that runs when the service ends is stored.
        services.AddHostedService<CaptureClosing>();

        return services;
    }
}
