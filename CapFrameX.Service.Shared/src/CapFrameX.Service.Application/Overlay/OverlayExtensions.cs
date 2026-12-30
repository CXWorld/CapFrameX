using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Application.Power;
using CapFrameX.Service.Application.SystemInfo;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Capabilities;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>Registers the overlay with a composition root.</summary>
public static class OverlayExtensions
{
    /// <summary>
    /// Registers the overlay: the shipped designs, the user's profiles, the coordinator and the capability. A host
    /// registers its <see cref="IOverlayBackend"/> as well; one without gets a backend that says
    /// <paramref name="unavailableReason"/>, and one without an <see cref="IOverlayPreviewRenderer"/> has no
    /// previews. The capture and the telemetry are registered by their own extensions.
    /// </summary>
    /// <remarks>
    /// Nothing is created at start-up unless a design was active when the service ended; else the first
    /// question about the overlay creates it.
    /// </remarks>
    /// <param name="services">The host's service collection.</param>
    /// <param name="unavailableReason">What to say where the host has no backend.</param>
    public static IServiceCollection AddCapFrameXOverlay(
        this IServiceCollection services,
        string unavailableReason = "This service cannot show an overlay yet.")
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IOverlayBackend>(_ => new UnavailableOverlayBackend(unavailableReason));
        services.TryAddSingleton(provider => new OverlayPresets(
            Path.Combine(provider.GetRequiredService<IInstallation>().ResourceDirectory, OverlayPresets.FolderName),
            provider.GetRequiredService<ILogger<OverlayPresets>>()));

        services.TryAddSingleton<OverlayProfiles>();
        services.TryAddSingleton<OverlaySelection>();
        services.TryAddSingleton<IOverlaySettings, StoredOverlaySettings>();

        services.TryAddSingleton(provider => new OverlayCoordinator(
            provider.GetRequiredService<IOverlayBackend>(),
            provider.GetRequiredService<OverlayPresets>(),
            provider.GetRequiredService<CaptureProcessList>(),
            provider.GetRequiredService<CaptureOrchestrator>(),
            provider.GetRequiredService<SensorHub>,
            provider.GetRequiredService<DemandRegistry>(),
            provider.GetRequiredService<ICaptureSettings>(),
            provider.GetRequiredService<IBridgeEventPublisher>(),
            provider.GetRequiredService<AnalysisSettings>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<OverlayCoordinator>>(),
            provider.GetRequiredService<OverlayProfiles>(),
            provider.GetRequiredService<OverlaySelection>(),
            provider.GetRequiredService<RunHistory>(),
            provider.GetService<IPlatformInfo>(),
            provider.GetRequiredService<IOverlaySettings>(),
            provider.GetRequiredService<OverlayShownDesigns>(),
            provider.GetService<SystemInformation>(),
            provider.GetService<PowerMeasurement>()));

        services.TryAddSingleton(provider => new OverlayShownDesigns(
            cancellationToken => SensorsOf(provider, cancellationToken),
            provider.GetService<IOverlayCoreLayout>()));

        services.TryAddSingleton(provider => new OverlaySources(
            cancellationToken => SensorsOf(provider, cancellationToken),
            () => provider.GetRequiredService<CaptureOrchestrator>().Source.AvailableMetrics,
            () => provider.GetRequiredService<OverlayCoordinator>().MoreReadings));

        services.TryAddSingleton(provider => new OverlayFonts(provider.GetService<IOverlayFonts>()));

        // Pictures of designs, which need no overlay: a host that can draw them registers the renderer.
        services.TryAddSingleton(provider => new OverlayPreviews(
            provider.GetRequiredService<OverlayPresets>(),
            provider.GetRequiredService<OverlayProfiles>(),
            provider.GetRequiredService<AnalysisSettings>(),
            provider.GetService<IOverlayPreviewRenderer>(),
            provider.GetService<IPlatformInfo>(),
            provider.GetService<IOverlayEditor>(),
            provider.GetRequiredService<OverlayLiveReadings>(),
            provider.GetRequiredService<OverlayShownDesigns>()));

        services.TryAddSingleton(provider => new OverlayLiveReadings(
            provider.GetRequiredService<CaptureProcessList>(),
            provider.GetRequiredService<CaptureOrchestrator>(),
            provider.GetRequiredService<SensorHub>,
            provider.GetRequiredService<DemandRegistry>(),
            provider.GetRequiredService<AnalysisSettings>(),
            key => provider.GetRequiredService<OverlayCoordinator>().SessionValue(key),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<OverlayLiveReadings>>(),
            () => provider.GetRequiredService<OverlayCoordinator>().MoreReadings));

        services.AddSingleton<ICapabilitySource, OverlayCapabilities>();
        services.AddSingleton<ICapabilitySource, OverlayPreviewCapability>();
        services.AddSingleton<ICapabilitySource>(provider => new OverlayEditorCapability(provider.GetService<IOverlayEditor>()));
        services.AddHostedService<OverlayRestore>();

        return services;
    }

    private static Task<IReadOnlyList<SensorDescriptor>> SensorsOf(IServiceProvider provider, CancellationToken cancellationToken) =>
        provider.GetService<SensorHub>()?.GetSensorsAsync(cancellationToken) ?? Task.FromResult<IReadOnlyList<SensorDescriptor>>([]);
}
