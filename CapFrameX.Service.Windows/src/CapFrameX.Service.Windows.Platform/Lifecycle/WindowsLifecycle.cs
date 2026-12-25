using System.Runtime.Versioning;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Windows.Platform.Lifecycle;

/// <summary>Started by the Task Scheduler, seen in the notification area, its window opened by the Explorer.</summary>
/// <param name="window">The service's window, whose thread carries the icon.</param>
/// <param name="task">The service's scheduled task.</param>
/// <param name="folder">The folder the service runs from: above it lies the program with the window.</param>
/// <param name="logger">Records what becomes of it.</param>
[SupportedOSPlatform("windows")]
public sealed class WindowsLifecycle(ServiceWindow window, ServiceTask task, string folder, ILogger<WindowsLifecycle>? logger = null) : IPlatformLifecycle
{
    private readonly DesktopProgram _program = new(folder, new DesktopExplorer());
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
    public PlatformAvailability Window => _program.Availability;

    /// <summary>Opens the window of an installation whose service does not run yet. It starts that.</summary>
    /// <param name="folder">The folder of its service.</param>
    /// <exception cref="InvalidOperationException">Nothing was started; the message says why.</exception>
    public static void OpenWindowOf(string folder) => new DesktopProgram(folder, new DesktopExplorer()).Open();

    /// <inheritdoc />
    public void OpenWindow()
    {
        _program.Open();
        _logger.LogInformation("The Explorer was asked to open the window.");
    }

    /// <inheritdoc />
    public IDisposable ShowTrayIcon(TrayMenu menu) => new TrayIcon(window, menu, new Taskbar(), _logger);
}
