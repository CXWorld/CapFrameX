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
/// of <see cref="PresentMonRealOutputTests"/>. The real PresentMon is never started here: that needs
/// administrator rights and a game.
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

        public PlatformAvailability Availability { get; } = available
            ? PlatformAvailability.Available
            : PlatformAvailability.Unavailable("PresentMon is missing. Repair the installation.");

        public string Version => "2.5.1";

        public bool Start(Action<string> onLine)
        {
            Starts++;

            return true;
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
}
