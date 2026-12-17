namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// What precedes the frames of a <see cref="LayerMessageType.Frames"/> message: whose they are,
/// how many follow, and how many the layer could not send before them.
/// </summary>
/// <remarks>
/// Mirrors <c>cfx_client_frames_header</c>. A layer never waits for the daemon: when the daemon
/// does not read, the layer throws its frames away and says how many with the next message that
/// gets through.
/// </remarks>
/// <param name="ProcessId">The process, as <see cref="LayerProcessInfo.ProcessId"/> names it.</param>
/// <param name="Count">Frames that follow, 1 to <see cref="LayerProtocol.MaxFramesPerMessage"/>.</param>
/// <param name="Dropped">
/// Frames of this process the layer had to throw away since its last message that got through.
/// </param>
public readonly record struct LayerFramesHeader(int ProcessId, int Count, uint Dropped)
{
    /// <summary>Size of the header on the wire, in bytes.</summary>
    public const int Size = LayerProtocol.FramesHeader.Size;

    /// <summary>
    /// Reads the header of a frame message and checks the whole payload against it. Returns
    /// <c>false</c> unless the payload is this header followed by exactly as many frames as it
    /// announces, and at least one and at most <see cref="LayerProtocol.MaxFramesPerMessage"/>.
    /// </summary>
    /// <param name="payload">Payload of a frame message.</param>
    /// <param name="header">The header when this returns <c>true</c>.</param>
    public static bool TryRead(ReadOnlySpan<byte> payload, out LayerFramesHeader header)
    {
        header = default;

        if (payload.Length < Size)
        {
            return false;
        }

        var count = LayerProtocol.FramesHeader.Count.ReadUInt32(payload);

        if (count is 0 or > LayerProtocol.MaxFramesPerMessage
            || payload.Length != Size + ((int)count * LayerFrame.Size))
        {
            return false;
        }

        header = new LayerFramesHeader(
            LayerProtocol.FramesHeader.Pid.ReadInt32(payload),
            (int)count,
            LayerProtocol.FramesHeader.Dropped.ReadUInt32(payload));

        return true;
    }

    /// <summary>The bytes of one frame of the message.</summary>
    /// <param name="payload">The payload this header was read from.</param>
    /// <param name="index">Which frame, from zero.</param>
    public static ReadOnlySpan<byte> Frame(ReadOnlySpan<byte> payload, int index) =>
        payload.Slice(Size + (index * LayerFrame.Size), LayerFrame.Size);
}
