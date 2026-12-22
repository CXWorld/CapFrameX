#nullable enable

using System;
using CapFrameX.OSD.Integration;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>Whether the overlay may be drawn in a process.</summary>
/// <param name="Allowed">Whether it may.</param>
/// <param name="Reason">Why not.</param>
/// <param name="Final">Whether that holds for as long as the process lives; else it is looked at again.</param>
internal readonly record struct TargetVerdict(bool Allowed, string? Reason = null, bool Final = false);

/// <summary>
/// Which processes the overlay stays out of: 1.9's rules for the hook, which hold for the Vulkan layer as well. A game with an
/// anti-cheat gets nothing published for it, although the Vulkan loader has put the layer into it.
/// </summary>
internal interface IOverlayTargetPolicy : IDisposable
{
    /// <summary>Raised when a process may be judged differently from now on, on any thread.</summary>
    event Action? Changed;

    /// <summary>Judges a process. The first question about one takes a list of its modules.</summary>
    TargetVerdict Check(int processId);

    /// <summary>Forgets a process that is not the target any more.</summary>
    void Forget(int processId);
}

/// <inheritdoc cref="IOverlayTargetPolicy" />
internal sealed class OverlayTargetPolicy : IOverlayTargetPolicy
{
    public OverlayTargetPolicy() => HookTargetPolicy.VerdictChanged += OnVerdictChanged;

    /// <inheritdoc />
    public event Action? Changed;

    /// <inheritdoc />
    public TargetVerdict Check(int processId) => HookTargetPolicy.IsAllowed(processId, out var reason)
        ? new TargetVerdict(true)
        : new TargetVerdict(false, reason, HookTargetPolicy.RequestsHookFreeFallback(reason));

    /// <inheritdoc />
    public void Forget(int processId) => HookTargetPolicy.Invalidate(processId);

    /// <inheritdoc />
    public void Dispose() => HookTargetPolicy.VerdictChanged -= OnVerdictChanged;

    private void OnVerdictChanged(int processId) => Changed?.Invoke();
}
