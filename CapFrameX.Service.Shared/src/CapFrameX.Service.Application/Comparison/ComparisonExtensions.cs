using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CapFrameX.Service.Application.Comparison;

/// <summary>
/// Registers the saved comparison sets with a composition root.
/// </summary>
public static class ComparisonExtensions
{
    /// <summary>Registers the sets; they need the database and the event stream the API brings.</summary>
    /// <param name="services">The host's service collection.</param>
    public static IServiceCollection AddCapFrameXComparisons(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ComparisonSets>();

        return services;
    }
}
