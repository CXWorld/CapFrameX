namespace CapFrameX.Service.Windows.Overlay;

/// <summary>Which way the overlay takes to the picture.</summary>
internal enum OverlayWay
{
    /// <summary>
    /// Drawn in the game, by the hook or the Vulkan layer. Where neither can ever be, a window above the game stands in.
    /// </summary>
    InGame,

    /// <summary>A window above the game, whatever the game is.</summary>
    HookFree,
}
