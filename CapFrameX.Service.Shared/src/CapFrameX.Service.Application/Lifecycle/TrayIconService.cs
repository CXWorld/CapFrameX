using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Lifecycle;

/// <summary>Shows the service's icon from its start to its end. A desktop without a place for one is no reason not to run.</summary>
internal sealed class TrayIconService(IPlatformLifecycle lifecycle, ServiceMenu menu, ILogger<TrayIconService> logger) : IHostedService
{
    private IDisposable? _icon;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            _icon = lifecycle.ShowTrayIcon(menu.Menu);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            logger.LogWarning(exception, "The tray icon cannot be shown.");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref _icon, null)?.Dispose();

        return Task.CompletedTask;
    }
}
