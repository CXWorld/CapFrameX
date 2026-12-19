using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>The fonts a design can name.</summary>
/// <param name="platform">Knows those of this PC; <c>null</c> where the host does not say.</param>
public sealed class OverlayFonts(IOverlayFonts? platform)
{
    /// <summary>
    /// What Windows 11 brings and the renderer has a font of the same widths for on Linux: a design looks alike with
    /// them on both.
    /// </summary>
    private static readonly string[] Everywhere = ["Bahnschrift", "Cascadia Mono", "Consolas", "Segoe UI"];

    /// <summary>The fonts of this PC by name. Asked anew each time: one may be installed while the service runs.</summary>
    public OverlayFontsResponse Get() => new(
    [
        .. (platform?.GetNames() ?? Everywhere)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(name => new OverlayFontDto(name, Everywhere.Contains(name, StringComparer.OrdinalIgnoreCase))),
    ]);
}
