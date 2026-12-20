namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// Builds the messages a client sends to the daemon: a header followed by its payload, in one
/// buffer.
/// </summary>
/// <remarks>
/// The daemon reads its clients as a byte stream and does not care how a message is cut into
/// writes. One buffer per message is for the sender: whoever writes whole buffers one after the
/// other cannot interleave two messages.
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
    /// <see cref="LayerMessageType.ClientHello"/>: the first message of a client, which says that
    /// it speaks <see cref="LayerProtocol.Version"/>. The daemon answers with a welcome and, when
    /// it accepts, with every process it knows.
    /// </summary>
    /// <param name="timestampNs">Time stamp for the header, in nanoseconds.</param>
    public static byte[] Hello(ulong timestampNs)
    {
        Span<byte> payload = stackalloc byte[LayerProtocol.ClientHello.Size];

        payload.Clear();
        LayerProtocol.ClientHello.ProtocolVersion.Write(payload, LayerProtocol.Version);

        return Message(LayerMessageType.ClientHello, payload, timestampNs);
    }

    /// <summary>
    /// <see cref="LayerMessageType.ClientSubscribe"/>: asks for the frames of a process, which may
    /// not have connected yet.
    /// </summary>
    /// <param name="processId">The process.</param>
    /// <param name="timestampNs">Time stamp for the header, in nanoseconds.</param>
    public static byte[] Subscribe(int processId, ulong timestampNs) =>
        Process(LayerMessageType.ClientSubscribe, processId, timestampNs);

    /// <summary><see cref="LayerMessageType.ClientUnsubscribe"/>: stops asking for the frames of a process.</summary>
    /// <param name="processId">The process.</param>
    /// <param name="timestampNs">Time stamp for the header, in nanoseconds.</param>
    public static byte[] Unsubscribe(int processId, ulong timestampNs) =>
        Process(LayerMessageType.ClientUnsubscribe, processId, timestampNs);

    /// <summary>A message whose payload names a process (<c>cfx_process_ref</c>).</summary>
    /// <summary>Names the hotkeys to report; none to have no more reported.</summary>
    /// <param name="hotkeys">The hotkeys, at most <see cref="LayerProtocol.MaxHotkeys"/>.</param>
    /// <param name="timestampNs">The time for the header, in nanoseconds on the monotonic clock.</param>
    public static byte[] Hotkeys(IReadOnlyList<LayerHotkey> hotkeys, ulong timestampNs)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hotkeys.Count, LayerProtocol.MaxHotkeys);

        Span<byte> payload = stackalloc byte[LayerProtocol.HotkeyList.Size];

        payload.Clear();
        LayerProtocol.HotkeyList.Count.Write(payload, (uint)hotkeys.Count);

        for (var index = 0; index < hotkeys.Count; index++)
        {
            var entry = payload.Slice(LayerProtocol.HotkeyList.Hotkeys.Offset + index * LayerProtocol.Hotkey.Size, LayerProtocol.Hotkey.Size);

            LayerProtocol.Hotkey.Id.Write(entry, hotkeys[index].Id);
            LayerProtocol.Hotkey.Modifiers.Write(entry, hotkeys[index].Modifiers);
            LayerProtocol.Hotkey.Keysym.Write(entry, hotkeys[index].Keysym);
            LayerProtocol.Hotkey.KeyCode.Write(entry, hotkeys[index].KeyCode);
        }

        return Message(LayerMessageType.ClientHotkeys, payload, timestampNs);
    }

    private static byte[] Process(LayerMessageType type, int processId, ulong timestampNs)
    {
        Span<byte> payload = stackalloc byte[LayerProcessRef.Size];

        payload.Clear();
        LayerProtocol.ProcessRef.Pid.Write(payload, processId);

        return Message(type, payload, timestampNs);
    }
}
