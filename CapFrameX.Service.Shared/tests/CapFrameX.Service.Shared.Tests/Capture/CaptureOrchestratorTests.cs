using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Capture;

/// <summary>
/// The capture lifecycle on a fake frame source and a fake clock: idle, armed, delay, capturing,
/// processing, and what a finished capture leaves behind.
/// </summary>
public sealed class CaptureOrchestratorTests : IAsyncLifetime
{
    private const int GamePid = 4242;

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 8, 16, 10, 0, TimeSpan.Zero));
    private readonly DemandRegistry _demand;
    private readonly FakeFrameSource _source;
    private readonly FakeCaptureSettings _settings = new();
    private readonly RecordingEvents _events = new();
    private readonly RecordingWriter _writer = new();
    private readonly CaptureProcessList _list;
    private readonly RunHistory _history;
    private readonly CaptureOrchestrator _capture;
    private IDisposable? _lease;

    public CaptureOrchestratorTests()
    {
        _demand = new DemandRegistry(_time, TimeSpan.FromSeconds(5));
        _source = new FakeFrameSource(_time);
        var catalog = new ProcessCatalog([], new Dictionary<string, string?>());
        _list = new CaptureProcessList(_source, new CaptureIgnoreList(catalog), catalog, _demand, _time);
        _history = new RunHistory(new AnalysisSettings(), _settings);
        _capture = new CaptureOrchestrator(_source, _list, _history, _settings, _writer, catalog, _events, _time);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _lease?.Dispose();
        await _capture.DisposeAsync();
        await _list.DisposeAsync();
        _demand.Dispose();
    }

    private async Task ArmAsync()
    {
        _source.Processes.Add(new PresentingProcess(GamePid, "Game", "DXGI") { Activity = Activities.Of() });
        _lease = _list.Acquire();

        await Eventually.True(() => _capture.Status.State == CaptureStates.Armed, "the capture never armed");
        await Eventually.True(() => _source.SubscriptionsOf(GamePid).Count == 1, "nothing subscribed to the target");
    }

    /// <summary>Presents and waits until the capture has read every frame.</summary>
    private async Task PresentAsync(TimeSpan duration, double frameMs = 10)
    {
        var expected = _capture.FramesReceived + (long)Math.Round(duration.TotalMilliseconds / frameMs);
        _source.Present(GamePid, frameMs, duration);

        await Eventually.True(() => _capture.FramesReceived >= expected, "frames went missing");
    }

    [Fact]
    public async Task The_end_of_the_service_writes_the_running_capture_without_the_long_wait()
    {
        await ArmAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));

        // What a capture of two seconds is when somebody stops it.
        await _capture.StartAsync();
        await PresentAsync(TimeSpan.FromSeconds(2));
        await _capture.StopAsync();
        await PresentAsync(CaptureOrchestrator.GatherLateFrames);
        await _capture.Work;

        await _capture.StartAsync();
        await PresentAsync(TimeSpan.FromSeconds(2));

        var closed = _capture.CloseAsync();
        await Eventually.True(() => _capture.Status.State == CaptureStates.Processing, "it did not stop");
        Assert.False(closed.IsCompleted);

        // The frame that was under way, and the first one from after the stop: nothing can be missing any more. The clock stands
        // 20 ms after the stop, of a second or of two and a half.
        await PresentAsync(TimeSpan.FromMilliseconds(20));
        await closed.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, _writer.Requests.Count);
        var (stopped, atTheEnd) = (_writer.Requests[0].Runs.Single().CaptureData, _writer.Requests[1].Runs.Single().CaptureData);
        Assert.Equal(stopped.MsBetweenPresents.Length, atTheEnd.MsBetweenPresents.Length);
        Assert.Equal(stopped.TimeInSeconds[^1], atTheEnd.TimeInSeconds[^1], 3);
        Assert.StartsWith("Run 2 saved", _capture.Status.Message);
    }

    [Fact]
    public async Task The_end_of_the_service_waits_a_second_at_most_for_a_game_that_stands_still()
    {
        await ArmAsync();
        await _capture.StartAsync();
        await PresentAsync(TimeSpan.FromSeconds(2));

        var closed = _capture.CloseAsync();
        await Eventually.True(() => _capture.Status.State == CaptureStates.Processing, "it did not stop");
        await Task.Delay(50);
        Assert.False(closed.IsCompleted);
        _time.Advance(CaptureOrchestrator.GatherAtTheEnd);
        await closed.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(_writer.Requests);
    }

    [Fact]
    public async Task The_end_of_the_service_cancels_a_delay_and_takes_no_new_capture()
    {
        _settings.Set(new CaptureSettingsPatch(StartDelaySeconds: 5));
        await ArmAsync();
        await _capture.StartAsync();

        await _capture.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));

        var again = await _capture.StartAsync();
        Assert.False(again.Accepted);
        Assert.Equal("The capture is shutting down.", again.Problem);
        Assert.Empty(_writer.Requests);
    }

    [Fact]
    public async Task A_capture_that_was_just_stopped_is_written_when_the_service_ends()
    {
        await ArmAsync();
        await _capture.StartAsync();
        await PresentAsync(TimeSpan.FromSeconds(2));
        await _capture.StopAsync();
        await PresentAsync(TimeSpan.FromMilliseconds(20));

        await _capture.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(_writer.Requests);
    }

    [Fact]
    public void Without_a_target_the_capture_is_idle_and_says_why_it_cannot_start()
    {
        var result = _capture.StartAsync().Result;

        Assert.False(result.Accepted);
        Assert.Equal(CaptureStates.Idle, result.Status.State);
        Assert.Contains("watched", result.Problem);
    }

    [Fact]
    public async Task An_unavailable_source_refuses_with_its_reason()
    {
        _source.Availability = PlatformAvailability.Unavailable("No frame source on this platform yet.");

        var result = await _capture.StartAsync();

        Assert.False(result.Accepted);
        Assert.Equal("No frame source on this platform yet.", result.Problem);
        Assert.False(result.Status.Available);
    }

    [Fact]
    public async Task A_target_arms_the_capture()
    {
        await ArmAsync();

        var status = _capture.Status;
        Assert.Equal(GamePid, status.Target?.ProcessId);
        Assert.Equal("FakeMon 1.0", status.Source);
        Assert.Contains(_events.Events, e => e.Type == BridgeEventTypes.CaptureStatusChanged);
    }

    [Fact]
    public async Task A_timed_capture_runs_its_time_and_leaves_a_run_in_the_history_and_a_record()
    {
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 2));
        await ArmAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));

        var started = await _capture.StartAsync();

        Assert.True(started.Accepted);
        Assert.Equal(CaptureStates.Capturing, started.Status.State);
        Assert.Equal(1, started.Status.Run);

        // The capture time runs out on the clock; the frames keep coming for the late-frame wait.
        await PresentAsync(TimeSpan.FromSeconds(2));
        await Eventually.True(() => _capture.Status.State == CaptureStates.Processing, "the capture time did not stop it");

        await PresentAsync(CaptureOrchestrator.GatherLateFrames);
        await _capture.Work;

        var status = _capture.Status;
        Assert.Equal(CaptureStates.Armed, status.State);
        Assert.StartsWith("Run 1 saved", status.Message);

        var run = Assert.Single(_history.Snapshot().Runs);
        Assert.Equal(2.0, run.DurationSeconds, 2);
        Assert.Equal(100, run.Average, 0);
        Assert.Null(run.FileName);

        var written = Assert.Single(_writer.Requests);
        Assert.Equal("Game", written.ProcessName);
        Assert.Equal("FakeMon 1.0", written.Runs[0].PresentMonRuntime);
    }

    [Fact]
    public async Task A_capture_until_stopped_ends_at_the_stop()
    {
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 0));
        await ArmAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));

        await _capture.StartAsync();
        await PresentAsync(TimeSpan.FromSeconds(3));

        var stopped = await _capture.StopAsync();
        Assert.Equal(CaptureStates.Processing, stopped.Status.State);

        await PresentAsync(CaptureOrchestrator.GatherLateFrames);
        await _capture.Work;

        var run = Assert.Single(_history.Snapshot().Runs);
        Assert.Equal(3.0, run.DurationSeconds, 1);
    }

    [Fact]
    public async Task The_start_delay_counts_down_before_the_capture_starts()
    {
        _settings.Set(new CaptureSettingsPatch(StartDelaySeconds: 3, CaptureTimeSeconds: 1));
        await ArmAsync();

        var result = await _capture.StartAsync();

        Assert.Equal(CaptureStates.Delay, result.Status.State);
        Assert.Equal(3, result.Status.DelayRemainingSeconds!.Value, 3);

        await PresentAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(2, _capture.Status.DelayRemainingSeconds!.Value, 2);

        await PresentAsync(TimeSpan.FromSeconds(2.01));
        await Eventually.True(() => _capture.Status.State == CaptureStates.Capturing, "the delay never ended");
    }

    [Fact]
    public async Task Stopping_during_the_delay_cancels_the_capture()
    {
        _settings.Set(new CaptureSettingsPatch(StartDelaySeconds: 5));
        await ArmAsync();
        await _capture.StartAsync();

        var stopped = await _capture.StopAsync();

        Assert.Equal(CaptureStates.Armed, stopped.Status.State);
        Assert.Equal("Capture canceled.", stopped.Status.Message);

        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(CaptureStates.Armed, _capture.Status.State);
        Assert.Empty(_writer.Requests);
    }

    [Fact]
    public async Task One_capture_at_a_time()
    {
        await ArmAsync();
        await _capture.StartAsync();

        var second = await _capture.StartAsync();

        Assert.False(second.Accepted);
        Assert.Equal("A capture is already running.", second.Problem);
    }

    [Fact]
    public async Task The_hotkey_starts_and_stops()
    {
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 0));
        await ArmAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(CaptureStates.Capturing, (await _capture.ToggleAsync()).Status.State);
        await PresentAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(CaptureStates.Processing, (await _capture.ToggleAsync()).Status.State);
    }

    [Fact]
    public async Task A_history_that_fails_does_not_cost_the_capture()
    {
        // With this setting a run is only saved as a part of the aggregation, which there is none of then.
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 1, UseRunHistory: true, Aggregate: true, SaveAggregationOnly: true));
        _history.Changed += _ => throw new InvalidOperationException("Nobody expects this.");
        await ArmAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));
        await _capture.StartAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));
        await PresentAsync(CaptureOrchestrator.GatherLateFrames);
        await _capture.Work;

        Assert.Single(_writer.Requests);
        Assert.StartsWith("Capture saved", _capture.Status.Message);
    }

    /// <summary>Frames at 100 fps that the clock moves on by, but which do not arrive yet.</summary>
    private List<FrameSample> Withhold(int count)
    {
        var frames = new List<FrameSample>();

        for (var i = 0; i < count; i++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(10));
            frames.Add(new FrameSample { ProcessId = GamePid, TimeInSeconds = _source.Now, MsBetweenPresents = 10, SwapChainId = 1 });
        }

        return frames;
    }

    [Fact]
    public async Task Frames_that_arrive_later_than_the_usual_wait_are_in_the_capture()
    {
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 0));
        await ArmAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));
        await _capture.StartAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));
        var late = Withhold(100);
        await _capture.StopAsync();
        late.AddRange(Withhold(2));

        _time.Advance(CaptureOrchestrator.GatherLateFrames);
        await Task.Delay(50);
        Assert.Equal(CaptureStates.Processing, _capture.Status.State);

        late.ForEach(frame => _source.Emit(GamePid, frame));
        await _capture.Work.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2.0, Assert.Single(_history.Snapshot().Runs).DurationSeconds, 1);
    }

    [Fact]
    public async Task A_capture_time_that_counts_from_a_frame_after_a_pause_is_waited_for()
    {
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 1));
        await ArmAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));
        await _capture.StartAsync();

        // The first frame comes after 0.71 s, so the capture ends 0.71 s after its time ran out.
        _time.Advance(TimeSpan.FromMilliseconds(700));
        await PresentAsync(TimeSpan.FromMilliseconds(500));
        await Eventually.True(() => _capture.Status.State == CaptureStates.Processing, "the capture time did not stop it");
        var late = Withhold(60);

        _time.Advance(CaptureOrchestrator.GatherLateFrames);
        await Task.Delay(50);
        Assert.Equal(CaptureStates.Processing, _capture.Status.State);

        late.ForEach(frame => _source.Emit(GamePid, frame));
        await _capture.Work.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1.0, Assert.Single(_history.Snapshot().Runs).DurationSeconds, 2);
    }

    [Fact]
    public async Task A_game_that_shows_no_frame_after_the_end_is_not_waited_for_without_a_limit()
    {
        await ArmAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));
        await _capture.StartAsync();
        await PresentAsync(TimeSpan.FromSeconds(2));
        await _capture.StopAsync();

        _time.Advance(CaptureOrchestrator.GatherLateFrames);
        await Task.Delay(50);
        Assert.Equal(CaptureStates.Processing, _capture.Status.State);

        _time.Advance(CaptureOrchestrator.GatherLateFramesLimit);
        await _capture.Work.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.StartsWith("Run 1 saved", _capture.Status.Message);
    }

    [Fact]
    public async Task A_game_that_ends_after_the_stop_is_not_waited_for_any_longer()
    {
        await ArmAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));
        await _capture.StartAsync();
        await PresentAsync(TimeSpan.FromSeconds(2));
        await _capture.StopAsync();
        _source.Exit(GamePid);

        _time.Advance(CaptureOrchestrator.GatherLateFrames);
        await _capture.Work.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.StartsWith("Run 1 saved", _capture.Status.Message);
    }

    [Fact]
    public async Task Frames_from_before_the_request_do_not_count()
    {
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 1));
        await ArmAsync();

        // Five seconds at 50 fps before the request, then 100 fps: only the 100 fps frames count.
        await PresentAsync(TimeSpan.FromSeconds(5), frameMs: 20);

        // The request falls between two frames, as it does in a game: the last 50 fps frame is the
        // one in flight, and the cut drops it.
        _time.Advance(TimeSpan.FromMilliseconds(5));
        await _capture.StartAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));
        await PresentAsync(CaptureOrchestrator.GatherLateFrames);
        await _capture.Work;

        var run = Assert.Single(_history.Snapshot().Runs);
        Assert.Equal(100, run.Average, 1);
    }

    [Fact]
    public async Task Without_frames_in_the_window_no_run_is_written()
    {
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 1));
        await ArmAsync();
        await _capture.StartAsync();

        _time.Advance(TimeSpan.FromSeconds(1));
        await Eventually.True(() => _capture.Status.State == CaptureStates.Processing);
        _time.Advance(CaptureOrchestrator.GatherLateFrames + CaptureOrchestrator.GatherLateFramesLimit);
        await _capture.Work;

        Assert.StartsWith("No run was saved", _capture.Status.Message);
        Assert.Empty(_writer.Requests);
        Assert.Contains(_capture.Log, entry => entry.Level == "warning");
    }

    [Fact]
    public async Task A_capture_the_database_does_not_take_says_that_it_is_a_file_and_why()
    {
        _writer.Problem = "The drive the database is on is full.";
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 1));
        await ArmAsync();
        await PresentAsync(TimeSpan.FromSeconds(0.5));
        await _capture.StartAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));
        await PresentAsync(CaptureOrchestrator.GatherLateFrames);
        await _capture.Work;

        Assert.Matches("^Run 1 saved as a file in the capture folder · 1[.]0 s · 10. frames[.] The drive the database is on is full[.]$", _capture.Status.Message);
        Assert.Contains(_capture.Log, entry => entry.Level == "warning" && entry.Text == _capture.Status.Message);
        Assert.Equal("record-1.json", Assert.Single(_history.Snapshot().Runs).FileName);
    }

    [Fact]
    public async Task Saving_the_aggregation_only_stores_one_record_for_the_whole_history()
    {
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 1, HistoryRuns: 2, Aggregate: true, SaveAggregationOnly: true));
        await ArmAsync();

        for (var run = 0; run < 2; run++)
        {
            await PresentAsync(TimeSpan.FromSeconds(0.5));
            await _capture.StartAsync();
            await PresentAsync(TimeSpan.FromSeconds(1));
            await PresentAsync(CaptureOrchestrator.GatherLateFrames);
            await _capture.Work;
        }

        var written = Assert.Single(_writer.Requests);
        Assert.Equal(2, written.Runs.Count);
        Assert.Null(_history.Snapshot().AggregatedFileName);
    }

    [Fact]
    public async Task Every_frame_of_the_target_reaches_a_listener()
    {
        var seen = 0;
        using var listener = _capture.AddFrameListener(_ => Interlocked.Increment(ref seen));

        await ArmAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(100, Volatile.Read(ref seen));
    }
    private const string Gone = "PresentMon ended unexpectedly (exit code 0), so there are no frames. CapFrameX starts it again by itself.";

    private static PresentingProcess Game => new(GamePid, "Game", "DXGI") { Activity = Activities.Of() };

    [Fact]
    public async Task A_source_that_is_gone_disarms_the_capture_and_says_why_until_it_is_back()
    {
        await ArmAsync();

        _source.Lose(Gone);

        await Eventually.True(() => _capture.Status.State == CaptureStates.Idle, "it stayed armed on a source that is gone");
        Assert.Equal((false, Gone), (_capture.Status.Available, _capture.Status.UnavailableReason));
        Assert.Equal(Gone, (await _capture.StartAsync()).Problem);
        Assert.Contains(_events.Events, e => e.Payload is CaptureStatusDto { State: CaptureStates.Idle, UnavailableReason: Gone });

        _source.Availability = PlatformAvailability.Available;
        _source.Processes.Add(Game);
        _time.Advance(CaptureProcessList.PollInterval);

        await Eventually.True(() => _capture.Status.State == CaptureStates.Armed, "the frames came again and nobody took them");
        await PresentAsync(TimeSpan.FromSeconds(1));
        Assert.Null(_capture.Status.UnavailableReason);
    }

    [Fact]
    public async Task A_source_back_before_the_list_was_asked_again_arms_the_capture_all_the_same()
    {
        // The target never changes for the list, so nothing but the refresh itself can take it up again.
        await ArmAsync();
        _source.Lose(Gone);
        await Eventually.True(() => _capture.Status.State == CaptureStates.Idle);

        _source.Availability = PlatformAvailability.Available;
        _source.Processes.Add(Game);
        Assert.Equal(GamePid, _list.Target?.ProcessId);
        _time.Advance(CaptureProcessList.PollInterval);

        await Eventually.True(() => _source.SubscriptionsOf(GamePid).Count == 1, "nobody subscribed again");
        await Eventually.True(() => _capture.Status.State == CaptureStates.Armed);
    }

    [Fact]
    public async Task What_the_source_says_about_itself_is_passed_on_without_a_target_too()
    {
        _lease = _list.Acquire();
        await Eventually.True(() => _list.Current.Watching);

        _source.Lose(Gone);
        _time.Advance(CaptureProcessList.PollInterval);

        await Eventually.True(
            () => _events.Events.Any(e => e.Payload is CaptureStatusDto { UnavailableReason: Gone }), "the view was never told");

        _source.Availability = PlatformAvailability.Available;
        _time.Advance(CaptureProcessList.PollInterval);

        await Eventually.True(
            () => _events.Events[^1].Payload is CaptureStatusDto { UnavailableReason: null }, "the view was never told that it is over");
    }

    [Fact]
    public async Task A_capture_whose_source_is_gone_ends_with_what_it_has_and_says_why()
    {
        // Until stopped: without an end of its own it would run for ever.
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 0));
        await ArmAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));
        await _capture.StartAsync();
        await PresentAsync(TimeSpan.FromSeconds(3));

        _source.Lose(Gone);

        // On the clock as it stands: there are no late frames to wait for.
        await Eventually.True(() => _capture.Status.State == CaptureStates.Idle, "the capture went on without frames");

        var run = Assert.Single(_history.Snapshot().Runs);
        Assert.Equal(3.0, run.DurationSeconds, 1);
        Assert.Single(_writer.Requests);
        Assert.StartsWith("Run 1 saved", _capture.Status.Message);
        Assert.EndsWith("It ended early: " + Gone, _capture.Status.Message);
        Assert.Equal(("warning", _capture.Status.Message), (_capture.Log[^1].Level, _capture.Log[^1].Text));

        // The next one is an ordinary one again.
        _source.Availability = PlatformAvailability.Available;
        _source.Processes.Add(Game);
        _time.Advance(CaptureProcessList.PollInterval);
        await Eventually.True(() => _capture.Status.State == CaptureStates.Armed);
        await PresentAsync(TimeSpan.FromSeconds(1));
        await _capture.StartAsync();
        await PresentAsync(TimeSpan.FromSeconds(2));
        await _capture.StopAsync();
        await PresentAsync(CaptureOrchestrator.GatherLateFrames);
        await _capture.Work;

        Assert.StartsWith("Run 2 saved", _capture.Status.Message);
        Assert.DoesNotContain("early", _capture.Status.Message);
    }

    [Fact]
    public async Task A_capture_whose_game_ends_does_not_wait_for_its_time()
    {
        _settings.Set(new CaptureSettingsPatch(CaptureTimeSeconds: 600));
        await ArmAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));
        await _capture.StartAsync();
        await PresentAsync(TimeSpan.FromSeconds(2));

        _source.Exit(GamePid);

        await Eventually.True(() => _capture.Status.State == CaptureStates.Idle, "the capture waited for a game that is gone");
        Assert.Equal(2.0, Assert.Single(_history.Snapshot().Runs).DurationSeconds, 1);
        Assert.EndsWith("It ended early: The game ended.", _capture.Status.Message);
    }

    [Fact]
    public async Task A_source_that_is_gone_during_the_delay_cancels_the_capture()
    {
        _settings.Set(new CaptureSettingsPatch(StartDelaySeconds: 5));
        await ArmAsync();
        await _capture.StartAsync();

        _source.Lose(Gone);

        await Eventually.True(() => _capture.Status.State == CaptureStates.Idle, "the delay ran on");
        Assert.Equal("Capture canceled. " + Gone, _capture.Status.Message);
        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.Empty(_writer.Requests);
        Assert.Equal(CaptureStates.Idle, _capture.Status.State);
    }
}
