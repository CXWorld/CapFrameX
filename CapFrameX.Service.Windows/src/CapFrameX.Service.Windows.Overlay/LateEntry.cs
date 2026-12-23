#nullable enable

using System;
using System.ComponentModel;
using System.Diagnostics;
using CapFrameX.OSD.Integration;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>
/// Whether the hook may still join a game that was running when the overlay was switched on.
/// </summary>
/// <remarks>
/// <para>
/// 1.9's rule (<c>HookOverlayManager.RefreshForeignOverlayGate</c>): not where another overlay is hooked into it already. That
/// ended a game with a lost graphics device once, and it is a race, so nobody can tell beforehand. The manager applies it when
/// its renderer is switched on while it runs. The service makes a manager with every design instead, so it asks here,
/// before the manager hears of the game.
/// </para>
/// <para>
/// Not asked of a game that ran before the service did, which is how a restart of the service looks; of one that has the hook
/// already, from a design before this one or from 1.x; and of one that draws through Vulkan, where nothing is injected.
/// What cannot be found out does not cost the overlay.
/// </para>
/// </remarks>
internal sealed class LateEntry
{
    private readonly DateTime _serviceStarted;
    private readonly DateTime _overlaySince;

    /// <summary>Creates the rule for an overlay.</summary>
    /// <param name="serviceStarted">When the service started.</param>
    /// <param name="overlaySince">When the overlay was switched on; both UTC.</param>
    public LateEntry(DateTime serviceStarted, DateTime overlaySince) => (_serviceStarted, _overlaySince) = (serviceStarted, overlaySince);

    /// <summary>When a process started; <c>null</c> where that cannot be read.</summary>
    internal Func<int, DateTime?> StartOf { get; init; } = ReadStart;

    /// <summary>Whether a hook is in a process.</summary>
    internal Func<int, bool> HasHook { get; init; } = static processId => HookStatusProbe.TryRead(processId, out _, out _);

    /// <summary>Whether a process has shown a picture through CapFrameX's Vulkan layer.</summary>
    internal Func<int, bool> DrawsThroughLayer { get; init; } = static processId =>
        VulkanActivityProbe.TryRead(processId, out var activity, out _) && activity is { IsLayerLoaded: true, LastVulkanPresentTickMs: > 0 };

    /// <summary>Other programs' overlays in a process; none where they cannot be listed.</summary>
    internal Func<int, string[]> ForeignOverlays { get; init; } = static processId =>
        HookTargetPolicy.TryGetForeignOverlayModules(processId, out var modules, out _) ? modules : [];

    /// <summary>What keeps the hook out of a process; <c>null</c> for nothing.</summary>
    public string? Problem(int processId)
    {
        if (StartOf(processId) is not { } started || started < _serviceStarted || !HookOverlayManager.IsMidSession(started, _overlaySince))
        {
            return null;
        }

        if (IsInside(processId))
        {
            return null;
        }

        return ForeignOverlays(processId) is { Length: > 0 } modules
            ? $"The game was running before the overlay was switched on, and another overlay draws in it ({string.Join(", ", modules)}). Restart the game."
            : null;
    }

    /// <summary>Whether something of CapFrameX is at work in a process, so that nothing has to be brought into it.</summary>
    public bool IsInside(int processId) => HasHook(processId) || DrawsThroughLayer(processId);

    /// <summary>When a process started.</summary>
    internal static DateTime? ReadStart(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);

            return process.StartTime.ToUniversalTime();
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return null;
        }
    }
}
