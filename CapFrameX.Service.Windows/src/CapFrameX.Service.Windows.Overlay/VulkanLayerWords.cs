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
/// What became of the overlay in a game that draws through Vulkan. Nothing is injected there: the Vulkan loader puts
/// CapFrameX's layer into the game, and the layer draws for the process the metrics channel names.
/// </summary>
internal static class VulkanLayerWords
{
    /// <summary>What a status names as the way into the game.</summary>
    internal const string Runtime = "Vulkan";

    /// <summary>Whether the layer saw a picture of the game lately.</summary>
    public static bool Sees(in VulkanLayerSighting sighting) => sighting.Activity is { IsLayerLoaded: true, LastVulkanPresentTickMs: > 0 } activity
        && VulkanActivityProbe.IsRecent((ulong)activity.LastVulkanPresentTickMs, sighting.Now, VulkanActivityProbe.PriorityWindowMs);

    /// <summary>The state of a layer that is in the game, as far as the layer itself tells it.</summary>
    public static HookOverlayStatus Describe(int processId, in VulkanLayerSighting sighting)
    {
        var activity = sighting.Activity;

        if (activity.PreferredBackend == VulkanActivityProbe.PreferDxgiBackend)
        {
            return Say(EHookOverlayStatus.Unavailable, "CapFrameX's Vulkan layer could not draw in this game and has given up.");
        }

        if (activity.LastVulkanPresentTickMs <= 0)
        {
            return Say(EHookOverlayStatus.Waiting, "The game has CapFrameX's Vulkan layer and has not shown a picture through Vulkan yet.");
        }

        if (!Sees(sighting))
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

        HookOverlayStatus Say(EHookOverlayStatus state, string? detail = null, string? picture = null) =>
            new(state, processId, Runtime, detail, renderResolution: picture, renderApi: Runtime);
    }
}
