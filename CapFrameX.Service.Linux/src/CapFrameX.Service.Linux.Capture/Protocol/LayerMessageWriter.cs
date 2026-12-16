using System.Buffers.Binary;

namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// Builds the messages a client sends to the daemon: a header followed by its payload, in one
/// buffer.
/// </summary>
/// <remarks>
/// One buffer per message is not a convenience. The daemon reads a client with one <c>recv</c> and
/// takes what it got as exactly one message (<c>handle_client_message</c> in <c>ipc.c</c>): a
/// message has to arrive in a single write, and a second message written before the daemon read
/// the first one is lost with it.
/// </remarks>
public static class LayerMessageWriter
{
    /// <summary>Builds a message.</summary>
    /// <param name="type">Message type.</param>
    /// <param name="payload">Payload; may be empty.</param>
    /// <param name="timestampNs">Time stamp for the header, in nanoseconds. The daemon does not read it.</param>
    public static byte[] Message(LayerMessageType type, ReadOnlySpan<byte> payload, ulong timestampNs)
    {
        var message = new byte[LayerMessageHeader.Size + payload.Length];

        new LayerMessageHeader(type, (uint)payload.Length, timestampNs).Write(message);
        payload.CopyTo(message.AsSpan(LayerMessageHeader.Size));

        return message;
    }

    /// <summary>
    /// <see cref="LayerMessageType.StatusRequest"/>: the daemon answers with one
    /// <see cref="LayerMessageType.GameStarted"/> per process it knows.
    /// </summary>
    /// <param name="timestampNs">Time stamp for the header, in nanoseconds.</param>
    public static byte[] StatusRequest(ulong timestampNs) => Message(LayerMessageType.StatusRequest, [], timestampNs);

    /// <summary>
    /// <see cref="LayerMessageType.StartCapture"/>: subscribes the connection to the frames of one
    /// process. The payload is the process id as the native <c>pid_t</c>, 32 bits.
    /// </summary>
    /// <param name="processId">Process whose frames the daemon shall route to this connection.</param>
    /// <param name="timestampNs">Time stamp for the header, in nanoseconds.</param>
    public static byte[] StartCapture(int processId, ulong timestampNs)
    {
        Span<byte> payload = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(payload, processId);

        return Message(LayerMessageType.StartCapture, payload, timestampNs);
    }
}
