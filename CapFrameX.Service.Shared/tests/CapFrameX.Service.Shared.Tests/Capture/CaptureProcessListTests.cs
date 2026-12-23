using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Capture;

/// <summary>
/// The process list: on demand only, the ignore list applied, the target chosen or pinned.
/// </summary>
public sealed class CaptureProcessListTests : IAsyncLifetime
{
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(5);

    private readonly FakeTimeProvider _time = new();
    private readonly DemandRegistry _demand;
    private readonly FakeFrameSource _source;
    private readonly CaptureIgnoreList _ignore;
    private readonly CaptureProcessList _list;

    public CaptureProcessListTests()
    {
        _demand = new DemandRegistry(_time, Grace);
        _source = new FakeFrameSource(_time);
        var catalog = new ProcessCatalog(["Discord", "steamwebhelper"], new Dictionary<string, string?> { ["Cyberpunk2077"] = "Cyberpunk 2077" });
        _ignore = new CaptureIgnoreList(catalog);
        _list = new CaptureProcessList(_source, _ignore, catalog, _demand, _time);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _list.DisposeAsync();
        _demand.Dispose();
    }

    private static PresentingProcess Process(string name, int pid, double gpu = 0.05) =>
        new(pid, name, "DXGI") { Activity = Activities.Of(gpuBusy: gpu) };

    [Fact]
    public async Task Nothing_starts_the_frame_source_until_the_list_is_demanded()
    {
        _source.Processes.Add(Process("Game", 1));

        await _list.RefreshAsync();

        Assert.Equal(0, _source.WatchesStarted);
        Assert.Empty(_list.Current.Processes);
        Assert.False(_list.Current.Watching);
    }

    [Fact]
    public async Task A_lease_starts_the_source_and_the_last_release_stops_it_after_the_grace_period()
    {
        _source.Processes.Add(Process("Game", 1));

        var lease = _list.Acquire();
        await Eventually.True(() => _list.Current.Processes.Count == 1, "the list was never filled");
        Assert.Equal(1, _source.ActiveWatches);

        lease.Dispose();
        _time.Advance(Grace);

        await Eventually.True(() => _source.ActiveWatches == 0, "the source kept running");
        await Eventually.True(() => _list.Current.Processes.Count == 0 && _list.Target is null, "the list kept its processes");
    }

    [Fact]
    public async Task A_source_that_becomes_available_while_the_list_is_demanded_is_watched_then()
    {
        // The Linux layers are reached through something that can start after the capture view
        // was opened. The list must find it without the view being closed and opened again.
        _source.Availability = PlatformAvailability.Unavailable("The capture daemon is not running.");
        _source.Processes.Add(Process("Game", 1));

        using var lease = _list.Acquire();
        _time.Advance(CaptureProcessList.PollInterval * 3);
        Assert.Equal(0, _source.WatchesStarted);
        Assert.False(_list.Current.Watching);

        _source.Availability = PlatformAvailability.Available;
        _time.Advance(CaptureProcessList.PollInterval);

        await Eventually.True(() => _list.Current.Processes.Count == 1, "the source was never watched");
        Assert.Equal(1, _source.ActiveWatches);

        // Once is enough: the question is not asked again while the source is watched.
        _time.Advance(CaptureProcessList.PollInterval * 3);
        Assert.Equal(1, _source.WatchesStarted);
    }

    [Fact]
    public async Task Nobody_asks_an_unavailable_source_again_once_the_list_is_no_longer_demanded()
    {
        _source.Availability = PlatformAvailability.Unavailable("The capture daemon is not running.");

        _list.Acquire().Dispose();
        _time.Advance(Grace);
        await Eventually.True(() => !_demand.IsActive(DemandKeys.ProcessList), "the demand never ended");

        _source.Availability = PlatformAvailability.Available;
        _time.Advance(CaptureProcessList.PollInterval * 3);

        Assert.Equal(0, _source.WatchesStarted);
    }

    [Fact]
    public async Task The_list_follows_the_source_once_per_second()
    {
        using var lease = _list.Acquire();
        await Eventually.True(() => _list.Current.Watching);

        _source.Processes.Add(Process("Game", 1));
        _time.Advance(CaptureProcessList.PollInterval);

        await Eventually.True(() => _list.Current.Processes.Count == 1, "the poll did not pick the process up");
    }

    [Fact]
    public async Task Ignored_processes_are_listed_but_never_the_target()
    {
        _source.Processes.AddRange([Process("Discord", 1, gpu: 0.9), Process("Cyberpunk2077", 2, gpu: 0.1)]);

        using var lease = _list.Acquire();
        await Eventually.True(() => _list.Current.Processes.Count == 2);

        var current = _list.Current;
        Assert.Equal(2, current.Target?.ProcessId);
        Assert.Equal("onlyCandidate", current.Target?.Reason);
        Assert.True(current.Processes.Single(p => p.ProcessId == 1).Ignored);
        Assert.Equal("Cyberpunk 2077", current.Processes.Single(p => p.ProcessId == 2).GameName);
        Assert.Contains("Discord", current.IgnoredNames);
    }

    [Fact]
    public async Task Taking_a_process_off_the_ignore_list_makes_it_a_candidate()
    {
        _source.Processes.AddRange([Process("Discord", 1, gpu: 0.9), Process("Game", 2, gpu: 0.1)]);

        using var lease = _list.Acquire();
        await Eventually.True(() => _list.Current.Processes.Count == 2);

        await _list.UnignoreAsync("Discord.exe");

        Assert.False(_ignore.IsIgnored("Discord"));
        Assert.Equal(1, _list.Target?.ProcessId);
        Assert.Equal("gpuDominant", _list.Target?.Reason);
    }

