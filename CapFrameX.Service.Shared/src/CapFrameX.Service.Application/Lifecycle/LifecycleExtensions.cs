using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CapFrameX.Service.Application.Lifecycle;

/// <summary>Registers what makes the service a program that runs all day.</summary>
public static class LifecycleExtensions
{
    /// <summary>
    /// Registers the tray icon of a host that has registered its <see cref="IPlatformLifecycle"/>, the capture and the overlay.
    /// </summary>
    /// <param name="services">The host's service collection.</param>
    /// <param name="trayIcon">Whether it is shown; a test or a measurement runs without.</param>
    public static IServiceCollection AddCapFrameXLifecycle(this IServiceCollection services, bool trayIcon = true)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<OverlaySelection>();
        services.TryAddSingleton<ServiceMenu>();

        if (trayIcon)
        {
            services.AddHostedService<TrayIconService>();
        }

        return services;
    }
}
