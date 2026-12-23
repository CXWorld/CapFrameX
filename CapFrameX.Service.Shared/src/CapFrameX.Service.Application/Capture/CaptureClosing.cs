using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// Writes the capture that runs when the service ends - because the user ends it, or Windows the session - before anything it
/// needs is taken away: the frames, the sensors, the folder.
/// </summary>
/// <remarks>
/// <see cref="StoppingAsync"/> runs before any hosted service stops, whichever was registered first. The frame source would go
/// with the hotkeys otherwise, whose lease keeps it.
/// </remarks>
internal sealed class CaptureClosing(CaptureOrchestrator capture, ILogger<CaptureClosing> logger) : IHostedLifecycleService
{
    /// <inheritdoc />
    public async Task StoppingAsync(CancellationToken cancellationToken)
    {
        try
        {
            await capture.CloseAsync().WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("The running capture was not finished before the service had to end.");
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The rest has to end all the same.
            logger.LogWarning(exception, "The running capture could not be finished.");
        }
    }

    /// <inheritdoc />
    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
