using System.Globalization;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Application.Power;
using CapFrameX.Service.Application.SystemInfo;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>What an overlay command came to.</summary>
/// <param name="Accepted">Whether it was carried out.</param>
/// <param name="Problem">Why not, in words; <c>null</c> when it was.</param>
/// <param name="Unknown">Whether it named a design there is none of.</param>
/// <param name="State">The overlay after it.</param>
public readonly record struct OverlayCommandResult(bool Accepted, string? Problem, bool Unknown, OverlayStateDto State);

/// <summary>
/// Drives the platform's overlay (<see cref="IOverlayBackend"/>): which design, in which process,
/// with which values.
/// </summary>
/// <remarks>
/// <para>
/// The process is the capture target, so the overlay shows the game a capture would record. While a
/// design is active and shown, the process list is watched, the target's frames are counted and the
/// sensors the design reads - those and no others - are leased; once per
/// <see cref="RefreshInterval"/> their values go to the backend. Switched off, the overlay keeps its
/// place in the game and nothing is read for it: the backend keeps the last target, so its renderer
/// there stays ready and shows the overlay again at once, as 1.x's do.
/// </para>
/// <para>
/// A design is one of the user's profiles (<see cref="OverlayProfiles"/>) or a shipped one. Which is
/// active, and whether it is shown, outlives the service (<see cref="OverlaySelection"/>).
/// </para>
/// </remarks>
public sealed class OverlayCoordinator : IAsyncDisposable
{
    /// <summary>How often the values are renewed: CapFrameX 1.x's default overlay refresh.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

    private static readonly IReadOnlyList<string> NoKeys = [];

    private readonly IOverlayBackend _backend;
    private readonly OverlayPresets _presets;
    private readonly OverlayProfiles? _profiles;
    private readonly OverlaySelection? _selection;
    private readonly RunHistory? _history;

    // Describing the history measures every frame of every run, so it is done once after a change.
    private Lazy<CaptureHistoryDto>? _runs;

    private readonly IPlatformInfo? _platform;
    private readonly CaptureProcessList _processes;
    private readonly CaptureOrchestrator _capture;
    private readonly Func<SensorHub> _hub;
    private readonly DemandRegistry _demand;
    private readonly ICaptureSettings _settings;
    private readonly IOverlaySettings? _placement;
    private readonly OverlayShownDesigns? _designs;
    private readonly SystemInformation? _system;
    private readonly PowerMeasurement? _power;
    private readonly IBridgeEventPublisher _events;
    private readonly AnalysisSettings _analysis;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    private readonly SemaphoreSlim _commands = new(1, 1);
    private readonly SemaphoreSlim _following = new(1, 1);
    private readonly SemaphoreSlim _placing = new(1, 1);
    private readonly Lock _gate = new();
    private OverlayDesign? _design;

    // The design as the backend has it: as this PC shows it, once its sensors are known.
    private OverlayDesign? _drawn;
    private bool _visible = true;

    // Switched off in the settings: a design may be active, and nothing of it exists.
    private bool _off;
    private OverlayOptions? _placed;
    private IDisposable? _frames;
    private OverlaySession? _session;
    private int? _target;
    private OverlayStateDto? _announced;
    private bool _commanded;
    private string? _withheld; // why the remembered design is not shown, as it was logged last
    private bool _disposed;

    /// <summary>Creates the coordinator; nothing is shown and nothing is read.</summary>
    public OverlayCoordinator(
        IOverlayBackend backend,
        OverlayPresets presets,
        CaptureProcessList processes,
        CaptureOrchestrator capture,
        Func<SensorHub> hub,
        DemandRegistry demand,
        ICaptureSettings settings,
        IBridgeEventPublisher events,
        AnalysisSettings analysis,
        TimeProvider? time = null,
        ILogger<OverlayCoordinator>? logger = null,
        OverlayProfiles? profiles = null,
        OverlaySelection? selection = null,
        RunHistory? history = null,
        IPlatformInfo? platform = null,
        IOverlaySettings? placement = null,
        OverlayShownDesigns? designs = null,
        SystemInformation? system = null,
        PowerMeasurement? power = null)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _presets = presets ?? throw new ArgumentNullException(nameof(presets));
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        _demand = demand ?? throw new ArgumentNullException(nameof(demand));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _analysis = analysis ?? throw new ArgumentNullException(nameof(analysis));
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<OverlayCoordinator>.Instance;
        _profiles = profiles;
        _selection = selection;
        _history = history;
        _platform = platform;
        _placement = placement;
        _designs = designs;
        _system = system;
        _power = power;

