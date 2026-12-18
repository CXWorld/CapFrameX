using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>Shows the overlay again that was active when the service ended.</summary>
/// <remarks>Without one nothing of the overlay is created, as before.</remarks>
internal sealed class OverlayRestore(OverlaySelection selection, IServiceProvider services, ILogger<OverlayRestore> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The host starts its services one after the other; what follows may look for sensors.
        await Task.Yield();

        if (selection.Read().ProfileId is not { Length: > 0 })
        {
            return;
        }

        try
        {
            await services.GetRequiredService<OverlayCoordinator>().RestoreAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The service ends before it was through.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            logger.LogWarning(exception, "Overlay: the design that was active last could not be shown again.");
        }
    }
}
