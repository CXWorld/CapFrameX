using System.Runtime.Versioning;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Platform.Lifecycle;

/// <summary>What the service's program can be told on its command line.</summary>
/// <remarks>
/// The two about the task are for whoever installs and repairs, and the only way to register it besides the setting: the program
/// asks for administrator rights itself, so they need nothing but this program. Neither takes a path.
/// </remarks>
/// <param name="Background">Nobody looks at the console, so nothing is written to it.</param>
/// <param name="TrayIcon">Whether the icon is shown.</param>
/// <param name="RegisterTask">Register the task and end.</param>
/// <param name="RemoveTask">Remove the task and end.</param>
/// <param name="Autostart">With <paramref name="RegisterTask"/>: whether it starts the service at logon; else that stays as it was.</param>
/// <param name="OpenWindow">With <paramref name="RegisterTask"/>: open CapFrameX' window afterwards, with the user's rights.</param>
/// <param name="Rest">What is not ours, for the web host's configuration.</param>
public sealed record ServiceSwitches(
    bool Background, bool TrayIcon, bool RegisterTask, bool RemoveTask, bool? Autostart, bool OpenWindow, IReadOnlyList<string> Rest)
{
    /// <summary>Nobody looks at the console. The starter gives the service this and nothing else.</summary>
    public const string BackgroundSwitch = "--background";

    /// <summary>Registers the task for this program, or registers it anew after an update.</summary>
    public const string RegisterTaskSwitch = "--register-task";

    /// <summary>Removes the task, if it is this program's.</summary>
    public const string RemoveTaskSwitch = "--remove-task";

    /// <summary>With <see cref="RegisterTaskSwitch"/>: the service starts at logon as well.</summary>
    public const string AutostartOnSwitch = "--autostart=on";

    /// <summary>With <see cref="RegisterTaskSwitch"/>: it starts on demand only.</summary>
    public const string AutostartOffSwitch = "--autostart=off";

    /// <summary>With <see cref="RegisterTaskSwitch"/>: opens the window, at the end of an update that CapFrameX has run itself.</summary>
    public const string OpenWindowSwitch = "--open-window";

    /// <summary>Runs without the icon, for tests and measurements.</summary>
    public const string NoTrayIconSwitch = "--no-tray-icon";

    /// <summary>Reads the command line.</summary>
    /// <param name="arguments">Its arguments.</param>
    public static ServiceSwitches Parse(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        string[] ours = [BackgroundSwitch, NoTrayIconSwitch, RegisterTaskSwitch, RemoveTaskSwitch, AutostartOnSwitch, AutostartOffSwitch, OpenWindowSwitch];

        return new ServiceSwitches(
            arguments.Contains(BackgroundSwitch),
            !arguments.Contains(NoTrayIconSwitch),
            arguments.Contains(RegisterTaskSwitch),
            arguments.Contains(RemoveTaskSwitch),
            arguments.Contains(AutostartOnSwitch) ? true : arguments.Contains(AutostartOffSwitch) ? false : null,
            arguments.Contains(OpenWindowSwitch),
            [.. arguments.Where(argument => !ours.Contains(argument))]);
    }

    /// <summary>Does what the switches about the task say, if there is one.</summary>
    /// <param name="task">The task of this program.</param>
    /// <param name="output">Says what was done.</param>
    /// <param name="error">Says why not.</param>
    /// <param name="openWindow">Opens the window; one that does not open is no reason to call the rest a failure.</param>
    /// <returns>The exit code; <c>null</c> where the service is to start.</returns>
    [SupportedOSPlatform("windows")]
    public int? RunTaskCommand(ServiceTask task, TextWriter output, TextWriter error, Action? openWindow = null)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (!RegisterTask && !RemoveTask)
        {
            return null;
        }

        try
        {
            if (RemoveTask)
            {
                output.WriteLine(task.Remove()
                    ? $"The task \"{ServiceTask.Name}\" is removed."
                    : $"There is no task \"{ServiceTask.Name}\" of this installation.");
            }
            else
            {
                task.Register(Autostart);
                output.WriteLine($"The task \"{ServiceTask.Name}\" is registered. At logon it {(task.AtLogon ? "starts" : "does not start")} the service.");
            }

            return ServiceExitCode.Ok;
        }
        catch (InvalidOperationException exception)
        {
            error.WriteLine($"CapFrameX service: {exception.Message}");

            return ServiceExitCode.AutostartRefused;
        }
        finally
        {
            if (OpenWindow && !RemoveTask)
            {
                try
                {
                    openWindow?.Invoke();
                }
                catch (InvalidOperationException exception)
                {
                    error.WriteLine($"CapFrameX service: the window was not opened. {exception.Message}");
                }
            }
        }
    }
}
