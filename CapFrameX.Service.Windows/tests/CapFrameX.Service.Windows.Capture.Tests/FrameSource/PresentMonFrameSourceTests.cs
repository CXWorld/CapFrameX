using System.Globalization;
using CapFrameX.Service.Capture.FrameSource;
using CapFrameX.Service.Capture.Tests.Frames;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Capture.Tests.FrameSource;

/// <summary>
/// The Windows frame source on PresentMon output replayed line by line: starting PresentMon on
/// demand, listing the processes that run, handing each subscriber its process' frames.
/// </summary>
/// <remarks>
/// The rows follow the header the pinned build writes with CapFrameX's switches (29 columns, see
/// <see cref="PresentMonColumnLayoutTests.HeaderWithPcLatency"/>), and the observed 27-column output
/// of <see cref="PresentMonRealOutputTests"/>. No PresentMon is started here, see
/// <see cref="PresentMonLauncherTests"/>.
/// </remarks>
public sealed class PresentMonFrameSourceTests
{
    private const string ObservedHeader =
        "Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode," +
        "TimeInSeconds,MsBetweenSimulationStart,MsBetweenPresents,MsBetweenDisplayChange,MsInPresentAPI," +
        "MsRenderPresentLatency,MsUntilDisplayed,MsPCLatency,CPUStartQPCTimeInMs,MsBetweenAppStart,MsCPUBusy," +
        "MsCPUWait,MsGPULatency,MsGPUTime,MsGPUBusy,MsGPUWait,MsAnimationError,AnimationTime,MsFlipDelay";

    private const string ObservedRow =
        "CapFrameX.DevBoard.exe,28204,0x1D1027B9118,D3D9,-1,0,0,Other,435.6989,NA,107.91250000000001,NA," +
        "0.15520000000000,0.00000000000000,NA,NA,85754722.1368,107.9475,107.7923,0.1552,0.0000,0.0000,0.0000," +
        "0.0000,NA,NA,NA";

    /// <summary>One row in the 29-column layout, as PresentMon writes it.</summary>
    private static string Row(string application, int pid, double qpcMs, double frameMs,
        string mode = "Hardware: Independent Flip", string frameType = "Application", string runtime = "DXGI", string swapChain = "0x0000022D1B4B0BE0") =>
        string.Join(',',
            application, pid.ToString(CultureInfo.InvariantCulture), swapChain, runtime, "0", "0", "1", mode, frameType,
            "12.5", F(frameMs), F(frameMs), F(frameMs), "0.42", "7.81", "9.12", "11.73", F(qpcMs), F(frameMs), "4.21",
            "12.40", "3.10", "6.80", F(frameMs * 0.8), "1.90", "0.15", "12.4", "0.05", "13.9");

