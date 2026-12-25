using System.Diagnostics;
using System.Runtime.InteropServices;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Platform.Lifecycle;
using Microsoft.Win32.TaskScheduler;

namespace CapFrameX.Service.Windows.Platform.Tests.Lifecycle;

/// <summary>
/// The task that starts the service as administrator without a question. Its definition is made and read, and what is registered
/// goes to a list: no test registers anything.
/// </summary>
public sealed class ServiceTaskTests : IDisposable
{
    private const string User = @"PC\User";
    private const string Starter = @"C:\Program Files\CapFrameX\service\CapFrameX.Service.Start.exe";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("CfxServiceTask_");
    private readonly Tasks _tasks = new();
    private string? _finding;

    public ServiceTaskTests()
    {
        File.WriteAllText(Path.Combine(_folder.FullName, ServiceTask.ProgramName), string.Empty);
        File.WriteAllText(Own, string.Empty);
    }

    public void Dispose() => _folder.Delete(recursive: true);

    private string Own => Path.Combine(_folder.FullName, ServiceTask.StarterName);

    private ServiceTask Task() => new(_folder.FullName, User, _tasks, folder => folder, _ => _finding);

    private static T Describe<T>(bool atLogon, Func<TaskDefinition, TaskService, T> read)
    {
        using var service = new TaskService();
        using var definition = service.NewTask();
        ServiceTask.Describe(definition, Starter, User, atLogon);

        return read(definition, service);
    }

