namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// Header of every message: type, payload length and the sender's time stamp.
/// </summary>
/// <remarks>
/// Mirrors <c>cfx_message_header</c>: two 32-bit fields followed by a 64-bit time stamp, in the
/// byte order of the machine.
/// </remarks>
/// <param name="Type">Message type.</param>
/// <param name="PayloadSize">Length of the payload that follows, in bytes.</param>
/// <param name="TimestampNs">When the message was sent, in nanoseconds of <c>CLOCK_MONOTONIC</c>.</param>
public readonly record struct LayerMessageHeader(LayerMessageType Type, uint PayloadSize, ulong TimestampNs)
{
    /// <summary>Size of the header on the wire, in bytes.</summary>
    public const int Size = LayerProtocol.Header.Size;

    /// <summary>
    /// Reads a header. Returns <c>false</c> when the buffer is shorter than <see cref="Size"/>.
    /// </summary>
    /// <param name="source">Buffer positioned at the start of a message.</param>
    /// <param name="header">The header when this returns <c>true</c>.</param>
    public static bool TryRead(ReadOnlySpan<byte> source, out LayerMessageHeader header)
    {
        if (source.Length < Size)
        {
            header = default;
            return false;
        }

        header = new LayerMessageHeader(
            (LayerMessageType)LayerProtocol.Header.Type.ReadUInt32(source),
            LayerProtocol.Header.PayloadSize.ReadUInt32(source),
            LayerProtocol.Header.TimestampNs.ReadUInt64(source));

        return true;
    }

    /// <summary>Writes the header as it goes over the wire.</summary>
    /// <param name="destination">Buffer of at least <see cref="Size"/> bytes.</param>
    public void Write(Span<byte> destination)
    {
        LayerProtocol.Header.Type.Write(destination, (uint)Type);
        LayerProtocol.Header.PayloadSize.Write(destination, PayloadSize);
        LayerProtocol.Header.TimestampNs.Write(destination, TimestampNs);
    }
}
