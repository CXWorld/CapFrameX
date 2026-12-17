using System.Net.Sockets;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Linux.Capture.Daemon;

/// <summary>The daemon's Unix domain socket for its clients, a stream socket.</summary>
/// <remarks>
/// The path is the host's to decide; <see cref="DaemonSocketPath"/> builds the one the daemon
/// listens on. The daemon creates the socket for its user alone (mode 0600) and checks who
/// connects, so the service has to run as the user whose games it captures.
/// </remarks>
public sealed class UnixSocketDaemonEndpoint : IDaemonEndpoint
{
    private readonly UnixDomainSocketEndPoint? _endPoint;
    private readonly PlatformAvailability _missing;
    private readonly PlatformAvailability? _unusable;

    /// <summary>Creates the endpoint; nothing is opened.</summary>
    /// <param name="socketPath">Path of the daemon's client socket.</param>
    public UnixSocketDaemonEndpoint(string socketPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(socketPath);

        Name = socketPath;
        _missing = PlatformAvailability.Unavailable(
            $"The CapFrameX capture daemon is not running: its socket {socketPath} does not exist. "
            + "Start it with 'systemctl --user start capframex-daemon'; a game then delivers its frames through "
            + "the CapFrameX Vulkan layer.");

        if (!Socket.OSSupportsUnixDomainSockets)
        {
            _unusable = PlatformAvailability.Unavailable("This system has no Unix domain sockets, which the CapFrameX capture daemon is reached through.");

            return;
        }

        try
        {
            _endPoint = new UnixDomainSocketEndPoint(socketPath);
        }
        catch (ArgumentException exception)
        {
            // A path longer than a socket address holds. The service must still start, and say why
            // it cannot capture.
            _unusable = PlatformAvailability.Unavailable(
                $"The path of the CapFrameX capture daemon's socket, {socketPath}, cannot be used as a socket address: {exception.Message}");
        }
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public PlatformAvailability Probe()
    {
        if (_unusable is not null)
        {
            return _unusable;
        }

        // One stat call. A socket nobody listens on any more passes; only a connect finds that out.
        return File.Exists(Name) ? PlatformAvailability.Available : _missing;
    }

    /// <inheritdoc />
    public async ValueTask<Stream> ConnectAsync(CancellationToken cancellationToken)
    {
        if (_endPoint is null)
        {
            throw new IOException(_unusable?.Reason ?? "The socket path cannot be used.");
        }

        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

        try
        {
            await socket.ConnectAsync(_endPoint, cancellationToken);

            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();

            throw;
        }
    }
}
