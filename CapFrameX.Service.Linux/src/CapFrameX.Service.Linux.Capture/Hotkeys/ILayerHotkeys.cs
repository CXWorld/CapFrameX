using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Capture.Protocol;

namespace CapFrameX.Service.Linux.Capture.Hotkeys;

/// <summary>
/// The hotkeys' side of the link to the layers: the layers read the keyboard inside the games and
/// report the combinations they were told.
/// </summary>
/// <remarks>
/// They do so in the processes the link was asked for frames of, and only while one of these has the
/// focus. While the link is not running the hotkeys are only remembered.
/// </remarks>
public interface ILayerHotkeys
{
    /// <summary>Whether the daemon the layers talk to can be reached.</summary>
    PlatformAvailability Availability { get; }

    /// <summary>
    /// Whether the daemon passes hotkeys on; <c>null</c> while the link is not connected to one.
    /// </summary>
    bool? DaemonKnowsHotkeys { get; }

    /// <summary>The processes that have the layer and a swap chain, with what the layer says about their keys.</summary>
    IReadOnlyList<LayerHotkeyProcess> HotkeyProcesses { get; }

    /// <summary>A hotkey was pressed. Raised on the link's reader, which must not be held up.</summary>
    event Action<LayerHotkeyPress>? HotkeyPressed;

    /// <summary>Names the hotkeys to report, replacing the ones before.</summary>
    /// <param name="hotkeys">The hotkeys, at most <see cref="LayerProtocol.MaxHotkeys"/>.</param>
    void SetHotkeys(IReadOnlyList<LayerHotkey> hotkeys);
}

/// <summary>A process with the layer, and whether its keys are read.</summary>
/// <param name="Name">The name of its program.</param>
/// <param name="State">What its layer says.</param>
/// <param name="HasKnownWindow">Whether its window is one the layer knows: X11 or Wayland.</param>
public sealed record LayerHotkeyProcess(string Name, LayerHotkeyState State, bool HasKnownWindow);

/// <summary>Whether a layer reads the hotkeys it was given.</summary>
public enum LayerHotkeyState
{
    /// <summary>It said nothing yet.</summary>
    Unknown,

    /// <summary>It reads them.</summary>
    Read,

    /// <summary>It cannot read the keys of its process' window.</summary>
    Failed,

    /// <summary>It is from before the hotkeys and skips them.</summary>
    Outdated,
}