    private static string F(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private sealed class FakeLauncher(bool available = true) : IPresentMonLauncher
    {
        public int Starts;
        public int Stops;

        /// <summary>Whether a start succeeds.</summary>
        public bool CanStart { get; set; } = true;

        /// <summary>Ends the run that was started last, from outside.</summary>
        public Action<string> End { get; private set; } = _ => { };

        /// <summary>Hands a line of the run that was started last to the source.</summary>
        public Action<string> Line { get; private set; } = _ => { };

        public PlatformAvailability Availability { get; set; } = available
            ? PlatformAvailability.Available
            : PlatformAvailability.Unavailable("PresentMon is missing. Repair the installation.");

        public string Version => "2.5.1";

        public uint? LostEvents { get; set; } = 0;

        public bool IsIntelSessionOrphaned { get; set; }

        public bool Start(Action<string> onLine, Action<string> onEnded)
        {
            Starts++;
            (Line, End) = (onLine, onEnded);

            return CanStart;
        }

        public void Stop() => Stops++;
    }

    private sealed class FakeInspector : IProcessInspector
    {
        public HashSet<int> Dead { get; } = [];

        public bool IsAlive(int processId) => !Dead.Contains(processId);

        public string? ExecutablePath(int processId) =>
            processId == 15240 ? @"C:\Program Files (x86)\Steam\steamapps\common\Cyberpunk 2077\bin\x64\Cyberpunk2077.exe" : null;
    }

    private static (PresentMonFrameSource Source, FakeLauncher Launcher, FakeInspector Inspector) Create(bool available = true)
    {
        var launcher = new FakeLauncher(available);
        var inspector = new FakeInspector();

        return (new PresentMonFrameSource(launcher, inspector, new FakeTimeProvider()), launcher, inspector);
    }

    [Fact]
    public async Task PresentMon_starts_with_the_first_watch_and_stops_with_the_last()
    {
        var (source, launcher, _) = Create();

        Assert.False(source.IsRunning);

        var first = await source.WatchAsync();
        var second = await source.WatchAsync();
        var subscription = await source.SubscribeAsync(15240);

        Assert.Equal(1, launcher.Starts);
        Assert.True(source.IsRunning);

        await first.DisposeAsync();
        await first.DisposeAsync();
        await second.DisposeAsync();
        Assert.Equal(0, launcher.Stops);

        await subscription.DisposeAsync();
        Assert.Equal(1, launcher.Stops);
        Assert.False(source.IsRunning);
    }

    [Fact]
    public async Task Without_PresentMon_the_source_says_why_and_starts_nothing()
    {
        var (source, launcher, _) = Create(available: false);

        await using var watch = await source.WatchAsync();

        Assert.False(source.Availability.IsAvailable);
        Assert.Contains("Repair the installation", source.Availability.Reason);
        Assert.Equal(0, launcher.Starts);
    }

    [Fact]
    public async Task The_processes_that_present_are_listed_with_their_runtime_path_and_statistics()
    {
        var (source, _, _) = Create();
        await using var watch = await source.WatchAsync();

        source.OnLine(PresentMonColumnLayoutTests.HeaderWithPcLatency);

        for (var pass = 0; pass < 4; pass++)
        {
            for (var frame = 0; frame < 140; frame++)
            {
                source.OnLine(Row("Cyberpunk2077.exe", 15240, 1000 * pass + frame * 7.1, 7.1));
            }

            for (var frame = 0; frame < 60; frame++)
            {
                source.OnLine(Row("steamwebhelper.exe", 1880, 1000 * pass + frame * 16.6, 16.6, mode: "Composed: Flip"));
            }

            source.CompletePass();
        }

        var processes = (await source.GetPresentingProcessesAsync()).OrderBy(p => p.ProcessId).ToList();

        Assert.Equal(["steamwebhelper", "Cyberpunk2077"], processes.Select(p => p.ProcessName));

        var game = processes[1];
        Assert.Equal("DXGI", game.GraphicsApi);
        Assert.EndsWith("Cyberpunk2077.exe", game.ExecutablePath);
        Assert.Equal(140, game.Activity!.PresentsPerSecond);
        Assert.Equal("Hardware: Independent Flip", game.Activity.DominantPresentMode);
        Assert.Equal("Composed: Flip", processes[0].Activity!.PresentMode);
    }

    [Fact]
    public async Task A_process_that_exited_is_not_listed_again_by_a_late_row()
    {
        var (source, _, inspector) = Create();
        await using var watch = await source.WatchAsync();

        inspector.Dead.Add(4711);
        source.OnLine(PresentMonColumnLayoutTests.HeaderWithPcLatency);
        source.OnLine(Row("<unknown>.exe", 4711, 10, 16));

        Assert.Empty(await source.GetPresentingProcessesAsync());
    }

    [Fact]
    public async Task A_subscriber_gets_its_process_frames_only_and_its_stream_ends_with_the_process()
    {
        var (source, _, inspector) = Create();
        await using var watch = await source.WatchAsync();
        var subscription = await source.SubscribeAsync(15240);

        source.OnLine(PresentMonColumnLayoutTests.HeaderWithPcLatency);
        source.OnLine(Row("Cyberpunk2077.exe", 15240, 85754722.1368, 7.1, frameType: "NVIDIA DLSS-G"));
        source.OnLine(Row("Discord.exe", 9120, 85754723.0, 83));
        source.OnLine(Row("Cyberpunk2077.exe", 15240, 85754729.2368, 7.1));

        inspector.Dead.Add(15240);
        source.CompletePass();

        var frames = new List<FrameSample>();

        await foreach (var frame in subscription.Frames)
        {
            frames.Add(frame);
        }

        Assert.Equal(2, frames.Count);
        Assert.All(frames, frame => Assert.Equal(15240, frame.ProcessId));
        Assert.Equal(85754.7221368, frames[0].TimeInSeconds, 7);
        Assert.Equal("NVIDIA DLSS-G", frames[0].FrameType);
        Assert.Equal("Discord", Assert.Single(await source.GetPresentingProcessesAsync()).ProcessName);

        await subscription.DisposeAsync();
    }

    [Fact]
    public async Task The_metrics_follow_the_header_PresentMon_actually_wrote()
    {
        var (source, _, _) = Create();
        await using var watch = await source.WatchAsync();

        Assert.True(source.Info.AvailableMetrics.HasFlag(FrameMetrics.FrameType));

        source.OnLine(ObservedHeader);
        source.OnLine(ObservedRow);

        Assert.False(source.Info.AvailableMetrics.HasFlag(FrameMetrics.FrameType));
        Assert.True(source.Info.AvailableMetrics.HasFlag(FrameMetrics.PcLatency));

        var listed = Assert.Single(await source.GetPresentingProcessesAsync());
        Assert.Equal("CapFrameX.DevBoard", listed.ProcessName);
        Assert.Equal("D3D9", listed.GraphicsApi);
        Assert.Equal("PresentMon", source.Info.Name);
        Assert.Equal("2.5.1", source.Info.Version);
    }

    [Fact]
    public async Task Rows_before_the_first_watch_are_ignored()
    {
        var (source, _, _) = Create();

        source.OnLine(PresentMonColumnLayoutTests.HeaderWithPcLatency);
        source.OnLine(Row("Game.exe", 1, 10, 16));

        await using var watch = await source.WatchAsync();

        Assert.Empty(await source.GetPresentingProcessesAsync());
    }

    [Fact]
    public void The_parser_skips_error_rows_and_blank_lines()
    {
        var parser = new PresentMonOutputParser();

        Assert.False(parser.TryParse(PresentMonColumnLayoutTests.HeaderWithPcLatency, out _, out _));
        Assert.True(parser.HasHeader);
        Assert.False(parser.TryParse(string.Empty, out _, out _));
        Assert.False(parser.TryParse(Row("<error>", 1, 10, 16), out _, out _));
        Assert.True(parser.TryParse(Row("Game.exe", 1, 10, 16), out var name, out var frame));
        Assert.Equal("Game", name);
        Assert.Equal(0.01, frame.TimeInSeconds, 9);
    }

    private static (PresentMonFrameSource Source, FakeLauncher Launcher, FakeTimeProvider Time) Timed(bool available = true)
    {
        var launcher = new FakeLauncher(available);
        var time = new FakeTimeProvider();

        return (new PresentMonFrameSource(launcher, new FakeInspector(), time), launcher, time);
    }

    [Fact]
    public async Task An_end_from_outside_empties_the_list_ends_the_streams_and_is_mended()
    {
        var (source, launcher, time) = Timed();
        await using var watch = await source.WatchAsync();
        await using var subscription = await source.SubscribeAsync(15240);
        launcher.Line(PresentMonColumnLayoutTests.HeaderWithPcLatency);
        launcher.Line(Row("Cyberpunk2077.exe", 15240, 10, 7.1));
        Assert.Single(await source.GetPresentingProcessesAsync());

        launcher.End("exit code 0");

        Assert.Empty(await source.GetPresentingProcessesAsync());
        Assert.Equal(1, await subscription.Frames.CountAsync());
        Assert.False(source.IsRunning);
        Assert.Equal(
            "PresentMon ended unexpectedly (exit code 0), so there are no frames. CapFrameX starts it again by itself.",
            source.Availability.Reason);

        // Nobody has to ask for it: the watch that is still held is enough.
        time.Advance(PresentMonFrameSource.Pauses[0]);
        Assert.Equal((2, true), (launcher.Starts, source.IsRunning));

        // Started is not back yet; a frame is proof that it is.
        Assert.False(source.Availability.IsAvailable);
        launcher.Line(PresentMonColumnLayoutTests.HeaderWithPcLatency);
        Assert.False(source.Availability.IsAvailable);
        launcher.Line(Row("Cyberpunk2077.exe", 15240, 2000, 7.1));
        Assert.True(source.Availability.IsAvailable);
        Assert.Single(await source.GetPresentingProcessesAsync());
        Assert.Equal(0, launcher.Stops);
    }

    [Fact]
    public async Task Where_nothing_presents_it_counts_as_back_after_a_while()
    {
        var (source, launcher, time) = Timed();
        await using var watch = await source.WatchAsync();

        launcher.End("exit code 0");
        time.Advance(PresentMonFrameSource.Pauses[0]);
        Assert.False(source.Availability.IsAvailable);

        time.Advance(PresentMonFrameSource.BackAfter);
        Assert.True(source.Availability.IsAvailable);
    }

    [Fact]
    public async Task The_pauses_grow_while_it_keeps_ending_and_begin_anew_after_a_steady_run()
    {
        var (source, launcher, time) = Timed();
        await using var watch = await source.WatchAsync();

        // One more than there are pauses: from then on the last one stays.
        foreach (var pause in PresentMonFrameSource.Pauses.Append(PresentMonFrameSource.Pauses[^1]))
        {
            var starts = launcher.Starts;

            launcher.End("exit code 1");
            time.Advance(pause - TimeSpan.FromMilliseconds(1));
            Assert.Equal(starts, launcher.Starts);
            time.Advance(TimeSpan.FromMilliseconds(1));
            Assert.Equal(starts + 1, launcher.Starts);
        }

        launcher.End("exit code 1");
        Assert.Equal(
            "PresentMon ended unexpectedly (exit code 1), for the 7th time in a row, so there are no frames. CapFrameX tries again every 5 minutes.",
            source.Availability.Reason);
        time.Advance(PresentMonFrameSource.Pauses[^1]);

        time.Advance(PresentMonFrameSource.SteadyAfter);
        launcher.End("exit code 1");
        Assert.EndsWith("CapFrameX starts it again by itself.", source.Availability.Reason);
        var before = launcher.Starts;
        time.Advance(PresentMonFrameSource.Pauses[0]);
        Assert.Equal(before + 1, launcher.Starts);
    }

    [Fact]
    public async Task Nobody_needs_frames_so_nothing_is_started_again()
    {
        var (source, launcher, time) = Timed();
        var watch = await source.WatchAsync();
        launcher.End("exit code 0");

        await watch.DisposeAsync();
        time.Advance(TimeSpan.FromHours(1));

        Assert.Equal(1, launcher.Starts);
        Assert.True(source.Availability.IsAvailable);

        // The next one who needs them does not wait for a pause of somebody before.
        await using var next = await source.WatchAsync();
        Assert.Equal(2, launcher.Starts);
    }

    [Fact]
    public async Task A_PresentMon_that_does_not_start_is_tried_again_and_the_source_says_so()
    {
        var (source, launcher, time) = Timed();
        launcher.CanStart = false;
        await using var watch = await source.WatchAsync();

        Assert.False(source.IsRunning);
        Assert.Equal("PresentMon could not be started, so there are no frames. CapFrameX starts it again by itself.", source.Availability.Reason);

        launcher.CanStart = true;
        time.Advance(PresentMonFrameSource.Pauses[0]);
        Assert.True(source.IsRunning);
    }

    [Fact]
    public async Task A_PresentMon_that_is_missing_is_found_when_it_is_there_again()
    {
        var (source, launcher, time) = Timed(available: false);
        await using var watch = await source.WatchAsync();
        Assert.Equal(0, launcher.Starts);
        Assert.Contains("Repair the installation", source.Availability.Reason);

        launcher.Availability = PlatformAvailability.Available;
        time.Advance(PresentMonFrameSource.Pauses[^1]);

        Assert.Equal(1, launcher.Starts);
    }

    [Fact]
    public async Task What_a_run_says_after_it_ended_is_not_taken_for_the_next_one()
    {
        var (source, launcher, time) = Timed();
        await using var watch = await source.WatchAsync();
        var (late, lateEnd) = (launcher.Line, launcher.End);
        launcher.Line(PresentMonColumnLayoutTests.HeaderWithPcLatency);

        launcher.End("exit code 0");
        time.Advance(PresentMonFrameSource.Pauses[0]);
        late(Row("Game.exe", 7, 10, 16));
        lateEnd("exit code 0");

        Assert.Empty(await source.GetPresentingProcessesAsync());
        Assert.True(source.IsRunning);
    }

    [Fact]
    public async Task A_session_that_blocks_PresentMon_is_named_and_the_frames_come_back_without_a_new_start()
    {
        var (source, launcher, time) = Timed();
        await using var watch = await source.WatchAsync();
        launcher.Line(PresentMonColumnLayoutTests.HeaderWithPcLatency);
        launcher.IsIntelSessionOrphaned = true;

        // The session alone blocks nothing before its buffers are full.
        Seconds(20);
        Assert.True(source.Availability.IsAvailable);

        // Windows drops the events. One check may be chance, the second in a row decides.
        launcher.LostEvents += 5000;
        Seconds(5);
        Assert.True(source.Availability.IsAvailable);
        launcher.LostEvents += 5000;
        Seconds(5);
        Assert.Contains("logman stop DCA_PMON -ets", source.Availability.Reason);

        // A few frames still get through; they are no sign of its end.
        launcher.LostEvents += 5000;
        launcher.Line(Row("Game.exe", 7, 10, 16));
        Seconds(5);
        Assert.False(source.Availability.IsAvailable);

        launcher.IsIntelSessionOrphaned = false;
        Seconds(10);
        Assert.True(source.Availability.IsAvailable);
        Assert.Equal((1, 0), (launcher.Starts, launcher.Stops));

        void Seconds(int count)
        {
            for (var second = 0; second < count; second++)
            {
                time.Advance(TimeSpan.FromSeconds(1));
            }
        }
    }

    [Fact]
    public async Task Lost_events_without_that_session_say_nothing()
    {
        var (source, launcher, time) = Timed();
        await using var watch = await source.WatchAsync();

        // A very fast game loses some, and without the right to ask there is no count.
        for (var second = 0; second < 30; second++)
        {
            launcher.LostEvents = second < 20 ? launcher.LostEvents + 1000 : null;
            time.Advance(TimeSpan.FromSeconds(1));
            Assert.True(source.Availability.IsAvailable);
        }
    }

    [Fact]
    public async Task Disposing_the_source_stops_PresentMon_whoever_still_watches()
    {
        var (source, launcher, time) = Timed();
        var watch = await source.WatchAsync();

        await source.DisposeAsync();
        Assert.Equal(1, launcher.Stops);

        await watch.DisposeAsync();
        time.Advance(TimeSpan.FromHours(1));
        Assert.Equal((1, 1), (launcher.Starts, launcher.Stops));
    }
}
