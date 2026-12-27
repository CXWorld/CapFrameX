using CapFrameX.Service.Application.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CapFrameX.Service.Application.Crashes;

/// <summary>Registers the crash reports.</summary>
public static class CrashReportExtensions
{
    /// <summary>Registers them. The host writes them down (<see cref="CrashReports.Keep"/>).</summary>
    /// <param name="services">The host's service collection.</param>
    public static IServiceCollection AddCapFrameXCrashReports(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(_ => new ProjectServer());
        services.TryAddSingleton<CrashReports>();

        return services;
    }
}
