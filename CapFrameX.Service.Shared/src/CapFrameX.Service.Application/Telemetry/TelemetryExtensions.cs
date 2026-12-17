using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Capabilities;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Telemetry;

/// <summary>Registers the sensors with a composition root.</summary>
public static class TelemetryExtensions
{
    /// <summary>
    /// Registers the sensor hub, the sensor log of a capture and the telemetry capabilities. A host
    /// registers its <see cref="ITelemetrySource"/> as well, before or after this call; one that
    /// registers none gets a source that offers nothing and says <paramref name="unavailableReason"/>.
    /// </summary>
    /// <remarks>
    /// Nothing here is created at start-up. The hub, and with it the platform's source, comes into
    /// being with the first question about sensors - the sensor view's, or a capture's that has
    /// become possible and logs sensors - and reads nothing until something takes a lease. The
    /// capture is handed its sensor log when it is created, so the log asks for the hub only when
    /// it is used.
    /// </remarks>
    /// <param name="services">The host's service collection.</param>
    /// <param name="unavailableReason">What to say where the host has no source.</param>
    public static IServiceCollection AddCapFrameXTelemetry(
        this IServiceCollection services,
        string unavailableReason = "This service has no telemetry source.")
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(provider => new DemandRegistry(provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<ITelemetrySource>(new UnavailableTelemetrySource(unavailableReason));

        services.AddSingleton(provider =>
        {
            var settings = provider.GetRequiredService<SettingsStore>();

            return new SensorHub(
                provider.GetRequiredService<ITelemetrySource>(),
                provider.GetRequiredService<DemandRegistry>(),
                provider.GetRequiredService<IBridgeEventPublisher>(),
                () => settings.Current.Sensors,
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<SensorHub>>());
        });

        services.TryAddSingleton<ICaptureSensorLog>(provider => new CaptureSensorLog(
            provider.GetRequiredService<SensorHub>,
            provider.GetRequiredService<DemandRegistry>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<CaptureSensorLog>>()));

        services.AddSingleton<ICapabilitySource, TelemetryCapabilities>();
        services.AddScoped<RecordSensorStatistics>();

        return services;
    }
}
