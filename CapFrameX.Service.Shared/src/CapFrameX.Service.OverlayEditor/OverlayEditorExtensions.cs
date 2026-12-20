using CapFrameX.Service.Application.Overlay;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.OverlayEditor;

/// <summary>Registers the editor of overlay designs with a composition root.</summary>
public static class OverlayEditorExtensions
{
    /// <summary>Whether this build has the editor. One made without CapFrameX.OSD has not.</summary>
#if OVERLAY_DESIGN_MODEL
    public static bool IsBuiltIn => true;
#else
    public static bool IsBuiltIn => false;
#endif

    /// <summary>Registers the editor, where this build has one. The overlay itself is registered by its own extension.</summary>
    /// <param name="services">The host's service collection.</param>
    public static IServiceCollection AddCapFrameXOverlayEditor(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

#if OVERLAY_DESIGN_MODEL
        services.AddSingleton<IOverlayEditor, OverlayEditorSessions>();
        services.AddSingleton<IOverlayCoreLayout, CoreLayout>();
#endif

        return services;
    }
}
