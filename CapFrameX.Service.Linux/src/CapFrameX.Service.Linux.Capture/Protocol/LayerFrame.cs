namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// One present of one swap chain as the Vulkan layer measured it.
/// </summary>
/// <remarks>
/// <para>
/// Mirrors <c>cfx_frame</c>. All times are <c>CLOCK_MONOTONIC</c> in nanoseconds, taken inside the
/// game around its <c>vkQueuePresentKHR</c> call; the daemon passes the bytes on unchanged. The
/// layer sends the times, not what follows from them, so nothing is rounded on the way:
/// </para>
/// <list type="bullet">
/// <item>time between presents = <paramref name="PresentStartNs"/> - <paramref name="PreviousStartNs"/></item>
/// <item>time in the present call = <paramref name="PresentEndNs"/> - <paramref name="PresentStartNs"/></item>
/// <item>CPU time of the frame = <paramref name="PresentStartNs"/> - <paramref name="PreviousEndNs"/></item>
/// </list>
/// <para>
/// The first present of a swap chain has no previous one and is not sent; a swap chain created
/// from an old one (a resize) continues that one's times.
/// </para>
/// </remarks>
/// <param name="FrameNumber">Presents of this swap chain so far; a gap is a frame that did not arrive.</param>
/// <param name="PresentStartNs">When the present call was entered.</param>
/// <param name="PresentEndNs">When the present call returned.</param>
/// <param name="PreviousStartNs">When the swap chain's previous present call was entered.</param>
/// <param name="PreviousEndNs">When the swap chain's previous present call returned.</param>
/// <param name="DisplayedNs">When the frame reached the screen; zero when the layer did not measure it.</param>
/// <param name="RenderCompleteNs">When the GPU finished the frame; zero when the layer did not measure it.</param>
/// <param name="SwapchainId">The layer's own number of the swap chain, unique within the process.</param>
/// <param name="Flags">Reserved by the protocol; zero.</param>
public readonly record struct LayerFrame(
    ulong FrameNumber,
    ulong PresentStartNs,
    ulong PresentEndNs,
    ulong PreviousStartNs,
    ulong PreviousEndNs,
    ulong DisplayedNs,
    ulong RenderCompleteNs,
    uint SwapchainId,
    uint Flags)
{
    /// <summary>Size of one frame on the wire, in bytes.</summary>
    public const int Size = LayerProtocol.Frame.Size;

    /// <summary>
    /// Reads one frame. Returns <c>false</c> when the buffer is shorter than <see cref="Size"/>.
    /// </summary>
    /// <param name="source">Buffer positioned at the start of a frame.</param>
    /// <param name="frame">The frame when this returns <c>true</c>.</param>
    public static bool TryRead(ReadOnlySpan<byte> source, out LayerFrame frame)
    {
        if (source.Length < Size)
        {
            frame = default;
            return false;
        }

        frame = new LayerFrame(
            LayerProtocol.Frame.FrameNumber.ReadUInt64(source),
            LayerProtocol.Frame.PresentStartNs.ReadUInt64(source),
            LayerProtocol.Frame.PresentEndNs.ReadUInt64(source),
            LayerProtocol.Frame.PreviousStartNs.ReadUInt64(source),
            LayerProtocol.Frame.PreviousEndNs.ReadUInt64(source),
            LayerProtocol.Frame.DisplayedNs.ReadUInt64(source),
            LayerProtocol.Frame.RenderCompleteNs.ReadUInt64(source),
            LayerProtocol.Frame.SwapchainId.ReadUInt32(source),
            LayerProtocol.Frame.Flags.ReadUInt32(source));

        return true;
    }
}
