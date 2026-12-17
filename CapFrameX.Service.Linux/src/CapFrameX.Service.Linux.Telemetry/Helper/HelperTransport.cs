using System.Net.Sockets;

namespace CapFrameX.Service.Linux.Telemetry.Helper;

/// <summary>How the client reaches a helper: a socket on a real machine, a helper in memory in tests.</summary>
internal interface IHelperTransport
{
    /// <summary>Whether something is at the path the helper listens on; costs one stat call and starts nothing.</summary>
    bool Exists(string path);

    /// <summary>Connects; throws <see cref="HelperUnreachableException"/> with what went wrong.</summary>
    IHelperConnection Connect(string path);
}

/// <summary>One connection to a helper: messages in both directions, never a part of one.</summary>
internal interface IHelperConnection : IDisposable
{
    /// <summary>Sends one message; throws <see cref="IOException"/> when the helper is gone.</summary>
    void Send(ReadOnlySpan<byte> message);

    /// <summary>
    /// The next message: its length in <paramref name="buffer"/>, 0 when the helper closed the
    /// connection, -1 when nothing arrived within <paramref name="wait"/> (zero: do not wait).
    /// Throws <see cref="IOException"/> when the connection broke.
    /// </summary>
    int Receive(Span<byte> buffer, TimeSpan wait);
}

/// <summary>Why a helper could not be connected to, phrased for a user.</summary>
/// <param name="message">What went wrong.</param>
/// <param name="installed">Whether a helper is there at all: false when its socket does not exist.</param>
internal sealed class HelperUnreachableException(string message, bool installed) : Exception(message)
{
    /// <summary>Whether a helper is there at all.</summary>
    public bool Installed { get; } = installed;
}

/// <summary>The helper's Unix domain socket, a <c>SOCK_SEQPACKET</c> socket.</summary>
/// <remarks>
/// Every message is one datagram, so a receive never returns half of one or two at once. The
/// socket belongs to the user it serves; systemd listens on it and starts the helper with the first
/// connection, which therefore takes as long as the helper's start - some milliseconds.
/// </remarks>
internal sealed class UnixSeqpacketTransport : IHelperTransport
{
    /// <inheritdoc />
    public bool Exists(string path) => File.Exists(path);

    /// <inheritdoc />
    public IHelperConnection Connect(string path)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Seqpacket, ProtocolType.Unspecified);

        try
        {
            socket.Connect(new UnixDomainSocketEndPoint(path));

            return new Connection(socket);
        }
        catch (SocketException exception)
        {
            socket.Dispose();

            if (!File.Exists(path))
            {
                throw new HelperUnreachableException($"its socket {path} does not exist", installed: false);
            }

            throw exception.SocketErrorCode switch
            {
                SocketError.AccessDenied => new HelperUnreachableException(
                    $"its socket {path} belongs to another user: the helper was installed for another user id", installed: true),
                SocketError.ConnectionRefused => new HelperUnreachableException(
                    $"nothing listens on its socket {path}: its socket unit is stopped", installed: true),
                _ => new HelperUnreachableException($"connecting to {path} failed: {exception.Message}", installed: true),
            };
        }
    }

    private sealed class Connection(Socket socket) : IHelperConnection
    {
        public void Send(ReadOnlySpan<byte> message)
        {
            try
            {
                socket.Send(message);
            }
            catch (SocketException exception)
            {
                throw new IOException(exception.Message, exception);
            }
        }

        public int Receive(Span<byte> buffer, TimeSpan wait)
        {
            try
            {
                var microseconds = wait <= TimeSpan.Zero ? 0 : (int)Math.Min(wait.TotalMicroseconds, int.MaxValue);

                if (!socket.Poll(microseconds, SelectMode.SelectRead))
                {
                    return -1;
                }

                return socket.Receive(buffer);
            }
            catch (SocketException exception)
            {
                throw new IOException(exception.Message, exception);
            }
        }

        public void Dispose() => socket.Dispose();
    }
}
