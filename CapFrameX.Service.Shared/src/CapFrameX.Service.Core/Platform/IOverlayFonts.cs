namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// Platform port for the fonts the overlay draws: what a design can name on this PC without getting another font for it.
/// That is a question to the renderer and not to the system. Windows draws what is installed, Linux what the renderer
/// brings along, whatever is installed beside it.
/// </summary>
public interface IOverlayFonts
{
    /// <summary>The names of the fonts, as a design writes them, in no particular order.</summary>
    IReadOnlyList<string> GetNames();
}