    [Fact]
    public void It_runs_elevated_for_the_user_at_normal_priority_and_without_an_end()
    {
        Describe(atLogon: false, (definition, service) =>
        {
            // What a new task has, and PresentMon inherited in 1.9: below normal, and an end after three days.
            using var fresh = service.NewTask();
            Assert.Equal(ProcessPriorityClass.BelowNormal, fresh.Settings.Priority);
            Assert.Equal(TimeSpan.FromHours(72), fresh.Settings.ExecutionTimeLimit);

            Assert.Contains("<Priority>5</Priority>", definition.XmlText);
            Assert.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>", definition.XmlText);
            Assert.Equal(TaskRunLevel.Highest, definition.Principal.RunLevel);
            Assert.Equal(TaskLogonType.InteractiveToken, definition.Principal.LogonType);
            Assert.Equal(User, definition.Principal.UserId);
            Assert.False(definition.Settings.DisallowStartIfOnBatteries);
            Assert.False(definition.Settings.StopIfGoingOnBatteries);
            Assert.False(definition.Settings.RunOnlyIfIdle);
            Assert.False(definition.Settings.RunOnlyIfNetworkAvailable);

            return true;
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void It_always_starts_on_demand_and_at_logon_only_if_that_is_chosen(bool atLogon)
    {
        Describe(atLogon, (definition, _) =>
        {
            Assert.True(definition.Settings.AllowDemandStart);
            Assert.True(definition.Settings.Enabled);
            Assert.Equal(TaskInstancesPolicy.IgnoreNew, definition.Settings.MultipleInstances);

            if (atLogon)
            {
                var trigger = Assert.IsType<LogonTrigger>(Assert.Single(definition.Triggers));
                Assert.Equal(User, trigger.UserId);
                Assert.Equal(TimeSpan.FromSeconds(20), trigger.Delay);
            }
            else
            {
                Assert.Empty(definition.Triggers);
            }

            return true;
        });
    }

    [Fact]
    public void It_runs_the_starter_by_a_path_nobody_can_bend_and_tells_it_nothing()
    {
        Describe(atLogon: false, (definition, _) =>
        {
            var action = Assert.IsType<ExecAction>(Assert.Single(definition.Actions));

            // A variable in it would be filled in from the user's environment, which any program can change.
            Assert.Equal(Starter, action.Path);
            Assert.True(string.IsNullOrEmpty(action.Arguments));
            Assert.Equal(Path.GetDirectoryName(Starter), action.WorkingDirectory);
            Assert.Equal(Starter, ServiceTask.StarterOf(action.Path));

            return true;
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"C:\Windows\System32\conhost.exe")]
    [InlineData(@"C:\Program Files\CapFrameX\service\CapFrameX.Service.Windows.exe")]
    public void A_task_of_that_name_that_is_not_ours_is_recognised(string? path) => Assert.Null(ServiceTask.StarterOf(path));

    [Fact]
    public void Nothing_is_registered_from_a_folder_somebody_else_can_change()
    {
        _finding = "PC\\User can change 'C:\\Users\\User\\CapFrameX'";
        var task = Task();

        Assert.False(task.Availability.IsAvailable);
        Assert.Contains(_finding, task.Availability.Reason);
        Assert.Equal(task.Availability.Reason, Assert.Throws<InvalidOperationException>(() => task.Register()).Message);
        Assert.Throws<InvalidOperationException>(() => task.SetAtLogon(true));
        Assert.Empty(_tasks.Calls);
    }

    [Fact]
    public void The_folder_is_looked_at_again_when_it_counts()
    {
        var task = Task();
        Assert.True(task.Availability.IsAvailable);

        // Opened up since then.
        _finding = "PC\\User can change it";

        Assert.Throws<InvalidOperationException>(() => task.Register());
        Assert.False(task.Availability.IsAvailable);
        Assert.Empty(_tasks.Calls);
    }

    [Fact]
    public void Without_the_program_its_starter_or_a_fixed_drive_there_is_nothing_to_register()
    {
        File.Delete(Own);
        Assert.Contains($"There is no {ServiceTask.StarterName}", Task().Availability.Reason);
        Assert.Contains(ServiceTask.StarterName, Assert.Throws<InvalidOperationException>(() => Task().Register()).Message);
        Assert.Empty(_tasks.Calls);

        File.WriteAllText(Own, string.Empty);
        Assert.True(Task().Availability.IsAvailable);
        File.Delete(Path.Combine(_folder.FullName, ServiceTask.ProgramName));
        Assert.Contains($"There is no {ServiceTask.ProgramName}", Task().Availability.Reason);

        Assert.Contains("fixed drive", new ServiceTask(_folder.FullName, User, _tasks, _ => null, _ => null).Availability.Reason);
    }

    [Fact]
    public void Registering_is_on_demand_at_first_and_keeps_what_the_user_chose_later()
    {
        var task = Task();

        task.Register();
        Assert.False(task.AtLogon);

        task.SetAtLogon(true);
        Assert.True(task.AtLogon);

        // An update registers it anew.
        task.Register();
        Assert.True(task.AtLogon);

        task.SetAtLogon(false);
        Assert.False(task.AtLogon);
        Assert.Equal([$"register {Own} {User} False", $"register {Own} {User} True", $"register {Own} {User} True", $"register {Own} {User} False"], _tasks.Calls);

        // It still starts on demand; off is not gone.
        Assert.NotNull(_tasks.Task);
    }

    [Fact]
    public void Switching_it_off_works_from_a_folder_it_should_never_have_been_registered_in()
    {
        _tasks.Task = new RegisteredTask(Own, AtLogon: true);
        _finding = "PC\\User can change it";

        Task().SetAtLogon(false);

        Assert.Null(_tasks.Task);
    }

    [Fact]
    public void Switching_off_what_is_not_on_does_nothing()
    {
        Task().SetAtLogon(false);

        Assert.Empty(_tasks.Calls);
    }

    [Theory]
    [InlineData(@"D:\Another\CapFrameX.Service.Start.exe", "D:\\Another")]
    [InlineData(null, "not CapFrameX's")]
    public void The_task_of_another_installation_is_left_alone(string? starter, string named)
    {
        _tasks.Task = new RegisteredTask(starter, AtLogon: true);
        var task = Task();

        Assert.False(task.AtLogon);
        Assert.False(task.Remove());
        Assert.Contains(named, Assert.Throws<InvalidOperationException>(() => task.SetAtLogon(true)).Message);
        Assert.Empty(_tasks.Calls);
    }

    [Fact]
    public void What_the_Task_Scheduler_refuses_is_a_reason_and_no_crash()
    {
        _tasks.Error = new COMException("The service is not running.");
        var task = Task();

        Assert.Contains("The service is not running.", Assert.Throws<InvalidOperationException>(() => task.Register()).Message);

        using var window = new ServiceWindow(() => { });
        Assert.False(new WindowsLifecycle(window, task, AppContext.BaseDirectory).StartsWithSystem);
    }

    [Theory]
    [InlineData("--register-task", ServiceExitCode.Ok, "register False", "does not start")]
    [InlineData("--register-task --autostart=on", ServiceExitCode.Ok, "register True", "it starts")]
    [InlineData("--register-task --autostart=off", ServiceExitCode.Ok, "register False", "does not start")]
    [InlineData("--remove-task", ServiceExitCode.Ok, null, "There is no task")]
    [InlineData("--background --no-tray-icon", null, null, "")]
    public void The_switches_of_the_program_do_it_for_the_installer(string arguments, int? code, string? call, string says)
    {
        using var output = new StringWriter();

        Assert.Equal(code, ServiceSwitches.Parse(arguments.Split(' ')).RunTaskCommand(Task(), output, output));

        Assert.Equal(call, _tasks.Calls.SingleOrDefault()?.Replace($"{Own} {User} ", string.Empty));
        Assert.Contains(says, output.ToString());
    }

    [Theory]
    [InlineData("--register-task --open-window", true)]
    [InlineData("--register-task --autostart=on --open-window", true)]
    [InlineData("--register-task", false)]
    [InlineData("--remove-task --open-window", false)]
    [InlineData("--open-window", false)]
    public void The_window_is_opened_once_the_task_is_there_that_starts_its_service(string arguments, bool opens)
    {
        using var output = new StringWriter();
        var opened = new List<string?>();

        ServiceSwitches.Parse(arguments.Split(' ')).RunTaskCommand(Task(), output, output, () => opened.Add(_tasks.Calls.SingleOrDefault()));

        Assert.Equal(opens ? 1 : 0, opened.Count);
        Assert.All(opened, call => Assert.Contains("register", call));
    }

    [Fact]
    public void A_window_that_does_not_open_does_not_undo_the_rest()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var switches = ServiceSwitches.Parse(["--register-task", "--open-window"]);

        Assert.Equal(ServiceExitCode.Ok, switches.RunTaskCommand(Task(), output, error, () => throw new InvalidOperationException("No Explorer.")));
        Assert.Contains("No Explorer.", error.ToString());

        // Without its task the window says what is wrong and offers to repair it.
        _finding = "PC\\User can change it";
        var opened = 0;
        Assert.Equal(ServiceExitCode.AutostartRefused, switches.RunTaskCommand(Task(), output, error, () => opened++));
        Assert.Equal(1, opened);
    }

    [Fact]
    public void The_switches_say_why_not_and_remove_what_is_there()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        _finding = "PC\\User can change it";

        Assert.Equal(ServiceExitCode.AutostartRefused, ServiceSwitches.Parse(["--register-task"]).RunTaskCommand(Task(), output, error));
        Assert.Contains("PC\\User can change it", error.ToString());

        _tasks.Task = new RegisteredTask(Own, AtLogon: false);
        Assert.Equal(ServiceExitCode.Ok, ServiceSwitches.Parse(["--remove-task"]).RunTaskCommand(Task(), output, error));
        Assert.Contains("is removed", output.ToString());
        Assert.Null(_tasks.Task);
    }

    [Fact]
    public void What_is_not_ours_goes_to_the_web_host()
    {
        var switches = ServiceSwitches.Parse(["--background", "--Logging:LogLevel:Default=Debug", "--no-tray-icon"]);

        Assert.True(switches.Background);
        Assert.False(switches.TrayIcon);
        Assert.Equal(["--Logging:LogLevel:Default=Debug"], switches.Rest);
        Assert.True(ServiceSwitches.Parse([]).TrayIcon);
    }

    private sealed class Tasks : ITaskStore
    {
        public List<string> Calls { get; } = [];

        public RegisteredTask? Task { get; set; }

        public Exception? Error { get; set; }

        public RegisteredTask? Find() => Error is null ? Task : throw Error;

        public void Register(string starter, string user, bool atLogon)
        {
            Calls.Add($"register {starter} {user} {atLogon}");
            Task = new RegisteredTask(starter, atLogon);
        }

        public void Remove()
        {
            Calls.Add("remove");
            Task = null;
        }
    }
}
