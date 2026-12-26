using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Updates;

/// <summary>Registers the updates.</summary>
public static class UpdateExtensions
{
    /// <summary>Registers them for a host that has registered its <see cref="IUpdateInstaller"/>, or has none.</summary>
    /// <param name="services">The host's service collection.</param>
    public static IServiceCollection AddCapFrameXUpdates(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IUpdateInstaller, NoUpdateInstaller>();
        services.TryAddSingleton(provider => new AppUpdates(
            provider.GetRequiredService<IUpdateInstaller>(),
            provider.GetRequiredService<SettingsStore>(),
            provider.GetRequiredService<IBridgeEventPublisher>(),
            provider.GetRequiredService<ILogger<AppUpdates>>(),
            () => provider.GetService<CaptureOrchestrator>()?.Status.State is CaptureStates.Delay or CaptureStates.Capturing or CaptureStates.Processing
                ? "A capture is running. The update can be installed once it is stored."
                : null));
        services.AddHostedService<UpdateWatch>();

        return services;
    }
}
