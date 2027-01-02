#nullable enable

using CapFrameX.Contracts.Overlay;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.OverlayAuthoring;

/// <summary>Registers the writing of overlay designs as documents.</summary>
public static class OverlayAuthoringExtensions
{
    /// <summary>Registers it, where this build has the designer's model. Without it there is none, and no tool for it.</summary>
    /// <param name="services">The host's service collection.</param>
    public static IServiceCollection AddCapFrameXOverlayAuthoring(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

#if OVERLAY_DESIGN_MODEL
        services.AddSingleton<IOverlayDesignAuthoringService, OverlayDesignAuthoring>();
#endif

        return services;
    }
}
