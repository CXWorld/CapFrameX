#nullable enable

using System;
using System.IO;
using System.Reactive.Subjects;
using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;
using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>
/// The overlay in the game by 1.9's ways: the hook in a game with Direct3D 11 or 12, CapFrameX's Vulkan layer in one with Vulkan.
/// </summary>
/// <remarks>
/// <para>
/// One part judges a process, and it is 1.9's <see cref="HookOverlayManager"/>: it tells the two kinds of games apart by the
/// runtime of their pictures and by what the layer says, brings the hook in or leaves it out, and learns what works in a game.
/// The layer needs nothing done, so it has no renderer of its own here; what it says is only put into words
/// (<see cref="VulkanLayerWords"/>), and the manager is told where it sees the pictures of a game
/// (<see cref="FrameRowFeed"/>).
/// </para>
/// <para>
/// The manager exists from the moment a design is active until none is, and with it everything it sets up: the watch for
/// games that start, the look at the hook, and the event the hook follows. Switched off, the overlay keeps it, so that a
/// game that starts meanwhile gets the hook at its start, which is the time that suits it best.
/// </para>
/// </remarks>
internal sealed class InGameRenderer : IInGameRenderer
{
    /// <summary>How long a game may take to load the Vulkan layer before it counts as one without it.</summary>
    internal static readonly TimeSpan ArrivalTimeout = TimeSpan.FromSeconds(3);

    /// <summary>The folder of what the hook learned, beside the settings. 1.9 has a file of that name in the folder above.</summary>
    internal const string FolderName = "OverlayHook";

    private readonly HookSwitches _switches;
    private readonly string? _hookProblem;
    private readonly BehaviorSubject<int> _targets = new(0);
    private readonly HookOverlayStatusService _manager = new();
    private readonly FrameRowFeed _frames;
    private readonly HookOverlayManager _hook;
    private readonly LateEntry _entry;
    private readonly Func<int, VulkanLayerSighting> _look;
    private readonly Func<string?> _registrationProblem;
    private readonly TimeProvider _time;
    private int _target;
    private long _targetSince;
    private bool _visible;
    private string? _barred;
    private string? _missing;
    private long? _dormantSince;

    /// <summary>Creates the renderer with everything 1.9's manager sets up.</summary>
    /// <param name="visibilityEvent">The name of the event the hook follows.</param>
    /// <param name="configurationFolder">The service's folder for settings; <c>null</c> keeps what is learned in memory.</param>
    /// <param name="entry">Whether the hook may join a game that is running.</param>
    /// <param name="look">Looks for the Vulkan layer in a process.</param>
    /// <param name="registrationProblem">What is wrong with the layer's registration on this PC, if anything.</param>
    /// <param name="time">The clock.</param>
    /// <param name="hookProblem">Why the hook goes into no game, if it does not. Games with the Vulkan layer need none.</param>
    public InGameRenderer(
        string visibilityEvent,
        string? configurationFolder,
        LateEntry entry,
        Func<int, VulkanLayerSighting> look,
        Func<string?> registrationProblem,
        TimeProvider time,
        string? hookProblem = null)
    {
        var folder = configurationFolder is null ? null : Path.Combine(configurationFolder, FolderName);

        _switches = new HookSwitches(injects: hookProblem is null);
        _hookProblem = hookProblem;
        _entry = entry;
        _look = look;
        _registrationProblem = registrationProblem;
        _time = time;
        _frames = new FrameRowFeed(processId => VulkanLayerWords.Sees(look(processId)));
        _hook = new HookOverlayManager(
            _switches,
            _targets,
            _frames.Rows,
            FrameRowFeed.ProcessColumn,
            FrameRowFeed.RuntimeColumn,
            visibilityEventName: visibilityEvent,
            statusService: _manager,
            learnedStore: HookLearnedProfileStore.Create(folder),
            configurationFolder: folder);
    }

    /// <inheritdoc />
    public HookOverlayStatus Status { get; private set; } = new(EHookOverlayStatus.Waiting);

    /// <summary>The process 1.9's manager has as its target; it brings the hook into this one. 0 for none.</summary>
    internal int ManagersTarget => _manager.Current.ProcessId;

    /// <inheritdoc />
    public bool NeverDraws => _target != 0 && _manager.Current is var status && status.ProcessId == _target
        && HookOverlayManager.RuntimeRequestsHookFreeFallback(status.Runtime);

    /// <inheritdoc />
    public void SetTarget(int processId)
    {
        if (processId == _target)
        {
            return;
        }

        _target = processId;
        _targetSince = _time.GetTimestamp();
        _missing = null;
        _dormantSince = null;
        _barred = processId != 0 ? _entry.Problem(processId) : null;
        _targets.OnNext(_barred is null && _hookProblem is null ? processId : 0);
        Refresh();
    }

    /// <inheritdoc />
    public void SetVisible(bool visible)
    {
        _visible = visible;
        _switches.Show(visible);
        Refresh();
    }

