using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Api.Services;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.App;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace CapFrameX.Service.Api.Tests;

/// <summary>
/// The capture over HTTP: the guard, the process list, pinning, start and stop, the history and the
/// settings, and what the event stream hears.
/// </summary>
public sealed class CaptureEndpointTests : IAsyncLifetime
{
    private const int Game = 4242;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly CaptureApiFactory _factory = new();

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => _factory.DisposeAsync();

    private CaptureOrchestrator Capture => _factory.Services.GetRequiredService<CaptureOrchestrator>();

    private async Task<T> GetAsync<T>(string path) =>
        (await _factory.CreateCaller().GetFromJsonAsync<T>(path, Json))!;

    private async Task ArmAsync()
    {
        _factory.Source.Processes.Add(new PresentingProcess(Game, "Game", "DXGI"));

        // Reading the list is what starts the frame source.
        await GetAsync<CaptureProcessesDto>("/api/capture/processes");
        await Until(() => Capture.Status.State == CaptureStates.Armed && _factory.Source.IsSubscribed(Game));
    }

    private async Task PresentAsync(TimeSpan duration)
    {
        var expected = Capture.FramesReceived + (long)(duration.TotalMilliseconds / 10);
        _factory.Source.Present(Game, 10, duration);
        await Until(() => Capture.FramesReceived >= expected);
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "the condition never held");
            await Task.Delay(5);
        }
    }

    [Theory]
    [InlineData("GET", "/api/capture/state")]
    [InlineData("GET", "/api/capture/processes")]
    [InlineData("POST", "/api/capture/start")]
    [InlineData("POST", "/api/capture/stop")]
    [InlineData("PATCH", "/api/capture/settings")]
    public async Task Without_the_token_every_capture_route_answers_401(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        var response = await _factory.CreateCaller(token: null).SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task What_the_PC_does_not_know_of_itself_is_not_made_up() =>
        // This host has nobody to ask, and says so instead of failing.
        Assert.Equal(new SystemSwitchesDto(null, null, null, true), await GetAsync<SystemSwitchesDto>("/api/app/system"));

    [Fact]
    public async Task The_capability_says_the_capture_is_available_and_which_metrics_its_source_delivers()
    {
        var response = await GetAsync<CapabilitiesResponse>("/api/capabilities");

        var capture = Assert.Single(response.Capabilities, c => c.Id == CapabilityIds.Capture);
        Assert.Equal(CapabilityStates.Available, capture.State);
        Assert.Contains("ScriptedMon", capture.Name);
        Assert.Equal(CapabilityStates.Available, response.Capabilities.Single(c => c.Id == "frames.gpuBusy").State);
        Assert.Equal(CapabilityStates.Unavailable, response.Capabilities.Single(c => c.Id == "frames.displayChange").State);
    }

    [Fact]
    public async Task An_idle_capture_says_why_it_cannot_start()
    {
        var state = await GetAsync<CaptureStatusDto>("/api/capture/state");
        Assert.Equal(CaptureStates.Idle, state.State);
        Assert.True(state.Available);

        var response = await _factory.CreateCaller().PostAsync("/api/capture/start", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("watched", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Reading_the_process_list_starts_the_source_and_lists_the_target_on_top()
    {
        _factory.Source.Processes.Add(new PresentingProcess(1, "Discord", "DXGI"));
        _factory.Source.Processes.Add(new PresentingProcess(Game, "Game", "DXGI"));

        await GetAsync<CaptureProcessesDto>("/api/capture/processes");
        await Until(() => _factory.Source.ActiveWatches == 1);
        await Until(() => Capture.Status.Target?.ProcessId == Game);

        var processes = await GetAsync<CaptureProcessesDto>("/api/capture/processes");

        Assert.True(processes.Watching);
        Assert.Equal(Game, processes.Processes[0].ProcessId);
        Assert.True(processes.Processes[0].IsTarget);
        Assert.True(processes.Processes.Single(p => p.Name == "Discord").Ignored);
        Assert.Contains("Discord", processes.IgnoredNames);
    }

    [Fact]
    public async Task A_listed_process_can_be_pinned_and_an_unlisted_one_cannot()
    {
        _factory.Source.Processes.Add(new PresentingProcess(Game, "Game", "DXGI"));
        _factory.Source.Processes.Add(new PresentingProcess(77, "Other", "DXGI"));
        await GetAsync<CaptureProcessesDto>("/api/capture/processes");
        await Until(() => _factory.Source.ActiveWatches == 1);

        var pinned = await _factory.CreateCaller().PutAsJsonAsync("/api/capture/target", new CaptureTargetRequest(77));
        var missing = await _factory.CreateCaller().PutAsJsonAsync("/api/capture/target", new CaptureTargetRequest(5));

        Assert.Equal(HttpStatusCode.OK, pinned.StatusCode);
        var list = await pinned.Content.ReadFromJsonAsync<CaptureProcessesDto>(Json);
        Assert.Equal(77, list!.Target?.ProcessId);
        Assert.True(list.Target!.Pinned);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var unpinned = await _factory.CreateCaller().DeleteFromJsonAsync<CaptureProcessesDto>("/api/capture/target", Json);
        Assert.False(unpinned!.Target?.Pinned ?? false);
    }

    [Fact]
    public async Task A_capture_runs_through_the_API_and_the_event_stream_hears_it()
    {
        await using var events = _factory.Services.GetRequiredService<BridgeEventStream>().Subscribe();

        await _factory.CreateCaller().PatchAsJsonAsync("/api/capture/settings", new CaptureSettingsPatch(CaptureTimeSeconds: 0));
        await ArmAsync();
        await PresentAsync(TimeSpan.FromSeconds(1));

        var start = await _factory.CreateCaller().PostAsync("/api/capture/start", null);
        Assert.Equal(HttpStatusCode.Accepted, start.StatusCode);
        Assert.Equal(CaptureStates.Capturing, (await start.Content.ReadFromJsonAsync<CaptureStatusDto>(Json))!.State);

        var again = await _factory.CreateCaller().PostAsync("/api/capture/start", null);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        await PresentAsync(TimeSpan.FromSeconds(2));
        var stop = await _factory.CreateCaller().PostAsync("/api/capture/stop", null);
        Assert.Equal(HttpStatusCode.Accepted, stop.StatusCode);

        await PresentAsync(CaptureOrchestrator.GatherLateFrames);
        await Capture.Work;

        var history = await GetAsync<CaptureHistoryDto>("/api/capture/history");
        var run = Assert.Single(history.Runs);
        Assert.Equal(100, run.Average, 0);

        var log = await GetAsync<List<CaptureLogEntryDto>>("/api/capture/log");
        Assert.Contains(log, entry => entry.Text.StartsWith("Run 1", StringComparison.Ordinal));

        var types = new List<string>();

        while (events.Reader.TryRead(out var envelope))
        {
            types.Add(envelope.Type);
        }

        Assert.Contains(BridgeEventTypes.CaptureStatusChanged, types);
        Assert.Contains(BridgeEventTypes.CaptureHistoryChanged, types);

        var reset = await _factory.CreateCaller().DeleteFromJsonAsync<CaptureHistoryDto>("/api/capture/history", Json);
        Assert.Empty(reset!.Runs);
    }

    [Fact]
    public async Task Stopping_with_nothing_running_is_a_conflict()
    {
        var response = await _factory.CreateCaller().PostAsync("/api/capture/stop", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task The_capture_settings_are_a_section_of_the_settings()
    {
        var patched = await _factory.CreateCaller().PatchAsJsonAsync(
            "/api/capture/settings", new CaptureSettingsPatch(Hotkey: "ctrl+f9", StartDelaySeconds: 3));
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);

        var settings = await GetAsync<AppSettingsDto>("/api/settings");

        Assert.Equal("Ctrl+F9", settings.Capture?.Hotkey);
        Assert.Equal(3, settings.Capture?.StartDelaySeconds);

        // And the other way round: the shared settings endpoint changes the section too.
        await _factory.CreateCaller().PatchAsJsonAsync("/api/settings", new AppSettingsPatch(Capture: new CaptureSettingsPatch(HistoryRuns: 5)));

        Assert.Equal(5, (await GetAsync<CaptureSettingsDto>("/api/capture/settings")).HistoryRuns);
    }

    [Fact]
    public async Task A_bad_setting_is_refused_with_every_fault()
    {
        var response = await _factory.CreateCaller().PatchAsJsonAsync(
            "/api/capture/settings", new CaptureSettingsPatch(Hotkey: "Hyper+F1", HistoryRuns: 99));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Hyper+F1", body);
        Assert.Contains("historyRuns", body);
    }

    [Fact]
    public async Task The_ignore_list_can_be_changed()
    {
        _factory.Source.Processes.Add(new PresentingProcess(Game, "Game", "DXGI"));
        await GetAsync<CaptureProcessesDto>("/api/capture/processes");
        await Until(() => _factory.Source.ActiveWatches == 1);

        var ignored = await _factory.CreateCaller().PostAsJsonAsync("/api/capture/ignore", new CaptureIgnoreRequest("Game.exe"));
        var list = await ignored.Content.ReadFromJsonAsync<CaptureProcessesDto>(Json);

        Assert.Null(list!.Target);
        Assert.True(list.Processes.Single().Ignored);

        var restored = await _factory.CreateCaller().DeleteFromJsonAsync<CaptureProcessesDto>("/api/capture/ignore/Game", Json);
        Assert.Equal(Game, restored!.Target?.ProcessId);
    }
}

/// <summary>A host whose frame source cannot run here.</summary>
public sealed class UnavailableCaptureEndpointTests : IAsyncLifetime
{
    private const string Reason = "Capture on this platform needs a frame source this service does not have yet.";

    private readonly CaptureApiFactory _factory = new() { UnavailableReason = Reason };

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task The_capability_is_unavailable_with_the_reason_and_start_answers_409_with_it()
    {
        var capabilities = await _factory.CreateCaller().GetFromJsonAsync<CapabilitiesResponse>("/api/capabilities");
        var capture = Assert.Single(capabilities!.Capabilities, c => c.Id == CapabilityIds.Capture);

        Assert.Equal(CapabilityStates.Unavailable, capture.State);
        Assert.Equal(Reason, capture.Reason);

        var start = await _factory.CreateCaller().PostAsync("/api/capture/start", null);

        Assert.Equal(HttpStatusCode.Conflict, start.StatusCode);
        Assert.Contains(Reason, await start.Content.ReadAsStringAsync());

        var state = await _factory.CreateCaller().GetFromJsonAsync<CaptureStatusDto>("/api/capture/state");
        Assert.False(state!.Available);
        Assert.Equal(Reason, state.UnavailableReason);
    }
}
