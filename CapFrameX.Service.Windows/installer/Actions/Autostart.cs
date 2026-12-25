using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.TaskScheduler;

namespace CapFrameX.Setup.Actions;

/// <summary>A scheduled task, as far as it matters here.</summary>
/// <param name="Name">Its name in the root folder of the Task Scheduler.</param>
/// <param name="Program">What it starts; <c>null</c> where that is no program.</param>
/// <param name="AtLogon">Whether it does so when the user logs on.</param>
internal sealed record ScheduledProgram(string Name, string? Program, bool AtLogon);

/// <summary>The Task Scheduler.</summary>
internal interface IScheduler
{
    /// <summary>A task of the root folder; <c>null</c> where there is none.</summary>
    ScheduledProgram? Find(string name);

    /// <summary>Removes it.</summary>
    void Remove(string name);
}

/// <summary>
/// Whether CapFrameX starts with Windows: by the task of 1.x, which starts the application, or by the one of 2.0, which starts the service.
/// </summary>
internal static class Autostart
{
    /// <summary>The task of 1.x.</summary>
    public const string EarlierTask = "CapFrameX";

    /// <summary>The task of 2.0 (<c>ServiceTask</c> of the service).</summary>
    public const string ServiceTask = "CapFrameX Service";

    /// <summary>What the user had chosen, before anything of it is removed.</summary>
    /// <param name="scheduler">The Task Scheduler.</param>
    /// <param name="runEntry">Whether there is the entry of the versions before the task.</param>
    /// <param name="trial">A trial beside 1.x: what that one does says nothing about it.</param>
    /// <returns><c>true</c> or <c>false</c>; <c>null</c> where CapFrameX was not here before, so that nobody has chosen yet.</returns>
    public static bool? Chosen(IScheduler scheduler, bool runEntry, bool trial = false)
    {
        if (scheduler.Find(ServiceTask) is { } service)
        {
            return service.AtLogon;
        }

        return !trial && (scheduler.Find(EarlierTask) is { AtLogon: true } || runEntry) ? true : null;
    }

    /// <summary>
    /// Removes the task of 1.x, if it is of the version that was replaced.
    /// </summary>
    /// <remarks>
    /// It has to go: the desktop program of 2.0 has the same name and may lie in the same folder, and would be started as administrator by it.
    /// The one of a portable copy somewhere else is left alone.
    /// </remarks>
    /// <param name="scheduler">The Task Scheduler.</param>
    /// <param name="folders">Where 1.x was, and where CapFrameX is now.</param>
    /// <param name="exists">Whether there is a file.</param>
    /// <param name="log">Hears what was done.</param>
    public static void RemoveEarlier(IScheduler scheduler, IReadOnlyList<string> folders, Func<string, bool> exists, Action<string> log)
    {
        if (scheduler.Find(EarlierTask) is not { Program: { } program })
        {
            return;
        }

        program = Environment.ExpandEnvironmentVariables(program).Trim('"');

        if (!folders.Any(folder => Folders.IsWithin(program, folder)) && exists(program))
        {
            log($"The task '{EarlierTask}' starts '{program}', which is another copy of CapFrameX. It stays.");

            return;
        }

        scheduler.Remove(EarlierTask);
        log($"Removed the task '{EarlierTask}', which started '{program}'.");
    }

    /// <summary>
    /// What the service is told once its files are there: whether it starts with Windows, where that is known, and to open the window, where CapFrameX
    /// runs this setup itself.
    /// </summary>
    /// <param name="autostart"><c>on</c>, <c>off</c> or nothing.</param>
    /// <param name="start">What the setup was called with.</param>
    public static string RegisterArguments(string autostart, string? start) =>
        "--register-task" + (autostart.Length > 0 ? $" --autostart={autostart}" : string.Empty) + (start == "1" ? " --open-window" : string.Empty);

    /// <summary>Removes the task of the service, if it is of this installation.</summary>
    /// <param name="scheduler">The Task Scheduler.</param>
    /// <param name="folder">Where CapFrameX is.</param>
    /// <param name="log">Hears what was done.</param>
    public static void RemoveService(IScheduler scheduler, string folder, Action<string> log)
    {
        if (scheduler.Find(ServiceTask) is { Program: { } program } && Folders.IsWithin(program.Trim('"'), folder))
        {
            scheduler.Remove(ServiceTask);
            log($"Removed the task '{ServiceTask}'.");
        }
    }
}

/// <summary>That of Windows.</summary>
internal sealed class WindowsScheduler : IScheduler
{
    /// <inheritdoc />
    public ScheduledProgram? Find(string name) =>
        Ask(service =>
        {
            using var task = service.GetTask(@"\" + name);

            return task is null
                ? null
                : new ScheduledProgram(
                    name,
                    task.Definition.Actions.OfType<ExecAction>().FirstOrDefault()?.Path,
                    task.Enabled && task.Definition.Triggers.OfType<LogonTrigger>().Any(trigger => trigger.Enabled));
        });

    /// <inheritdoc />
    public void Remove(string name) =>
        Ask<object?>(service =>
        {
            service.RootFolder.DeleteTask(name, exceptionOnNotExists: false);

            return null;
        });

    private static T Ask<T>(Func<TaskService, T> question)
    {
        try
        {
            using var service = new TaskService();

            return question(service);
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException or IOException or TSNotSupportedException)
        {
            throw new InvalidOperationException($"The Windows Task Scheduler refused: {exception.Message}", exception);
        }
    }
}
