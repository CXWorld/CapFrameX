namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// Reassembles the daemon's messages from a stream socket.
/// </summary>
/// <remarks>
/// A stream socket delivers bytes, not messages: a read can end mid-header, carry several messages
/// at once, or split a frame batch. Feeding every read through this reader keeps that concern out
/// of the link. The reader enforces the protocol's payload limit, because a corrupted length must
/// not turn into an allocation - and because nothing can be read behind a length that is wrong.
/// </remarks>
public sealed class LayerProtocolReader
{
    /// <summary>Largest payload accepted, in bytes: <c>CFX_MAX_CLIENT_PAYLOAD</c>.</summary>
    public const int MaxPayloadSize = LayerProtocol.MaxClientPayload;

    private byte[] _buffer;
    private int _start;
    private int _end;

    /// <summary>Creates a reader.</summary>
    /// <param name="initialCapacity">Initial buffer size in bytes.</param>
    public LayerProtocolReader(int initialCapacity = 64 * 1024) =>
        _buffer = new byte[Math.Max(initialCapacity, LayerMessageHeader.Size)];

    /// <summary>Bytes buffered but not yet forming a complete message.</summary>
    public int PendingBytes => _end - _start;

    /// <summary>
    /// Appends received bytes. Payloads handed out by <see cref="TryReadMessage"/> before this call
    /// are no longer valid: the buffer is compacted here.
    /// </summary>
    /// <param name="data">Bytes as they came off the socket.</param>
    public void Append(ReadOnlySpan<byte> data)
    {
        Compact();
        EnsureCapacity(_end + data.Length);
        data.CopyTo(_buffer.AsSpan(_end));
        _end += data.Length;
    }

    /// <summary>
    /// Takes the next complete message.
    /// </summary>
    /// <param name="header">Header of the message when this returns <c>true</c>.</param>
    /// <param name="payload">
    /// Payload of the message when this returns <c>true</c>. It points into the reader's buffer and
    /// stays valid until the next <see cref="Append"/>, also across further calls of this method.
    /// </param>
    /// <exception cref="InvalidDataException">
    /// The peer announced a payload beyond <see cref="MaxPayloadSize"/>. The connection cannot be
    /// resynchronised after that and has to be dropped.
    /// </exception>
    public bool TryReadMessage(out LayerMessageHeader header, out ReadOnlyMemory<byte> payload)
    {
        payload = default;

        if (!LayerMessageHeader.TryRead(_buffer.AsSpan(_start, _end - _start), out header))
        {
            return false;
        }

        if (header.PayloadSize > MaxPayloadSize)
        {
            throw new InvalidDataException(
                $"A message announces a payload of {header.PayloadSize} bytes; the protocol allows {MaxPayloadSize}.");
        }

        var total = LayerMessageHeader.Size + (int)header.PayloadSize;

        if (_end - _start < total)
        {
            return false;
        }

        // The message is not moved: with several messages in one read, compacting here would
        // overwrite the payload just handed out with the bytes of the next message.
        payload = _buffer.AsMemory(_start + LayerMessageHeader.Size, (int)header.PayloadSize);
        _start += total;
        return true;
    }

    /// <summary>Moves the bytes that were not read yet to the front of the buffer.</summary>
    private void Compact()
    {
        if (_start == 0)
        {
            return;
        }

        var pending = _end - _start;

        if (pending > 0)
        {
            _buffer.AsSpan(_start, pending).CopyTo(_buffer);
        }

        _start = 0;
        _end = pending;
    }

    private void EnsureCapacity(int required)
    {
        if (_buffer.Length >= required)
        {
            return;
        }

        var capacity = _buffer.Length;

        while (capacity < required)
        {
            capacity *= 2;
        }

        Array.Resize(ref _buffer, capacity);
    }
}
