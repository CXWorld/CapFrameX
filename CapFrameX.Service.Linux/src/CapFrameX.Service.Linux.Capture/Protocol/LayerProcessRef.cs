namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// Names a process: the payload of <see cref="LayerMessageType.ProcessGone"/>, and of the
/// subscribe and unsubscribe messages <see cref="LayerMessageWriter"/> builds.
/// </summary>
/// <remarks>Mirrors <c>cfx_process_ref</c>.</remarks>
/// <param name="ProcessId">The process, as <see cref="LayerProcessInfo.ProcessId"/> names it.</param>
public readonly record struct LayerProcessRef(int ProcessId)
{
    /// <summary>Size of the payload on the wire, in bytes.</summary>
    public const int Size = LayerProtocol.ProcessRef.Size;

    /// <summary>
    /// Reads the payload. Returns <c>false</c> unless it is exactly <see cref="Size"/> bytes long.
    /// </summary>
    /// <param name="payload">Payload of a message that names a process.</param>
    /// <param name="process">The process when this returns <c>true</c>.</param>
    public static bool TryRead(ReadOnlySpan<byte> payload, out LayerProcessRef process)
    {
        if (payload.Length != Size)
        {
            process = default;
            return false;
        }

        process = new LayerProcessRef(LayerProtocol.ProcessRef.Pid.ReadInt32(payload));

        return true;
    }
}
