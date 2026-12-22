#nullable enable

using System;
using CapFrameX.Contracts.Overlay;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>
/// Who draws the overlay in the game: the way in, and what became of it. The backend publishes what is drawn; this says
/// where, and whether it may.
/// </summary>
/// <remarks>Called under the backend's lock, one call at a time.</remarks>
internal interface IInGameRenderer : IDisposable
{
    /// <summary>What became of the overlay in the target, as of the last <see cref="Refresh"/>.</summary>
    HookOverlayStatus Status { get; }

    /// <summary>
    /// Whether it is on its way into the target and has to be looked at although the overlay is switched off. It ends by itself.
    /// </summary>
    bool Arriving { get; }

    /// <summary>The process that shows the overlay; 0 for none.</summary>
    void SetTarget(int processId);

    /// <summary>
    /// Lets the renderer in the game draw, or stops it. The backend has published before it says yes and withdraws after
    /// it said no; it says yes again with every refresh, because the switch is shared by the whole PC.
    /// </summary>
    void SetVisible(bool visible);

    /// <summary>Looks at the target again. Once per second while the overlay is shown or <see cref="Arriving"/>.</summary>
    void Refresh();
}
