using System.Diagnostics;
using System.Runtime.Versioning;
using CapFrameX.Service.Capture.FrameSource;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Capture.Tests.FrameSource;

/// <summary>PresentMon as a process that others can end, on the stand-in, and once on the real one.</summary>
[SupportedOSPlatform("windows")]
[Collection(StandInTests.Collection)]
public sealed class PresentMonLauncherTests
{
    private static PresentMonLauncher Launcher(StandIn installation, string? session = null) =>
        new(NullLogger<PresentMonLauncher>.Instance, session ?? installation.SessionName, installation.Folder);

    [Fact]
    public async Task An_end_from_outside_is_told_once_and_one_of_its_own_is_not()
    {
        using var installation = new StandIn();
        var launcher = Launcher(installation);
        var lines = 0;
        var ends = new List<string>();

        Assert.True(launcher.Start(_ => Interlocked.Increment(ref lines), ends.Add));
        await Eventually.True(() => lines > 5, "nothing came from it");

        Assert.True(installation.EndSession(installation.SessionName));
        await Eventually.True(() => ends.Count == 1, "nobody was told");
        Assert.Equal("exit code 0", ends[0]);

        // It can be started again, and this time it is stopped.
        Assert.True(launcher.Start(_ => Interlocked.Increment(ref lines), ends.Add));
        await Eventually.True(() => installation.Running.Count == 1, "it did not start again");
        launcher.Stop();
        await Eventually.True(() => installation.Running.Count == 0, "it was not stopped");
        await Task.Delay(300);

        Assert.Single(ends);
        Assert.False(installation.EndSession(installation.SessionName));
    }

    [Fact]
    public async Task Stopping_never_waits_for_the_news_of_the_end()
    {
        // The end is reported while it is stopped, and the two once waited for each other for ever.
        using var installation = new StandIn();
        var launcher = Launcher(installation);
        var ends = new List<string>();

        var often = Task.Run(() =>
        {
            for (var i = 0; i < 10; i++)
            {
                Assert.True(launcher.Start(_ => Thread.Sleep(1), ends.Add));
                Thread.Sleep(120);
                launcher.Stop();
            }
        });

        await often.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Empty(ends);
    }

    [Fact]
    public async Task A_killed_PresentMon_is_told_as_well()
    {
        using var installation = new StandIn();
        var launcher = Launcher(installation);
        var ends = new List<string>();

        Assert.True(launcher.Start(_ => { }, ends.Add));
        await Eventually.True(() => installation.Running.Count == 1, "it did not start");
        installation.Running[0].Kill();

        await Eventually.True(() => ends.Count == 1, "nobody was told");
        Assert.StartsWith("exit code", ends[0]);
    }

    [Fact]
    public async Task What_PresentMon_says_about_its_end_is_passed_on()
    {
        using var installation = new StandIn();
        StandIn.Fails = "failed to start trace session: error=5 (access denied).";
        var ends = new List<string>();

        Assert.True(Launcher(installation).Start(_ => { }, ends.Add));

        await Eventually.True(() => ends.Count == 1, "nobody was told");
        Assert.Equal("exit code 6: failed to start trace session: error=5 (access denied).", ends[0]);
    }

    [Fact]
    public async Task Two_services_and_a_CapFrameX_1x_do_not_end_each_others_sessions()
    {
        using var installation = new StandIn();
        var other = installation.SessionName + "-2";
        var ends = new List<string>();
        var first = Launcher(installation);
        var second = Launcher(installation, other);

        Assert.True(first.Start(_ => { }, ends.Add));
        await Eventually.True(() => installation.Running.Count == 1, "it did not start");
        Assert.True(second.Start(_ => { }, ends.Add));

        // 1.x uses PresentMon's own name, and ends whoever runs under it before it starts.
        installation.EndSession("PresentMon");
        installation.Run("--stop_existing_session", "--output_stdout");
        await Eventually.True(() => installation.Running.Count == 3, "they do not run side by side");

        // And neither the start nor the stop of one of ours touches the others.
        second.Stop();
        await Eventually.True(() => installation.Running.Count == 2, "the second one did not stop");
        await Task.Delay(300);
        Assert.Empty(ends);
        first.Stop();
        Assert.True(installation.EndSession("PresentMon"));
    }

    [Fact]
    public void A_capture_service_that_never_started_starts_no_PresentMon_at_its_end()
    {
        // The tests of the older capture service did, to end the session of whatever CapFrameX was in use, every time one of them
        // was over. It ran for 40 ms, so somebody has to watch.
        var shipped = Path.Combine(AppContext.BaseDirectory, new PresentMonServiceConfiguration().FileName);
        var seen = 0;
        var over = false;
        var watcher = new Thread(() =>
        {
            while (!Volatile.Read(ref over))
            {
                foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(shipped)))
                {
                    using (process)
                    {
                        seen += PathOf(process) is { } path && path.Equals(shipped, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                    }
                }
            }
        });
        watcher.Start();

        for (var i = 0; i < 10; i++)
        {
            TestHelpers.CreateCaptureService().Dispose();
        }

        Thread.Sleep(200);
        Volatile.Write(ref over, true);
        watcher.Join();
        Assert.Equal(0, seen);

        static string? PathOf(Process process)
        {
            try
            {
                return process.MainModule?.FileName;
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Over already, or somebody else's.
                return null;
            }
        }
    }

    [Fact]
    public void Every_command_line_names_a_session_and_never_the_default_one()
    {
        var service = PresentMonServiceConfiguration.CreateDefault();
        var tests = PresentMonTestConfiguration.CreateRedirectedStartInfo();

        foreach (var arguments in new[] { service.Arguments, tests.Arguments, PresentMonServiceConfiguration.TerminateArguments("Mine-17337") })
        {
            Assert.StartsWith("--session_name ", arguments);
            Assert.DoesNotContain("--session_name PresentMon ", arguments);
        }

        Assert.StartsWith("--session_name " + tests.SessionName + " ", tests.Arguments);
        Assert.NotEqual(service.SessionName, tests.SessionName);
        Assert.Throws<ArgumentException>(() => PresentMonServiceConfiguration.TerminateArguments("Mine --output_file x"));
        Assert.Throws<ArgumentException>(() => PresentMonServiceConfiguration.TerminateArguments(string.Empty));
    }

    [CanTraceFact]
    public async Task The_real_PresentMon_is_noticed_when_its_session_is_ended_and_its_neighbour_goes_on()
    {
        var name = "CfxTest-" + Guid.NewGuid().ToString("N");
        var ends = new List<string>();
        var ours = new PresentMonLauncher(NullLogger<PresentMonLauncher>.Instance, name);
        var neighbour = new PresentMonLauncher(NullLogger<PresentMonLauncher>.Instance, name + "-2");

        try
        {
            Assert.True(ours.Start(_ => { }, reason => ends.Add("ours: " + reason)));
            Assert.True(neighbour.Start(_ => { }, reason => ends.Add("neighbour: " + reason)));
            await Task.Delay(1500);
            Assert.Empty(ends);

            // Another program that ends our session: a launcher of the same name does so before it starts.
            var thief = new PresentMonLauncher(NullLogger<PresentMonLauncher>.Instance, name);
            Assert.True(thief.Start(_ => { }, _ => { }));
            await Eventually.True(() => ends.Count > 0, "nobody was told");
            thief.Stop();

            Assert.Equal(["ours: exit code 0"], ends);
        }
        finally
        {
            ours.Stop();
            neighbour.Stop();
        }
    }
}
