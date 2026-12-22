#nullable enable

using System;
using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>What there is to see of the Vulkan layer in a process.</summary>
/// <param name="Activity">What the layer publishes with its presents; without one, nothing of it is loaded there.</param>
/// <param name="Presence">Whether the layer is in the process, asked where it has not published anything.</param>
/// <param name="Now">The clock of the layer's time stamps.</param>
/// <param name="Error">Why the process could not be looked at.</param>
internal readonly record struct VulkanLayerSighting(VulkanActivitySnapshot Activity, VulkanLayerPresence Presence, ulong Now, string? Error)
{
    /// <summary>Looks at a process.</summary>
    public static VulkanLayerSighting Of(int processId)
    {
        var now = NativeClock.GetTickCount64();

        if (!VulkanActivityProbe.TryRead(processId, out var activity, out var error))
        {
            return new VulkanLayerSighting(default, VulkanLayerPresence.Unknown, now, error);
        }

        return activity.IsLayerLoaded
            ? new VulkanLayerSighting(activity, VulkanLayerPresence.Loaded, now, null)
            : new VulkanLayerSighting(activity, VulkanLayerModuleProbe.GetPresence(processId, out error), now, error);
    }
}

/// <summary>
/// The overlay by way of the Vulkan layer, which the Vulkan loader puts into every game that uses Vulkan. Nothing is injected.
/// </summary>
/// <remarks>
/// The layer draws for the process the metrics channel names and knows no other switch. The hook has the visibility event;
/// one that 1.x left in a game that still runs follows it, and finds it switched here as well.
/// </remarks>
internal sealed class VulkanLayerRenderer : IInGameRenderer
{
    /// <summary>What a status names as the way into the game.</summary>
    internal const string Runtime = "Vulkan";

    /// <summary>How long a game may take to load the layer before it counts as one without it.</summary>
    internal static readonly TimeSpan ArrivalTimeout = TimeSpan.FromSeconds(3);

    private readonly HookVisibilityChannel _visibility;
    private readonly Func<int, VulkanLayerSighting> _look;
    private readonly Func<string?> _registrationProblem;
    private readonly TimeProvider _time;
    private int _target;
    private long _targetSince;
    private bool _visible;
    private string? _missing;

    /// <summary>Creates the renderer.</summary>
    /// <param name="visibilityEvent">The name of the hook's visibility event.</param>
    /// <param name="look">Looks at a process.</param>
    /// <param name="registrationProblem">What is wrong with the layer's registration on this PC, if anything.</param>
    /// <param name="time">The clock.</param>
    public VulkanLayerRenderer(string visibilityEvent, Func<int, VulkanLayerSighting> look, Func<string?> registrationProblem, TimeProvider time)
    {
        _visibility = HookVisibilityChannel.Create(false, visibilityEvent);
        _look = look;
        _registrationProblem = registrationProblem;
        _time = time;
    }

    /// <inheritdoc />
    public HookOverlayStatus Status { get; private set; } = new(EHookOverlayStatus.Waiting);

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
        Refresh();
    }

    /// <inheritdoc />
    public void SetVisible(bool visible)
    {
        _visibility.SetVisible(visible);

        if (visible != _visible)
        {
            _visible = visible;
            Refresh();
        }
    }

    /// <inheritdoc />
    public void Refresh() => Status = Look();

    /// <summary>Lets go of the event as it is: 1.x may have taken it over meanwhile, and says there what holds.</summary>
    public void Dispose() => _visibility.Dispose();

    private HookOverlayStatus Look()
    {
        if (_target == 0)
        {
            return new HookOverlayStatus(EHookOverlayStatus.Waiting);
        }

        if (!_visible)
        {
            return Say(EHookOverlayStatus.Hidden);
        }

        var sighting = _look(_target);

        return sighting switch
        {
            { Activity.IsLayerLoaded: true } => Describe(sighting),
            { Presence: VulkanLayerPresence.Loaded } => Say(EHookOverlayStatus.Waiting, "The game has CapFrameX's Vulkan layer and has not shown a picture through Vulkan yet."),
            _ when _time.GetElapsedTime(_targetSince) < ArrivalTimeout => Say(EHookOverlayStatus.Waiting),
            { Presence: VulkanLayerPresence.Unknown } => Say(EHookOverlayStatus.Error, $"The game does not let CapFrameX look for its Vulkan layer: {sighting.Error}."),
            _ => Say(EHookOverlayStatus.Blocked, _missing ??= Missing()),
        };
    }

    private HookOverlayStatus Describe(VulkanLayerSighting sighting)
    {
        var activity = sighting.Activity;

        if (activity.PreferredBackend == VulkanActivityProbe.PreferDxgiBackend)
        {
            return Say(EHookOverlayStatus.Unavailable, "CapFrameX's Vulkan layer could not draw in this game and has given up.");
        }

        if (activity.LastVulkanPresentTickMs <= 0)
        {
            return Say(EHookOverlayStatus.Waiting);
        }

        if (!VulkanActivityProbe.IsRecent((ulong)activity.LastVulkanPresentTickMs, sighting.Now, VulkanActivityProbe.PriorityWindowMs))
        {
            return Say(EHookOverlayStatus.Idle, "The game shows no new pictures at the moment.");
        }

        var picture = activity is { ResolutionX: > 0, ResolutionY: > 0 } ? $"{activity.ResolutionX}x{activity.ResolutionY}" : null;

        return activity.CompositeState switch
        {
            VulkanCompositeState.Compositing => Say(EHookOverlayStatus.Active, null, picture),
            VulkanCompositeState.UnsupportedQueueFamily => Say(
                EHookOverlayStatus.Unavailable, "The game shows its pictures by a Vulkan queue the overlay cannot draw with.", picture),
            _ => Say(EHookOverlayStatus.Waiting, null, picture),
        };
    }

    private string Missing() => _registrationProblem()
        ?? "The game has not loaded CapFrameX's Vulkan layer: it does not use Vulkan, or it was started before the layer was registered.";

    private HookOverlayStatus Say(EHookOverlayStatus state, string? detail = null, string? picture = null) =>
        new(state, _target, Runtime, detail, renderResolution: picture, renderApi: Runtime);
}
