using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Linux.Platform;

/// <summary>
/// What a Linux desktop does for the service so far: nothing, and it says so. Starting with the login takes a unit of the user's
/// systemd, which a package brings, and the icon a StatusNotifierItem (Linux plan, section 5).
/// </summary>
public sealed class LinuxLifecycle : IPlatformLifecycle
{
    /// <inheritdoc />
    public PlatformAvailability Autostart { get; } =
        PlatformAvailability.Unavailable("Starting with the login comes with CapFrameX's package for Linux, which there is none of yet.");

    /// <inheritdoc />
    public bool StartsWithSystem => false;

    /// <inheritdoc />
    public void SetAutostart(bool enabled)
    {
        if (enabled)
        {
            throw new InvalidOperationException(Autostart.Reason);
        }
    }

    /// <inheritdoc />
    public PlatformAvailability Window { get; } = PlatformAvailability.Unavailable("CapFrameX has no window of its own on Linux yet.");

    /// <inheritdoc />
    public void OpenWindow() => throw new InvalidOperationException(Window.Reason);

    /// <inheritdoc />
    public IDisposable? ShowTrayIcon(TrayMenu menu) => null;
}
