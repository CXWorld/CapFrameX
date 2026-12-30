using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using WixToolset.Dtf.WindowsInstaller;

namespace CapFrameX.Setup.Actions;

/// <summary>
/// The steps of the setup that Windows Installer has no table for. When each of them runs is in <c>Package.wxs</c>.
/// </summary>
/// <remarks>
/// Only what cannot be done otherwise is deferred and runs as the system. Nothing here touches a file of the user's: the setup is an
/// administrator, and a link in one of his folders would lead it elsewhere (Windows service plan 4, rule 9).
/// </remarks>
public static class SetupActions
{
    private const string Installed = "INSTALLFOLDER";
    private const string Earlier = "CFXEARLIERFOLDERS";
    private const string Chosen = "CFXAUTOSTART";
    private const string Own = "CFXOWNPERMISSIONS";

    /// <summary>Before anything is changed: whether the folder will do, where 1.x is, and whether it starts with Windows.</summary>
    [CustomAction]
    public static ActionResult LookAround(Session session) => Do(session, nameof(LookAround), () =>
    {
        var folder = session[Installed];
        using var machine64 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var machine32 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);

        // "|" cannot be in a path. A trial has nothing to do with the CapFrameX that is there, and must not end it either.
        var trial = session["CFXTRIAL"] == "1";
        session[Earlier] = trial ? string.Empty : string.Join("|", Folders.OfEarlierVersions(machine64, machine32));

        try
        {
            session[Chosen] = Autostart.Chosen(new WindowsScheduler(), Leftovers.HasRunEntry(machine32), trial) switch
            {
                true => "on",
                false => "off",
                _ => string.Empty,
            };
        }
        catch (InvalidOperationException exception)
        {
            // CapFrameX does not start with Windows then, until the user says so in its settings.
            session.Log(exception.Message);
        }

        session[Own] = Folders.IsAmongPrograms(folder) ? string.Empty : "1";
        session.Log($"CapFrameX goes to '{folder}'. Earlier: '{session[Earlier]}'. Starts with Windows: '{session[Chosen]}'.");

        return ActionResult.Success;
    });

    /// <summary>Whether CapFrameX can go into the folder the user chose.</summary>
    [CustomAction]
    public static ActionResult CheckFolder(Session session) => Do(session, nameof(CheckFolder), () =>
    {
        if (Folders.WhyNot(session[Installed]) is not { } reason)
        {
            return ActionResult.Success;
        }

        session.Log(reason);
        Say(session, reason, MessageIcon.Error, MessageButtons.OK);

        return ActionResult.Failure;
    });

    /// <summary>Ends what runs of CapFrameX, so that its files can be replaced.</summary>
    [CustomAction]
    public static ActionResult EndCapFrameX(Session session) => Do(session, nameof(EndCapFrameX), () =>
    {
        var folders = FoldersOf(session[Installed], session[Earlier]);

        if (folders.Count == 0)
        {
            return ActionResult.Success;
        }

        for (; ; )
        {
            var running = RunningPrograms.Of(folders);

            try
            {
                if (running.Count == 0)
                {
                    return ActionResult.Success;
                }

                session.Log($"Running: {string.Join(", ", running.Select(program => $"{program.ProcessName} ({program.Id})"))}");

                if (running.Any(program => string.Equals(Path.GetFileName(RunningPrograms.PathOf(program.Id)), RunningPrograms.Service, StringComparison.OrdinalIgnoreCase)))
                {
                    RunningPrograms.AskService(
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CapFrameX", "run"), session.Log);

                    // Up to 4.8 s for a capture, and its window a second later.
                    running = RunningPrograms.StillThere(running, TimeSpan.FromSeconds(12));
                }

                foreach (var program in running)
                {
                    RunningPrograms.AskWindows(program);
                }

                running = RunningPrograms.StillThere(running, TimeSpan.FromSeconds(10));

                if (running.Count == 0)
                {
                    return ActionResult.Success;
                }

                // 1.x may have asked whether to save an overlay. That is not for the setup to answer.
                switch (Say(session, "CapFrameX is still open. Please close it, and click Retry.", MessageIcon.Warning, MessageButtons.RetryCancel))
                {
                    case MessageResult.Retry:
                        continue;
                    case MessageResult.Cancel:
                        return ActionResult.UserExit;
                    default:
                        // Nobody is there to be asked: a silent setup.
                        RunningPrograms.End(running, session.Log);
                        RunningPrograms.StillThere(running, TimeSpan.FromSeconds(5));

                        return ActionResult.Success;
                }
            }
            finally
            {
                foreach (var program in running)
                {
                    program.Dispose();
                }
            }
        }
    });

    /// <summary>Gives a folder the user chose himself the permissions a program of an administrator needs. Runs as the system.</summary>
    [CustomAction]
    public static ActionResult OwnFolder(Session session) => Do(session, nameof(OwnFolder), () =>
    {
        Folders.Own(session.CustomActionData["folder"]);

        return ActionResult.Success;
    });

    /// <summary>
    /// Takes every registration of our Vulkan layer away, before this version writes its own. Runs as the system.
    /// </summary>
    [CustomAction]
    public static ActionResult RemoveLayers(Session session) => Do(session, nameof(RemoveLayers), () =>
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            Leftovers.RemoveLayers(machine, session.Log);
        }

        return ActionResult.Success;
    }, mayFail: true);

    /// <summary>
    /// Takes away how 1.x started with Windows, and its sign-in, once this version is in its place. Runs as the system.
    /// </summary>
    [CustomAction]
    public static ActionResult RemoveEarlierAutostart(Session session) => Do(session, nameof(RemoveEarlierAutostart), () =>
    {
        using var machine32 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        Leftovers.RemoveRunEntry(machine32, session.Log);
        var installed = session.CustomActionData["folder"];
        var folders = FoldersOf(installed, session.CustomActionData["earlier"]);
        Autostart.RemoveEarlier(new WindowsScheduler(), folders, File.Exists, session.Log);

        // The folder of this version has its permissions from Windows or from OwnFolder.
        Leftovers.RemoveSignIn(folders, folder => Folders.IsAmongPrograms(folder) || Folders.IsWithin(folder, installed), session.Log);

        return ActionResult.Success;
    }, mayFail: true);

    /// <summary>Takes the service's task away, with the service. Runs as the system.</summary>
    [CustomAction]
    public static ActionResult RemoveServiceTask(Session session) => Do(session, nameof(RemoveServiceTask), () =>
    {
        Autostart.RemoveService(new WindowsScheduler(), session.CustomActionData["folder"], session.Log);

        return ActionResult.Success;
    }, mayFail: true);

    /// <summary>Takes away what waits of updates CapFrameX has fetched. Runs as the system.</summary>
    [CustomAction]
    public static ActionResult RemoveUpdates(Session session) => Do(session, nameof(RemoveUpdates), () =>
    {
        Folders.RemoveUpdates(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), session.Log);

        return ActionResult.Success;
    }, mayFail: true);

    /// <summary>What 1.x left in the user's part of the registry. Runs as the user.</summary>
    [CustomAction]
    public static ActionResult RemoveEarlierOfUser(Session session) => Do(session, nameof(RemoveEarlierOfUser), () =>
    {
        using var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
        Leftovers.RemoveLayers(user, session.Log);

        if (Leftovers.RemoveLoggingVariables(user, session.Log))
        {
            // So that programs started from now on do not get them any more.
            SendMessageTimeout(new IntPtr(0xffff), 0x001A, UIntPtr.Zero, "Environment", 0x0002, 1000, out _);
        }

        return ActionResult.Success;
    }, mayFail: true);

    /// <summary>
    /// Has the service register its scheduled task. Runs as the user, whose task it is, and with the rights he gave the setup.
    /// </summary>
    /// <remarks>
    /// After everything else, and no reason to fail: without its task CapFrameX says so at its start and offers to register it.
    /// </remarks>
    [CustomAction]
    public static ActionResult RegisterServiceTask(Session session) => Do(session, nameof(RegisterServiceTask), () =>
    {
        var chosen = session[Chosen];
        var start = new ProcessStartInfo(Path.Combine(session[Installed], "service", RunningPrograms.Service))
        {
            Arguments = Autostart.RegisterArguments(chosen, session["CFXSTART"]),

            // Where the setup has no administrator rights itself, since only its package was opened, Windows asks for them here.
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        using var service = Process.Start(start);

        if (service is null || !service.WaitForExit(60_000))
        {
            session.Log("The service did not say whether it registered its task.");
        }
        else
        {
            session.Log($"'{Path.GetFileName(start.FileName)} {start.Arguments}' ended with {service.ExitCode}.");
        }

        return ActionResult.Success;
    }, mayFail: true);

    private static IReadOnlyList<string> FoldersOf(string installed, string earlier) =>
        earlier.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries)
            .Append(installed)
            .Where(folder => folder.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static MessageResult Say(Session session, string text, MessageIcon icon, MessageButtons buttons)
    {
        // The brackets of a path would be taken for a property.
        using var said = new Record(1) { FormatString = "[1]" };
        said[1] = text;

        return session.Message((InstallMessage)((int)InstallMessage.User | (int)icon | (int)buttons), said);
    }

    private static ActionResult Do(Session session, string name, Func<ActionResult> step, bool mayFail = false)
    {
        session.Log($"CapFrameX: {name}");

        try
        {
            return step();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            session.Log($"CapFrameX: {name} failed: {exception}");

            return mayFail ? ActionResult.Success : ActionResult.Failure;
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, UIntPtr w, string l, uint flags, uint timeout, out UIntPtr result);
}
