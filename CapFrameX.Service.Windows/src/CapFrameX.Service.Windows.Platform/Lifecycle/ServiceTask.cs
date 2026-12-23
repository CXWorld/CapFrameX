using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using CapFrameX.Service.Core.Platform;
using Microsoft.Win32.TaskScheduler;

namespace CapFrameX.Service.Windows.Platform.Lifecycle;

/// <summary>The service's task as the Task Scheduler has it.</summary>
/// <param name="Starter">The starter it runs; <c>null</c> where the task is not one of ours.</param>
/// <param name="AtLogon">Whether it also starts it when the user logs on.</param>
internal sealed record RegisteredTask(string? Starter, bool AtLogon);

/// <summary>The Task Scheduler, which a test must not change.</summary>
internal interface ITaskStore
{
    /// <summary>The service's task, if there is one.</summary>
    RegisteredTask? Find();

    /// <summary>Registers it, in the place of one that is there.</summary>
    void Register(string starter, string user, bool atLogon);

    /// <summary>Removes it.</summary>
    void Remove();
}

/// <summary>
/// The scheduled task that starts the service with administrator rights and without a prompt: on demand always, at logon where the
/// user wants it (Windows service plan 2.2).
/// </summary>
/// <remarks>
/// <para>
/// It only ever starts the installation it is registered by. Neither the API nor the command line can name another.
/// </para>
/// <para>
/// What it runs is not the service but the starter beside it (<c>native/CapFrameX.Service.Start</c>). A task hands over the variables
/// of the user, and .NET takes from some of them what code it loads, before the service's first line. The starter gives the service an
/// environment built from what Windows says, no window, and passes on its exit code.
/// </para>
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class ServiceTask
{
    /// <summary>Its name in the root folder of the Task Scheduler.</summary>
    public const string Name = "CapFrameX Service";

    /// <summary>The file name of the service's program.</summary>
    public const string ProgramName = "CapFrameX.Service.Windows.exe";

    /// <summary>The file name of the program that starts it for the task. It knows the service's by itself.</summary>
    public const string StarterName = "CapFrameX.Service.Start.exe";

    /// <summary>
    /// Time between the logon and the start. Starting is most of what the service costs, and at logon everybody starts at once.
    /// 1.9 waits as long.
    /// </summary>
    internal static readonly TimeSpan LogonDelay = TimeSpan.FromSeconds(20);

    private readonly string _folder;
    private readonly string _user;
    private readonly ITaskStore _tasks;
    private readonly Func<string, string?> _locate;
    private readonly Func<string, string?> _whoElse;
    private readonly Lock _gate = new();
    private string? _refusal;
    private bool _judged;

    /// <summary>The task of the service in a folder.</summary>
    /// <param name="folder">The folder the service runs from.</param>
    public ServiceTask(string folder)
        : this(folder, WindowsIdentity.GetCurrent().Name, new TaskSchedulerStore(), ProgramFolder.Locate, ProgramFolder.WhoElseCanChange)
    {
    }

    internal ServiceTask(string folder, string user, ITaskStore tasks, Func<string, string?> locate, Func<string, string?> whoElse)
    {
        _folder = folder;
        _user = user;
        _tasks = tasks;
        _locate = locate;
        _whoElse = whoElse;
    }

    /// <summary>Whether the task can be registered for this installation, and why not.</summary>
    public PlatformAvailability Availability
    {
        get
        {
            lock (_gate)
            {
                if (!_judged)
                {
                    _refusal = Judge(out _);
                    _judged = true;
                }

                return _refusal is { } reason ? PlatformAvailability.Unavailable(reason) : PlatformAvailability.Available;
            }
        }
    }

    /// <summary>Whether Windows starts this service at logon.</summary>
    public bool AtLogon => Ask(_tasks.Find) is { AtLogon: true, Starter: { } starter } && IsOurs(starter);

    /// <summary>Registers the task, or registers it anew after an update.</summary>
    /// <param name="atLogon">Whether it starts the service at logon; left out, that stays as it was, and is off the first time.</param>
    /// <exception cref="InvalidOperationException">It must not be registered, or Windows refused; the message says why.</exception>
    public void Register(bool? atLogon = null)
    {
        lock (_gate)
        {
            // Asked anew: what was true at the last question need not be any more.
            if (Judge(out var starter) is { } refusal)
            {
                _refusal = refusal;
                _judged = true;

                throw new InvalidOperationException(refusal);
            }

            Do(() => _tasks.Register(starter!, _user, atLogon ?? _tasks.Find()?.AtLogon ?? false));
        }
    }

    /// <summary>Has Windows start this service at logon, or no longer.</summary>
    /// <param name="enabled">Whether it does.</param>
    /// <exception cref="InvalidOperationException">It must not, or Windows refused; the message says why.</exception>
    public void SetAtLogon(bool enabled)
    {
        if (Ask(_tasks.Find) is { Starter: var starter } && (starter is null || !IsOurs(starter)))
        {
            throw new InvalidOperationException(starter is null
                ? $"There is a task \"{Name}\" that is not CapFrameX's."
                : $"Windows already starts the CapFrameX in '{Path.GetDirectoryName(starter)}'.");
        }

        if (enabled)
        {
            Register(atLogon: true);
        }
        else if (AtLogon)
        {
            if (Availability.IsAvailable)
            {
                Register(atLogon: false);
            }
            else
            {
                // It should not have been there in the first place, and switching it off must always work.
                Remove();
            }
        }
    }

    /// <summary>Removes the task, if it is this installation's.</summary>
    /// <returns>Whether there was one to remove.</returns>
    /// <exception cref="InvalidOperationException">Windows refused; the message says why.</exception>
    public bool Remove()
    {
        if (Ask(_tasks.Find) is not { Starter: { } starter } || !IsOurs(starter))
        {
            return false;
        }

        Do(_tasks.Remove);

        return true;
    }

    /// <summary>Why the task must not be registered, or where the starter really is.</summary>
    private string? Judge(out string? starter)
    {
        starter = null;

        if (_locate(_folder) is not { } folder)
        {
            return "Windows can only start CapFrameX by itself from a fixed drive of this PC.";
        }

        if (new[] { ProgramName, StarterName }.FirstOrDefault(name => !File.Exists(Path.Combine(folder, name))) is { } missing)
        {
            return $"There is no {missing} in '{folder}', which Windows needs to start CapFrameX. Repair the installation.";
        }

        if (_whoElse(folder) is { } finding)
        {
            return "Windows can only start CapFrameX by itself from a folder that takes administrator rights to change, such as one in Program Files. "
                + $"Otherwise any program could take its place and run as administrator. Here, {finding}.";
        }

        starter = Path.Combine(folder, StarterName);

        return null;
    }

    private bool IsOurs(string starter) =>
        string.Equals(starter, Path.Combine(_locate(_folder) ?? _folder, StarterName), StringComparison.OrdinalIgnoreCase);

    private static void Do(System.Action action) => Ask<object?>(() =>
    {
        action();

        return null;
    });

    private static T Ask<T>(Func<T> question)
    {
        try
        {
            return question();
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException or IOException or TSNotSupportedException)
        {
            throw new InvalidOperationException($"The Windows Task Scheduler refused: {exception.Message}", exception);
        }
    }

    /// <summary>Describes the task. Registers nothing.</summary>
    /// <param name="definition">A new definition.</param>
    /// <param name="starter">The starter beside the service's program.</param>
    /// <param name="user">The user it runs as.</param>
    /// <param name="atLogon">Whether it starts the service at logon.</param>
    internal static void Describe(TaskDefinition definition, string starter, string user, bool atLogon)
    {
        definition.RegistrationInfo.Description =
            "Starts the CapFrameX service with administrator rights, which capturing frames and reading sensors need. "
            + "CapFrameX runs it when it is opened, and at logon if that is chosen in its settings.";

        definition.Principal.UserId = user;
        definition.Principal.LogonType = TaskLogonType.InteractiveToken;
        definition.Principal.RunLevel = TaskRunLevel.Highest;

        definition.Settings.AllowDemandStart = true;
        definition.Settings.MultipleInstances = TaskInstancesPolicy.IgnoreNew;
        definition.Settings.DisallowStartIfOnBatteries = false;
        definition.Settings.StopIfGoingOnBatteries = false;

        // What 1.9 learned (AutostartTask): a new task runs below normal, PresentMon with it, and under the load of a game both fall
        // behind; and it is ended after 72 hours.
        definition.Settings.Priority = ProcessPriorityClass.Normal;
        definition.Settings.ExecutionTimeLimit = TimeSpan.Zero;

        if (atLogon)
        {
            definition.Triggers.Add(new LogonTrigger { UserId = user, Delay = LogonDelay });
        }

        // By its full path, without a variable in it, and without arguments: the starter takes none.
        definition.Actions.Add(new ExecAction(starter, workingDirectory: Path.GetDirectoryName(starter)));
    }

    /// <summary>The starter a registered task runs, if it is a task of ours.</summary>
    internal static string? StarterOf(string? path) =>
        string.Equals(Path.GetFileName(path), StarterName, StringComparison.OrdinalIgnoreCase) ? path : null;

    /// <summary>The Task Scheduler of this PC.</summary>
    private sealed class TaskSchedulerStore : ITaskStore
    {
        public RegisteredTask? Find()
        {
            using var service = new TaskService();
            using var task = service.GetTask(@"\" + Name);

            if (task is null)
            {
                return null;
            }

            var action = task.Definition.Actions.OfType<ExecAction>().FirstOrDefault();

            return new RegisteredTask(
                StarterOf(action?.Path),
                task.Enabled && task.Definition.Triggers.OfType<LogonTrigger>().Any(trigger => trigger.Enabled));
        }

        public void Register(string starter, string user, bool atLogon)
        {
            using var service = new TaskService();
            using var definition = service.NewTask();

            Describe(definition, starter, user, atLogon);

            using var task = service.RootFolder.RegisterTaskDefinition(
                Name, definition, TaskCreation.CreateOrUpdate, user, null, TaskLogonType.InteractiveToken);
        }

        public void Remove()
        {
            using var service = new TaskService();
            service.RootFolder.DeleteTask(Name, exceptionOnNotExists: false);
        }
    }
}
