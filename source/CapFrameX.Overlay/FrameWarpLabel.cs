namespace CapFrameX.Overlay
{
    /// <summary>
    /// The text of the "Frame Warp" overlay entry, in the words of a capture's Frame Warp status.
    /// "Not detected" instead of "Off": missing warp markers do not prove that the setting is off.
    /// </summary>
    public static class FrameWarpLabel
    {
        /// <summary>Null while nothing is known; the overlay entry then shows "N/A".</summary>
        public static string ForState(bool? detected)
            => detected.HasValue ? (detected.Value ? "Detected" : "Not detected") : null;
    }
}
