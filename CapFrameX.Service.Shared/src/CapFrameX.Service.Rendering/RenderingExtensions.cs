using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Rendering;

/// <summary>Registers the preview renderer with a composition root.</summary>
public static class RenderingExtensions
{
    /// <summary>Registers the preview of overlay designs. Nothing is loaded before somebody asks for one.</summary>
    /// <param name="services">The host's service collection.</param>
    /// <param name="library">The file name of CapFrameX.OSD's scene core on the host's platform; it lies beside the service.</param>
    public static IServiceCollection AddCapFrameXOverlayPreview(this IServiceCollection services, string library)
    {
        ArgumentNullException.ThrowIfNull(services);

        return services.AddSingleton<IOverlayPreviewRenderer>(provider => new OverlayPreviewRenderer(
            Path.Combine(AppContext.BaseDirectory, library),
            logger: provider.GetService<ILogger<OverlayPreviewRenderer>>()));
    }
}
