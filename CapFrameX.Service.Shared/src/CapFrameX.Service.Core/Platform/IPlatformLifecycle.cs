namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// What a program that runs all day needs from the desktop it runs on: to be started with it, an icon to be
/// seen by, and to have its window opened. That there is only one of it needs no platform (<see cref="ServiceInstance"/>).
/// </summary>
/// <remarks>
/// All of it belongs to the service and not to the frontend, because capture and overlay go on with the window
/// closed (architecture plan 3). None of it may keep the service from starting: what a desktop cannot do is
/// reported with its reason.
/// </remarks>
public interface IPlatformLifecycle
{
    /// <summary>Whether this installation can be started with the system, and why not. May take a moment the first time.</summary>
    PlatformAvailability Autostart { get; }

    /// <summary>
    /// Whether the system starts it, as the system has it: there is no second place that could say
    /// something else.
    /// </summary>
    bool StartsWithSystem { get; }

    /// <summary>
    /// Has the system start this service, and only this one, with the user's login, or no longer.
    /// </summary>
    /// <param name="enabled">Whether it does.</param>
    /// <exception cref="InvalidOperationException">It cannot; the message says why, phrased for a user.</exception>
    void SetAutostart(bool enabled);

    /// <summary>Whether this installation has a window to open, and why not. Asked whenever the menu is looked at, so it is a quick answer.</summary>
    PlatformAvailability Window { get; }

    /// <summary>
    /// Opens the window, or brings the one that is open to the front. It runs with the rights of the user, whatever the service has.
    /// </summary>
    /// <exception cref="InvalidOperationException">Nothing was started; the message says why.</exception>
    void OpenWindow();

    /// <summary>Shows the service's icon until the returned handle is disposed.</summary>
    /// <param name="menu">What the icon says and offers.</param>
    /// <returns>The icon; <c>null</c> on a desktop that has no place for one.</returns>
    IDisposable? ShowTrayIcon(TrayMenu menu);
}
