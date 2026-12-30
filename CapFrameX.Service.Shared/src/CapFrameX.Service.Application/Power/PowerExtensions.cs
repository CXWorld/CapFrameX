using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Core.Capabilities;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Power;

/// <summary>Registers the power measurement.</summary>
public static class PowerExtensions
{
    /// <summary>Registers it. A host registers an <see cref="IPowerMeter"/> for every device it can speak to; without one the capability says so.</summary>
    /// <param name="services">The host's service collection.</param>
    public static IServiceCollection AddCapFrameXPower(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<PowerMeasurement>();
        services.AddSingleton<ICapabilitySource, PowerCapability>();
        services.AddHostedService<PowerAutostart>();

        return services;
    }
}

/// <summary>Whether this service can speak to power measurement devices. Whether one is connected is the page's matter.</summary>
/// <param name="power">The measurement.</param>
internal sealed class PowerCapability(PowerMeasurement power) : ICapabilitySource
{
    /// <inheritdoc />
    public IEnumerable<CapabilityDto> GetCapabilities()
    {
        var availability = power.Availability;

        yield return new CapabilityDto(
            CapabilityIds.Pmd,
            "Power measurement devices",
            availability.IsAvailable ? CapabilityStates.Available : CapabilityStates.Unavailable,
            "telemetry",
            availability.Reason);
    }
}

/// <summary>Begins to measure with the service, for whoever has set that.</summary>
/// <param name="power">The measurement.</param>
/// <param name="settings">Whether, and with which device.</param>
/// <param name="logger">Hears why it does not.</param>
internal sealed class PowerAutostart(PowerMeasurement power, SettingsStore settings, ILogger<PowerAutostart> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (settings.Current.Power is not { Automatic: true, Meter: { } meter } wanted)
        {
            return;
        }

        try
        {
            await power.StartAsync(meter, wanted.Port, stoppingToken);
        }
        catch (PowerMeterException exception)
        {
            // The page says it too.
            logger.LogInformation("No power is measured: {Reason}", exception.Message);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The service ends.
        }
    }
}
