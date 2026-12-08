using CapFrameX.Service.Analysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CapFrameX.Service.Application.Report;

/// <summary>Registers the report with a composition root.</summary>
public static class ReportExtensions
{
    /// <summary>
    /// Registers what builds a report. It reads captures through the analysis and the sensors, so a
    /// host calls <c>AddCapFrameXAnalysis</c> and <c>AddCapFrameXTelemetry</c> as well.
    /// </summary>
    /// <param name="services">The host's service collection.</param>
    public static IServiceCollection AddCapFrameXReport(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<ReportStatistics>();
        services.TryAddSingleton<ReportBuilder>();

        return services;
    }
}