    /// <inheritdoc />
    public void Refresh()
    {
        if (_barred is not null && _entry.IsInside(_target))
        {
            _barred = null;
            _targets.OnNext(_target);
        }

        // Its frames say what kind of game it is and that it shows pictures.
        _frames.Follow(_barred is null ? _target : 0);
        Status = Look();
    }

    /// <inheritdoc />
    public void OnFrame(in FrameSample frame) => _frames.Add(frame);

    /// <summary>
    /// Lets go of the event the hook follows as it is: 1.x may have taken it over meanwhile, and says there what holds. The hook
    /// stays in the games it is in and draws for whoever publishes next.
    /// </summary>
    public void Dispose()
    {
        _frames.Complete();
        _hook.Dispose();
        _switches.Dispose();
        _targets.Dispose();
        _manager.Dispose();
    }

    private HookOverlayStatus Look()
    {
        if (_target == 0)
        {
            return new HookOverlayStatus(EHookOverlayStatus.Waiting);
        }

        if (!_visible)
        {
            return new HookOverlayStatus(EHookOverlayStatus.Hidden, _target);
        }

        if (_barred is not null)
        {
            return new HookOverlayStatus(EHookOverlayStatus.Blocked, _target, detail: _barred);
        }

        if (_hookProblem is not null)
        {
            return _look(_target) is { Activity.IsLayerLoaded: true } layer
                ? VulkanLayerWords.Describe(_target, layer)
                : new HookOverlayStatus(EHookOverlayStatus.Blocked, _target, detail: _hookProblem);
        }

        var status = _manager.Current;

        if (status.ProcessId != _target || string.IsNullOrEmpty(status.Runtime))
        {
            return new HookOverlayStatus(EHookOverlayStatus.Waiting, _target);
        }

        if (HookOverlayManager.IsDxgiRuntime(status.Runtime))
        {
            return LookAtHook(status);
        }

        var sighting = _look(_target);

        return HookOverlayManager.IsVulkanRuntime(status.Runtime) ? LookAtLayer(status, sighting) : LookForLayer(status, sighting);
    }

    private HookOverlayStatus LookAtHook(HookOverlayStatus status)
    {
        NativeHookStatusSnapshot? native = HookStatusProbe.TryRead(_target, out var snapshot, out _) ? snapshot : null;

        _dormantSince = native?.Flags.HasFlag(NativeHookStatusFlags.Dormant) == true ? _dormantSince ?? _time.GetTimestamp() : null;

        return HookStatusWords.Describe(status, native, _dormantSince is { } since ? _time.GetElapsedTime(since) : TimeSpan.Zero);
    }

    /// <summary>A game with Vulkan that has the layer. The manager tries the layer's ways to draw, too, and knows what came of it.</summary>
    private HookOverlayStatus LookAtLayer(HookOverlayStatus status, in VulkanLayerSighting sighting)
    {
        var layer = VulkanLayerWords.Describe(_target, sighting);

        return (status.State, layer.State) switch
        {
            (EHookOverlayStatus.Unavailable, not EHookOverlayStatus.Unavailable) => Say(HookStatusWords.Reason(status.Detail)),
            (EHookOverlayStatus.Error, not EHookOverlayStatus.Unavailable) => Say(HookStatusWords.Reason(status.Detail)),
            _ => layer,
        };

        HookOverlayStatus Say(string reason) => new(
            EHookOverlayStatus.Unavailable, _target, VulkanLayerWords.Runtime, $"The overlay cannot draw in this game: {reason}.",
            renderResolution: layer.RenderResolution, renderApi: VulkanLayerWords.Runtime);
    }

    /// <summary>A game that shows its pictures neither through DXGI nor, as far as anybody sees, through the layer.</summary>
    private HookOverlayStatus LookForLayer(HookOverlayStatus status, in VulkanLayerSighting sighting)
    {
        if (HookOverlayManager.RuntimeRequestsHookFreeFallback(status.Runtime))
        {
            return Say(EHookOverlayStatus.Unavailable, "The game uses Direct3D 9. The overlay draws in games with Direct3D 11, Direct3D 12 and Vulkan.");
        }

        return sighting switch
        {
            { Activity.IsLayerLoaded: true } => VulkanLayerWords.Describe(_target, sighting),
            { Presence: VulkanLayerPresence.Loaded } => Say(EHookOverlayStatus.Waiting, "The game has CapFrameX's Vulkan layer and has not shown a picture through Vulkan yet."),
            _ when _time.GetElapsedTime(_targetSince) < ArrivalTimeout => Say(EHookOverlayStatus.Waiting, null),
            { Presence: VulkanLayerPresence.Unknown } => Say(EHookOverlayStatus.Error, $"The game does not let CapFrameX look for its Vulkan layer: {sighting.Error}."),
            _ => Say(EHookOverlayStatus.Blocked, _missing ??= Missing()),
        };

        HookOverlayStatus Say(EHookOverlayStatus state, string? detail) => new(state, _target, status.Runtime, detail);
    }

    private string Missing() => _registrationProblem()
        ?? "The game has not loaded CapFrameX's Vulkan layer: it uses neither Direct3D 11 or 12 nor Vulkan, or it was started before the layer was registered.";
}
