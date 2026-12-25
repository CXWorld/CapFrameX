using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Records;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CapFrameX.Service.Application.Aggregation;

/// <summary>Registers the aggregation of saved captures with a composition root.</summary>
public static class AggregationExtensions
{
    /// <summary>
    /// Registers the aggregation. Call it after the analysis and the record index, whose services it
    /// uses.
    /// </summary>
    /// <remarks>
    /// The recorder is registered as itself, not as the capture's writer: an aggregate goes into the
    /// database, whatever writer a host gives the capture, and on a host that cannot capture at all.
    /// </remarks>
    /// <param name="services">The host's service collection.</param>
    public static IServiceCollection AddCapFrameXAggregation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<RecordFileWriter>();
        services.TryAddSingleton<LegacyCaptureRecordWriter>();
        services.TryAddSingleton<CaptureRecorder>();
        services.AddScoped<AggregationService>();

        return services;
    }
}
