using System.Runtime.Versioning;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Windows.Platform.Lifecycle;

/// <summary>Started by the Task Scheduler, seen in the notification area.</summary>
/// <param name="window">The service's window, whose thread carries the icon.</param>
/// <param name="task">The service's scheduled task.</param>
/// <param name="logger">Records what becomes of both.</param>
[SupportedOSPlatform("windows")]
public sealed class WindowsLifecycle(ServiceWindow window, ServiceTask task, ILogger<WindowsLifecycle>? logger = null) : IPlatformLifecycle
{
    private readonly ILogger _logger = logger ?? NullLogger<WindowsLifecycle>.Instance;

    /// <inheritdoc />
    public PlatformAvailability Autostart => task.Availability;

    /// <inheritdoc />
    public bool StartsWithSystem
    {
        get
        {
            try
            {
                return task.AtLogon;
            }
            catch (InvalidOperationException exception)
            {
                _logger.LogWarning("Autostart: {Problem}", exception.Message);

                return false;
            }
        }
    }

    /// <inheritdoc />
    public void SetAutostart(bool enabled)
    {
        task.SetAtLogon(enabled);
        _logger.LogInformation("Autostart: {State}.", enabled ? "on" : "off");
    }

    /// <inheritdoc />
    public IDisposable ShowTrayIcon(TrayMenu menu) => new TrayIcon(window, menu, new Taskbar(), _logger);
}
