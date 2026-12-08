namespace CapFrameX.Service.Core.Frames;

/// <summary>What a frame source's frame type says about a frame.</summary>
public static class FrameTypes
{
    /// <summary>
    /// Whether a frame was generated rather than rendered by the application.
    /// </summary>
    /// <remarks>
    /// PresentMon writes <c>Application</c> for a frame the game rendered; a frame generation source
    /// names itself instead ("Intel XeSS-FG", "AMD AFMF", "AMD FSR-FG"). Any other name counts as
    /// generated, so older PresentMon builds keep working: they wrote "AMD FSR FG" or "Unknown" for
    /// FSR frame generation. Not set, unspecified and repeated frames are not generated. The rule
    /// is CapFrameX 1.x's (<c>PresentMonProcessList.IsGeneratedFrame</c>).
    /// </remarks>
    /// <param name="frameType">The frame type as the source reported it.</param>
    public static bool IsGenerated(string? frameType) =>
        !string.IsNullOrEmpty(frameType) &&
        frameType is not ("Application" or "NotSet" or "Unspecified" or "Repeated" or "NA");
}
