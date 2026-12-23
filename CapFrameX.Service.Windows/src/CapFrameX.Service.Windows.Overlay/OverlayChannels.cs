#nullable enable

using System;
using CapFrameX.OSD.Integration;
using CapFrameX.OSD.Interop;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>Names of the shared memory the hook and the Vulkan layer read, and of the hook's visibility event.</summary>
internal sealed record OverlayChannelNames(string Design, string Metrics, string Placement, string Visibility, string Frames)
{
    /// <summary>
    /// The names every hook and layer opens. They exist once per PC, and CapFrameX 1.x writes the same ones; creating them
    /// takes administrator rights.
    /// </summary>
    public static OverlayChannelNames Live { get; } = new(
        HookDesignChannel.MapName, HookMetricsChannel.MapName, HookPlacementChannel.MapName, HookVisibilityChannel.EventName, HookFrametimeChannel.MapName);

    /// <summary>
    /// What the native side opens in their place in a process with <c>CFX_HOOK_TEST_LOCAL_DESIGN=1</c> and
    /// <c>CFX_HOOK_TEST_LOCAL_METRICS=1</c>: for runs without administrator rights, one at a time.
    /// </summary>
    public static OverlayChannelNames NativeTest { get; } = new(
        @"Local\CfxOsdDesignV1_Test", @"Local\CfxOsdMetricsV1_Test", @"Local\CfxOsdPlacementV1_Test", @"Local\CfxOsdOverlayVisible_Test", @"Local\CfxOsdFrametimesV1_Test");
}

/// <summary>
/// The shared memory through which the overlay reaches the game: the design with its values, the options in the header of the
/// metrics channel, whose rows stay empty, and the place.
/// </summary>
/// <remarks>
/// A game takes the design for its own while the header of the metrics channel names its process. So that header opens last
/// and closes first: a game never finds itself the target of an overlay that is not there.
/// </remarks>
internal sealed class OverlayChannels : IDisposable
{
    /// <summary>1.9's default for the delay PresentMon's frames are played back with (<c>OsdReplayBufferSize</c>).</summary>
    internal const int ReplayBufferMs = 2500;

    private readonly HookDesignChannel _design;
    private readonly HookMetricsChannel _metrics;
    private readonly HookPlacementChannel _placement;

    private OverlayChannels(HookDesignChannel design, HookMetricsChannel metrics, HookPlacementChannel placement) =>
        (_design, _metrics, _placement) = (design, metrics, placement);

    /// <summary>Creates the channels, with nothing published.</summary>
    /// <exception cref="System.ComponentModel.Win32Exception">Windows does not let this process create them.</exception>
    public static OverlayChannels Open(OverlayChannelNames names)
    {
        // The one that says when it fails comes first; the others only log it, and fail for the same reason.
        var design = HookDesignChannel.Create(names.Design);

        return new OverlayChannels(design, HookMetricsChannel.Create(0, names.Metrics), HookPlacementChannel.Create(names.Placement));
    }

    /// <summary>Publishes everything for a process, which draws it from now on.</summary>
    /// <param name="processId">The process.</param>
    /// <param name="scene">The renderer's template.</param>
    /// <param name="sceneRevision">Its number; the channel copies a template it has not got yet.</param>
    /// <param name="values">The values of its keys.</param>
    /// <param name="valuesRevision">Their number.</param>
    /// <param name="options">Size and place.</param>
    /// <param name="presentMonsFrames">Whether the charts draw the frames of the ring (<see cref="FrameRing"/>) instead of the game's own presents.</param>
    /// <param name="starting">Whether the process begins to show the overlay and so has no place for it yet.</param>
    public void Publish(int processId, string scene, ulong sceneRevision, string values, ulong valuesRevision, OverlayOptions options, bool presentMonsFrames, bool starting)
    {
        _placement.Publish((int)options.Anchor, options.MarginX, options.MarginY, starting);
        _design.Publish(processId, scene, values, sceneRevision, valuesRevision);
        _metrics.Publish(Array.Empty<OsdEntry>(), Flags(options, presentMonsFrames), processId);
    }

    /// <summary>Takes the overlay away from whichever process has it.</summary>
    public void Withdraw()
    {
        _metrics.SetTargetPid(0);
        _design.Disable();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _metrics.Dispose();
        _design.Dispose();
        _placement.Dispose();
    }

    /// <summary>
    /// The options as the header carries them. Numbers move smoothly, as on Linux, which has no flag.
    /// </summary>
    /// <param name="options">Size and place.</param>
    /// <param name="presentMonsFrames">
    /// Whether the charts draw PresentMon's frames. Those come late and in waves, so the renderer plays them back with a delay; it is
    /// told 1.9's, since its own is far shorter.
    /// </param>
    internal static uint Flags(OverlayOptions options, bool presentMonsFrames = false)
    {
        var zoom = (uint)Math.Clamp(options.ZoomPercent, 50, 250);

        return HookMetricsChannel.FlagZoom
            | (zoom << HookMetricsChannel.ZoomShift)
            | (options.ScaleWithResolution ? HookMetricsChannel.FlagResolutionScale : 0)
            | (presentMonsFrames
                ? HookMetricsChannel.FlagPresentMonGraph | HookMetricsChannel.FlagReplayBuffer
                    | ((uint)(ReplayBufferMs / HookMetricsChannel.ReplayBufferUnitMs) << HookMetricsChannel.ReplayBufferShift)
                : 0);
    }
}
