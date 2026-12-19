using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Linux.Overlay;

/// <summary>
/// The fonts CapFrameX.OSD draws on Linux: its own, under the names of those they stand for. The games' processes have no
/// common place for fonts, so the renderer takes none of the system's, and draws the stand-in for Segoe UI for every
/// other name.
/// </summary>
/// <remarks>
/// The families of <c>cpu_fonts.cpp</c> in CapFrameX.OSD, without the icon fonts, without other names of the same one and
/// without Microsoft YaHei UI, which differs in its Chinese characters alone. Keep them in step.
/// </remarks>
public sealed class EmbeddedOverlayFonts : IOverlayFonts
{
    /// <inheritdoc />
    public IReadOnlyList<string> GetNames() => ["Bahnschrift", "Cascadia Mono", "Consolas", "Fira Mono", "Segoe UI"];
}
