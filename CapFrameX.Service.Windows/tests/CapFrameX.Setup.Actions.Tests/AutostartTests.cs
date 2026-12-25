using System.Collections.Generic;
using System.Linq;
using CapFrameX.Setup.Actions;

namespace CapFrameX.Setup.Actions.Tests;

/// <summary>That CapFrameX goes on starting with Windows where it did, and that the task of 1.x does not start 2.0.</summary>
public sealed class AutostartTests
{
    private const string Folder = @"C:\Program Files\CapFrameX\";

    private readonly Scheduler _tasks = new();
    private readonly List<string> _log = [];

    [Fact]
    public void Where_capframex_was_never_nobody_has_chosen() => Assert.Null(Autostart.Chosen(_tasks, runEntry: false));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_update_of_2_0_keeps_what_the_service_was_set_to(bool atLogon)
    {
        _tasks.Add(Autostart.ServiceTask, Folder + @"service\CapFrameX.Service.Start.exe", atLogon);

        // One of 1.x beside it, of a portable copy, says nothing about this one.
        _tasks.Add(Autostart.EarlierTask, @"D:\Portable\CapFrameX.exe", true);

        Assert.Equal(atLogon, Autostart.Chosen(_tasks, runEntry: false));
    }

    [Fact]
    public void Who_had_1_x_start_with_windows_gets_2_0_so()
    {
        Assert.True(Autostart.Chosen(_tasks, runEntry: true));

        _tasks.Add(Autostart.EarlierTask, Folder + "CapFrameX.exe", true);
        Assert.True(Autostart.Chosen(_tasks, runEntry: false));
    }

    [Fact]
    public void A_task_of_1_x_that_is_switched_off_is_no_wish()
    {
        _tasks.Add(Autostart.EarlierTask, Folder + "CapFrameX.exe", atLogon: false);

        Assert.Null(Autostart.Chosen(_tasks, runEntry: false));
    }

    [Fact]
    public void A_trial_asks_its_own_task_and_not_1_x()
    {
        _tasks.Add(Autostart.EarlierTask, Folder + "CapFrameX.exe", true);
        Assert.Null(Autostart.Chosen(_tasks, runEntry: true, trial: true));

        _tasks.Add(Autostart.ServiceTask, @"C:\Program Files\CapFrameX Setup Trial\service\CapFrameX.Service.Start.exe", true);
        Assert.True(Autostart.Chosen(_tasks, runEntry: false, trial: true));
    }

    [Theory]
    [InlineData(@"C:\Program Files\CapFrameX\CapFrameX.exe")]
    [InlineData(@"""C:\Program Files\CapFrameX\CapFrameX.exe""")]
    [InlineData(@"C:\Program Files (x86)\CapFrameX\CapFrameX.exe")]
    public void The_task_of_the_version_that_was_replaced_goes(string program)
    {
        _tasks.Add(Autostart.EarlierTask, program, true);

        // The file is there: it is the desktop program of 2.0 now.
        Autostart.RemoveEarlier(_tasks, [Folder, @"C:\Program Files (x86)\CapFrameX"], _ => true, _log.Add);

        Assert.Empty(_tasks.Names);
    }

    [Fact]
    public void One_whose_program_is_gone_goes_too()
    {
        _tasks.Add(Autostart.EarlierTask, @"D:\Gone\CapFrameX.exe", true);

        Autostart.RemoveEarlier(_tasks, [Folder], _ => false, _log.Add);

        Assert.Empty(_tasks.Names);
    }

    [Fact]
    public void One_of_a_portable_copy_stays_and_the_log_says_so()
    {
        _tasks.Add(Autostart.EarlierTask, @"D:\Portable\CapFrameX.exe", true);

        Autostart.RemoveEarlier(_tasks, [Folder], _ => true, _log.Add);

        Assert.Equal([Autostart.EarlierTask], _tasks.Names);
        Assert.Contains(@"D:\Portable\CapFrameX.exe", _log.Single());
    }

    [Fact]
    public void With_the_service_goes_its_own_task_and_not_that_of_another_copy()
    {
        _tasks.Add(Autostart.ServiceTask, @"D:\CapFrameX\service\CapFrameX.Service.Start.exe", true);

        Autostart.RemoveService(_tasks, Folder, _log.Add);
        Assert.Equal([Autostart.ServiceTask], _tasks.Names);

        Autostart.RemoveService(_tasks, @"D:\CapFrameX\", _log.Add);
        Assert.Empty(_tasks.Names);
    }

    [Fact]
    public void The_real_task_scheduler_says_that_there_is_none_of_a_name_nobody_uses()
    {
        Assert.Null(new WindowsScheduler().Find("cfx-setup-test-that-does-not-exist"));
    }

    private sealed class Scheduler : IScheduler
    {
        private readonly Dictionary<string, ScheduledProgram> _tasks = [];

        public string[] Names => [.. _tasks.Keys];

        public void Add(string name, string program, bool atLogon) => _tasks[name] = new ScheduledProgram(name, program, atLogon);

        public ScheduledProgram? Find(string name) => _tasks.TryGetValue(name, out var task) ? task : null;

        public void Remove(string name) => _tasks.Remove(name);
    }
}