        if (_history is not null)
        {
            ForgetRuns();
            _history.Changed += OnHistoryChanged;
            _settings.Changed += OnCaptureSettingsChanged;
        }

        if (_placement is not null)
        {
            _placement.Changed += OnPlacementChanged;
        }

        _backend.StateChanged += Announce;
        _processes.TargetChanged += OnTargetChanged;
        _capture.StatusChanged += OnCaptureStatusChanged;
    }

    /// <summary>The overlay as it stands.</summary>
    public OverlayStateDto State
    {
        get
        {
            lock (_gate)
            {
                return Describe();
            }
        }
    }

    /// <summary>Changes what is shown.</summary>
    /// <param name="request">The design, whether it is shown, or both.</param>
    /// <param name="cancellationToken">Cancels the command before it begins.</param>
    public async Task<OverlayCommandResult> SetAsync(OverlayActiveRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await _commands.WaitAsync(cancellationToken);

        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            _commanded = true;

            var design = _design;

            if (request.ProfileId is { } id)
            {
                if (id.Length == 0)
                {
                    design = null;
                }
                else if (Find(id) is { } found)
                {
                    design = found;
                }
                else
                {
                    return new OverlayCommandResult(false, $"There is no overlay design '{id}'.", Unknown: true, State);
                }
            }

            if (design is not null && _backend.Availability is { IsAvailable: false } unavailable)
            {
                return new OverlayCommandResult(false, unavailable.Reason ?? "This machine cannot show an overlay.", false, State);
            }

            await ApplyAsync(design, request.Visible);
            Remember();

            return new OverlayCommandResult(true, null, false, State);
        }
        catch (OverlaySceneException exception)
        {
            return new OverlayCommandResult(false, exception.Message, false, State);
        }
        finally
        {
            _commands.Release();
        }
    }

    /// <summary>
    /// Shows what was active when the service ended, unless somebody has asked for something since it
    /// started. What was remembered stays remembered, also where it cannot be shown now.
    /// </summary>
    /// <param name="cancellationToken">Cancels it before it begins.</param>
    /// <returns>
    /// Whether that is settled. Not where the backend cannot show anything at the moment, which passes: a daemon that starts
    /// later, a CapFrameX 1.x that is still running.
    /// </returns>
    public async Task<bool> RestoreAsync(CancellationToken cancellationToken = default)
    {
        await _commands.WaitAsync(cancellationToken);

        try
        {
            if (_disposed || _commanded || _selection?.Read() is not { ProfileId: { Length: > 0 } id } selected)
            {
                return true;
            }

            if (_backend.Availability is { IsAvailable: false } unavailable)
            {
                if (_withheld != unavailable.Reason)
                {
                    _logger.LogInformation("Overlay: {Design} is not shown for now: {Reason}", id, unavailable.Reason);
                    _withheld = unavailable.Reason;
                }

                return false;
            }

            if (Find(id) is { } design)
            {
                await ApplyAsync(design, selected.Visible);
            }
            else
            {
                _logger.LogInformation("Overlay: the design that was active last, {Design}, is not there any more.", id);
            }
        }
        catch (OverlaySceneException exception)
        {
            _logger.LogWarning("Overlay: the design that was active last cannot be shown: {Reason}", exception.Message);
        }
        finally
        {
            _commands.Release();
        }

        return true;
    }

    /// <summary>
    /// Takes over a change of a profile: the active one is shown as it is now, and the overlay ends with
    /// the profile it shows.
    /// </summary>
    /// <param name="id">The profile that was changed or deleted.</param>
    public async Task FollowProfileAsync(string id)
    {
        await _commands.WaitAsync();

        try
        {
            if (_disposed || _design?.Id != id)
            {
                return;
            }

            var design = Find(id);

            await ApplyAsync(design, design is null ? null : _visible);

            if (design is null)
            {
                Remember();
            }
        }
        catch (OverlaySceneException exception)
        {
            // The renderer keeps the design it has.
            _logger.LogWarning("Overlay: the changed design {Design} cannot be shown: {Reason}", id, exception.Message);
        }
        finally
        {
            _commands.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        OverlaySession? session;

        await _commands.WaitAsync();

        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _frames?.Dispose();
            _frames = null;

            lock (_gate)
            {
                session = _session;
                _session = null;
                _design = null;
                _drawn = null;
            }
        }
        finally
        {
            _commands.Release();
        }

        if (_history is not null)
        {
            _history.Changed -= OnHistoryChanged;
            _settings.Changed -= OnCaptureSettingsChanged;
        }

        if (_placement is not null)
        {
            _placement.Changed -= OnPlacementChanged;
        }

        _backend.StateChanged -= Announce;
        _processes.TargetChanged -= OnTargetChanged;
        _capture.StatusChanged -= OnCaptureStatusChanged;
        session?.Dispose();
    }

    /// <summary>What the session keys of a design say; a text, a number or nothing.</summary>
    internal object? SessionValue(string key)
    {
        switch (key)
        {
            case "processName":
                return TargetProcess?.Name;

            case "graphicsApi":
                return TargetProcess?.GraphicsApi;

            case "presentMode":
                return TargetProcess?.PresentMode;

            case "gpuDriver":
                return TargetProcess is { } game ? game.GpuDriver ?? _system?.Now(game.GpuName).GraphicsDriver : null;

            case "resolution":
                return _backend.State is { Width: > 0, Height: > 0 } picture ? $"{picture.Width}x{picture.Height}" : null;

            case "hookStatus":
                // 1.x's words for the state of its renderer in the game.
                return _backend.State.Delivery switch
                {
                    OverlayDelivery.Drawing => "Active",
                    OverlayDelivery.Hidden => "Hidden",
                    OverlayDelivery.Waiting => "Waiting",
                    OverlayDelivery.Unreachable => "Unavailable",
                    OverlayDelivery.Off => "Off",
                    _ => "Error",
                };

            case "systemTime":
                return _time.GetLocalNow().ToString("HH:mm", CultureInfo.InvariantCulture);

            case "osVersion":
                return _platform?.Description;

            case "mainboardName":
                return _system?.Now().Mainboard;

            case "ramDescription":
                return _system?.Now().Memory;

            case "runHistoryTable":
                return Runs is { } table ? OverlayRunHistory.Table(table, _analysis.FpsValuesRoundingDigits) : null;

            case "runHistory":
                return Runs is { } list ? OverlayRunHistory.Runs(list, _analysis.FpsValuesRoundingDigits) : null;

            case "runAggregation":
                return Runs is { } done ? OverlayRunHistory.Result(done, _analysis.FpsValuesRoundingDigits) : null;

            case "runCount":
                return (double?)Runs?.Runs.Count;

            case "runOutlierCount":
                return (double?)Runs?.Runs.Count(run => run.Outlier);

            case "captureStatus":
                return _capture.Status.State switch
                {
                    CaptureStates.Armed => "Ready",
                    CaptureStates.Delay => "Starting",
                    CaptureStates.Capturing => "Capturing",
                    CaptureStates.Processing => "Processing",
                    _ => "No target",
                };

            case "captureTimer":
                var status = _capture.Status;

                return status.DelayRemainingSeconds is { } remaining ? -Math.Ceiling(remaining)
                    : status.ElapsedSeconds is { } elapsed ? Math.Floor(elapsed)
                    : 0d;

            default:
                return _backend.GameReadings.Contains(key) ? _backend.ReadGame(key) : _power?.Now(key);
        }
    }

    /// <summary>The keys only some hosts can answer: what the backend reads in the game, and what a power measurement device says.</summary>
    internal IReadOnlyCollection<string> MoreReadings =>
        _power?.Availability.IsAvailable == true ? [.. _backend.GameReadings, .. PowerMeasurement.OverlayKeys] : _backend.GameReadings;

    /// <summary>The run history as it stands; <c>null</c> where the host has none.</summary>
    private CaptureHistoryDto? Runs => Volatile.Read(ref _runs)?.Value;

    private void ForgetRuns() => Volatile.Write(ref _runs, new Lazy<CaptureHistoryDto>(_history!.Snapshot));

    private void OnHistoryChanged(CaptureHistoryDto history) => ForgetRuns();

    // Which metric the deviations are of, for example: the runs stay, their description does not.
    private void OnCaptureSettingsChanged(CaptureSettingsDto settings) => ForgetRuns();

    /// <summary>The target as the process list describes it.</summary>
    internal CaptureProcessDto? TargetProcess => _processes.Current.Processes.FirstOrDefault(process => process.IsTarget);

    /// <summary>Tells the event stream when the state is another one.</summary>
    internal void Announce()
    {
        OverlayStateDto state;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            state = Describe();

            if (_announced is { } last && Same(last, state))
            {
                return;
            }

            _announced = state;
        }

        _events.Publish(BridgeEventTypes.OverlayStateChanged, state);
    }

    /// <summary>The user's profile of an id, else the shipped design of it.</summary>
    private OverlayDesign? Find(string id) => _profiles?.Find(id) ?? _presets.Find(id);

    private void Remember() => _selection?.Write(new SelectedOverlay(_design?.Id, _visible));

    /// <summary>Makes a design the active one. Under the command gate.</summary>
    private async Task ApplyAsync(OverlayDesign? design, bool? visible)
    {
        // Switched off in the settings, a design is active as before, and for everything below there is none.
        var active = design;
        var off = _placement?.SwitchedOff == true;
        var shown = visible ?? ((!ReferenceEquals(active, _design) && active is not null) || _visible);

        design = off ? null : active;

        var changed = !ReferenceEquals(design, Running);
        var drawn = changed ? design : _drawn;

        // Nobody has to wait for the sensors: where they are not known yet, the session finds them and has the design
        // drawn again. One that is switched off looks for none.
        if (design is not null && shown && (changed || _session is null) && _designs?.ForThisPcAsync(design) is { IsCompletedSuccessfully: true } known)
        {
            drawn = known.Result;
        }

        // Before the design goes out, so that none is ever drawn without what is known of this PC.
        var ahead = drawn is not null && shown && (changed || _session is null) ? await ReadAheadAsync(drawn) : null;

        if (changed || drawn?.TemplateJson != _drawn?.TemplateJson)
        {
            if (design is not null)
            {
                await PlaceAsync(design);
            }

            // The one step that can fail; the overlay shown so far is still whole then.
            await _backend.ApplyAsync(drawn?.TemplateJson, CancellationToken.None);
        }

        // One reader of the frames for everybody: the capture reads those of the target while something needs them, and the numbers of
        // the overlay come from there as well. A design that is switched off hears of them as long as they come for another reason.
        if (design is null)
        {
            _frames?.Dispose();
            _frames = null;
        }
        else
        {
            _frames ??= _capture.AddFrameListener(_backend.OnFrame);
        }

        OverlaySession? ended = null;

        lock (_gate)
        {
            _design = active;
            _off = off;
            _drawn = drawn;
            _visible = shown;

            if (changed || !_visible)
            {
                ended = _session;
                _session = null;
            }
        }

        // The next one begins before the last one ends, so that the frames go on being counted.
        var session = drawn is not null && _visible && _session is null
            ? new OverlaySession(this, drawn, _backend, _processes, _capture, _hub, _demand, _analysis, _time, _logger, ended, ahead)
            : null;

        ended?.Dispose();

        if (session is not null)
        {
            lock (_gate)
            {
                _session = session;
            }

            // Before anything else the overlay gets values, if only of the frames: without fresh
            // ones it would not be drawn, and finding the sensors can take seconds the first time.
            await session.RefreshAsync();
            session.Start();
        }

        await FollowTargetAsync(settled: false);
        await UpdateVisibilityAsync();
        Announce();
    }

    /// <summary>The GPU the last target presented on: the next one mostly does as well, and says so once it is known.</summary>
    internal string? Gpu { get; set; }

    private async Task<OverlayHeadStart?> ReadAheadAsync(OverlayDesign design)
    {
        try
        {
            return await OverlayHeadStart.ReadAsync(
                design,
                _hub(),
                _demand,
                _capture.Source.AvailableMetrics,
                TargetProcess?.GpuName ?? Gpu,
                MoreReadings,
                _time.TimestampFrequency,
                _session?.Readings);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "Overlay: the sensors could not be read before it is shown.");

            return null;
        }
    }

    /// <summary>Has the design drawn as this PC shows it, now that a session knows the sensors.</summary>
    /// <param name="session">The session.</param>
    /// <returns>The design as it is drawn from now on; <c>null</c> where it was drawn so already.</returns>
    internal async Task<OverlayDesign?> LayOutAsync(OverlaySession session)
    {
        if (_designs is null || _design is not { } asked || !_designs.DependsOnThisPc(asked))
        {
            return null;
        }

        await _commands.WaitAsync();

        try
        {
            // Another design, or none, since.
            if (_disposed || !ReferenceEquals(_session, session) || Running is not { } design)
            {
                return null;
            }

            var drawn = await _designs.ForThisPcAsync(design);

            if (drawn.TemplateJson == _drawn?.TemplateJson)
            {
                return null;
            }

            await _backend.ApplyAsync(drawn.TemplateJson, CancellationToken.None);

            lock (_gate)
            {
                _drawn = drawn;
            }

            return drawn;
        }
        catch (OverlaySceneException exception)
        {
            _logger.LogWarning("Overlay: {Design} cannot be laid out for this processor and is shown as it was saved: {Reason}", asked.Name, exception.Message);

            return null;
        }
        finally
        {
            _commands.Release();
        }
    }

    private void OnTargetChanged(CaptureTargetDto? target) => _ = FollowTargetAsync(settled: true);

    private void OnPlacementChanged() => _ = FollowPlacementAsync();

    /// <summary>Takes over another size, place or way. An overlay that is not active takes it with its design.</summary>
    private async Task FollowPlacementAsync()
    {
        await _commands.WaitAsync();

        try
        {
            if (_disposed || _design is null)
            {
                return;
            }

            if (_placement!.SwitchedOff != _off)
            {
                await ApplyAsync(_design, _visible);
            }

            await PlaceAsync();
        }
        catch (OverlaySceneException exception)
        {
            // Chosen while it was switched off, when nobody looked at it.
            _logger.LogWarning("Overlay: {Design} cannot be shown: {Reason}", _design!.Name, exception.Message);
            await ApplyAsync(null, null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "Overlay: its size and place could not be changed.");
        }
        finally
        {
            _commands.Release();
        }
    }

    /// <summary>
    /// Has the overlay where it belongs now: where the user has it, and a design that spares an OLED screen a few pixels from there.
    /// Asked at every refresh; the backend only hears of it when that is another place.
    /// </summary>
    /// <param name="design">The design; the running one where none is named.</param>
    internal async Task PlaceAsync(OverlayDesign? design = null)
    {
        await _placing.WaitAsync();

        try
        {
            var options = _placement?.Options ?? new OverlayOptions();

            if ((design ?? Running)?.PixelShift is { } shift)
            {
                var (now, second) = (_time.GetTimestamp(), _time.TimestampFrequency);

                options = shift.Move(options, (now / second * 1000) + (now % second * 1000 / second));
            }

            if (options != _placed)
            {
                await _backend.SetOptionsAsync(options, CancellationToken.None);
                _placed = options;
            }
        }
        finally
        {
            _placing.Release();
        }
    }

    /// <summary>The active design, unless the overlay is switched off in the settings.</summary>
    private OverlayDesign? Running => _off ? null : _design;

    private void OnCaptureStatusChanged(CaptureStatusDto status) => _ = UpdateVisibilityAsync();

    /// <summary>Hands the capture target on. A list without a target says nothing while nobody watches it,
    /// which is so while the overlay is switched off, and nothing yet when that has only just begun.</summary>
    /// <param name="settled">Whether a watched list without a target means that there is none.</param>
    internal async Task FollowTargetAsync(bool settled)
    {
        await _following.WaitAsync();

        try
        {
            int? target, before;

            lock (_gate)
            {
                var list = _processes.Current;

                before = _target;
                target = _target = Running is null ? null
                    : list.Target?.ProcessId ?? (settled && list.Watching ? null : before);
            }

            if (target != before)
            {
                await _backend.SetTargetAsync(target);
            }

            Announce();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "Overlay: the target could not be handed on.");
        }
        finally
        {
            _following.Release();
        }
    }

    private async Task UpdateVisibilityAsync()
    {
        try
        {
            bool shown;

            lock (_gate)
            {
                shown = Running is not null && _visible && !HiddenByCapture();
            }

            await _backend.SetVisibleAsync(shown);
            Announce();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "Overlay: it could not be shown or hidden.");
        }
    }

    private bool HiddenByCapture() =>
        _settings.Current.HideOverlayWhileCapturing && _capture.Status.State == CaptureStates.Capturing;

    private static bool Same(OverlayStateDto a, OverlayStateDto b) =>
        a with { UnboundKeys = NoKeys } == b with { UnboundKeys = NoKeys } && a.UnboundKeys.SequenceEqual(b.UnboundKeys);

    /// <summary>The state. Under the lock.</summary>
    private OverlayStateDto Describe()
    {
        var availability = _backend.Availability;
        var target = Running is null ? null : _processes.Target;
        var delivery = _backend.State;

        var (state, detail) = (_design, target) switch
        {
            (null, _) => (OverlayStates.Off, (string?)null),
            _ when _off => (OverlayStates.Off, "The overlay is switched off in its settings."),
            _ when !availability.IsAvailable => (OverlayStates.Waiting, availability.Reason),
            _ when !_visible => (OverlayStates.Hidden, null),
            _ when HiddenByCapture() => (OverlayStates.Hidden, "Hidden while the capture records."),

            // What would fail in any game is to be known before there is one.
            (_, null) when delivery.Delivery is OverlayDelivery.Failed => (OverlayStates.Failed, delivery.Detail),
            (_, null) => (OverlayStates.Waiting, _capture.Status.UnavailableReason ?? "No game is presenting."),
            _ => (Name(delivery.Delivery), delivery.Detail),
        };

        return new OverlayStateDto(
            availability.IsAvailable,
            availability.IsAvailable ? null : availability.Reason,
            _design?.Id,
            _design?.Name,
            _design is not null && _visible,
            state,
            detail,
            Running is null ? null : delivery.Path,
            target?.ProcessId,
            target?.ProcessName,
            delivery.Width > 0 ? delivery.Width : null,
            delivery.Height > 0 ? delivery.Height : null,
            _session?.UnboundKeys ?? NoKeys,
            state == OverlayStates.Drawing ? delivery.Warning : null);
    }

    private static string Name(OverlayDelivery delivery) => delivery switch
    {
        OverlayDelivery.Drawing => OverlayStates.Drawing,
        OverlayDelivery.Hidden => OverlayStates.Hidden,
        OverlayDelivery.Rejected => OverlayStates.Rejected,
        OverlayDelivery.Failed => OverlayStates.Failed,
        OverlayDelivery.Unreachable => OverlayStates.Unreachable,
        _ => OverlayStates.Waiting,
    };
}