    [Fact]
    public async Task A_pinned_process_wins_and_its_exit_frees_the_target()
    {
        _source.Processes.AddRange([Process("Game", 1, gpu: 0.9), Process("Other", 2, gpu: 0.05)]);

        using var lease = _list.Acquire();
        await Eventually.True(() => _list.Target?.ProcessId == 1);

        Assert.True(await _list.PinAsync(2));
        Assert.True(_list.Target!.Pinned);
        Assert.Equal(2, _list.Target.ProcessId);

        _source.Processes.RemoveAll(p => p.ProcessId == 2);
        await _list.RefreshAsync();

        Assert.Equal(1, _list.Target?.ProcessId);
        Assert.False(_list.Target!.Pinned);
    }

    [Fact]
    public async Task A_process_that_is_not_listed_cannot_be_pinned()
    {
        using var lease = _list.Acquire();
        await Eventually.True(() => _list.Current.Watching);

        Assert.False(await _list.PinAsync(42));
    }

    [Fact]
    public async Task A_held_target_survives_a_process_that_would_take_it_over()
    {
        _source.Processes.Add(Process("Game", 1, gpu: 0.05));

        using var lease = _list.Acquire();
        await Eventually.True(() => _list.Target?.ProcessId == 1);

        _list.HoldTarget(true);
        _source.Processes.Add(Process("Heavy", 2, gpu: 0.95));
        await _list.RefreshAsync();

        Assert.Equal(1, _list.Target?.ProcessId);

        _list.HoldTarget(false);
        await _list.RefreshAsync();

        Assert.Equal(2, _list.Target?.ProcessId);
    }

    [Fact]
    public async Task A_read_through_the_API_keeps_the_list_watched_for_the_view_lease()
    {
        _list.Touch();
        await Eventually.True(() => _source.ActiveWatches == 1);

        _time.Advance(CaptureProcessList.ViewLease);
        _time.Advance(Grace);

        await Eventually.True(() => _source.ActiveWatches == 0, "the view lease never ran out");
    }
    [Fact]
    public async Task The_services_own_process_is_never_listed_and_never_the_target()
    {
        // Its window above a game presents like any other program.
        _source.Processes.Add(Process("CapFrameX.Service.Windows", Environment.ProcessId, gpu: 0.4));
        _source.Processes.Add(Process("Game", 1));

        using var lease = _list.Acquire();
        await Eventually.True(() => _list.Current.Processes.Count > 0, "the list was never filled");

        Assert.Equal(1, Assert.Single(_list.Current.Processes).ProcessId);
        Assert.Equal(1, _list.Target?.ProcessId);
        Assert.False(await _list.PinAsync(Environment.ProcessId));

        // The game ends, and nothing else is left.
        _source.Processes.RemoveAt(1);
        await _list.RefreshAsync();

        Assert.Empty(_list.Current.Processes);
        Assert.Null(_list.Target);
    }

    [Theory]
    [InlineData("CapFrameX.Service.Windows")]
    [InlineData("CapFrameX.Service.Linux")]
    [InlineData("capframex-ui")]
    [InlineData("CapFrameX")]
    public void Another_CapFrameX_beside_this_one_is_ignored_by_its_name(string name)
    {
        Assert.True(new CaptureIgnoreList(ProcessCatalog.LoadEmbedded()).IsIgnored(name + ".exe"));
    }

    [Fact]
    public async Task What_the_user_pinned_is_pinned_again_when_the_source_comes_back()
    {
        _source.Processes.Add(Process("Game", 1, gpu: 0.8));
        _source.Processes.Add(Process("Tool", 2));

        using var lease = _list.Acquire();
        await Eventually.True(() => _list.Current.Processes.Count == 2);
        Assert.True(await _list.PinAsync(2));

        _source.Lose("PresentMon ended.");
        await _list.RefreshAsync();
        Assert.Null(_list.Target);

        // Back, and the other one presents first: it does not become the target in between.
        _source.Availability = PlatformAvailability.Available;
        _source.Processes.Add(Process("Game", 1, gpu: 0.8));
        await _list.RefreshAsync();
        Assert.Null(_list.Target);

        _source.Processes.Add(Process("Tool", 2));
        await _list.RefreshAsync();
        Assert.Equal((2, true), (_list.Target!.ProcessId, _list.Target.Pinned));
    }

    [Fact]
    public async Task What_the_user_pinned_is_let_go_when_it_ended_while_the_source_was_gone()
    {
        _source.Processes.Add(Process("Game", 1));
        _source.Processes.Add(Process("Tool", 2));

        using var lease = _list.Acquire();
        await Eventually.True(() => _list.Current.Processes.Count == 2);
        Assert.True(await _list.PinAsync(2));

        _source.Lose("PresentMon ended.");
        await _list.RefreshAsync();
        _source.Availability = PlatformAvailability.Available;
        _source.Processes.Add(Process("Game", 1));
        _time.Advance(CaptureProcessList.PinSurvives);
        await _list.RefreshAsync();

        Assert.Equal((1, false), (_list.Target!.ProcessId, _list.Target.Pinned));
    }
}
