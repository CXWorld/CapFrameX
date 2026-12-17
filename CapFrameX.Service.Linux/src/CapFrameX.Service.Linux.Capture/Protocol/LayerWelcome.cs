namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// The daemon's answer to a client's hello: the payload of
/// <see cref="LayerMessageType.ClientWelcome"/>.
/// </summary>
/// <remarks>
/// Mirrors <c>cfx_welcome</c>. A daemon that speaks another protocol version still answers, with
/// its own version and <paramref name="Accepted"/> unset, and then closes the connection: the
/// header and this structure are what every version of the protocol has to keep.
/// </remarks>
/// <param name="ProtocolVersion">The protocol version the daemon speaks.</param>
/// <param name="Accepted">Whether the daemon takes this client.</param>
/// <param name="DaemonVersion">The version number of the daemon's build.</param>
public readonly record struct LayerWelcome(uint ProtocolVersion, bool Accepted, uint DaemonVersion)
{
    /// <summary>Size of the payload on the wire, in bytes.</summary>
    public const int Size = LayerProtocol.Welcome.Size;

    /// <summary>
    /// Reads the payload. Returns <c>false</c> unless it is exactly <see cref="Size"/> bytes long:
    /// a payload of another length is not this structure.
    /// </summary>
    /// <param name="payload">Payload of a welcome message.</param>
    /// <param name="welcome">The answer when this returns <c>true</c>.</param>
    public static bool TryRead(ReadOnlySpan<byte> payload, out LayerWelcome welcome)
    {
        if (payload.Length != Size)
        {
            welcome = default;
            return false;
        }

        welcome = new LayerWelcome(
            LayerProtocol.Welcome.ProtocolVersion.ReadUInt32(payload),
            LayerProtocol.Welcome.Accepted.ReadUInt32(payload) != 0,
            LayerProtocol.Welcome.DaemonVersion.ReadUInt32(payload));

        return true;
    }
}
