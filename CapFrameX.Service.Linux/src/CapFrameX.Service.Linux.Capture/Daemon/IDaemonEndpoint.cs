using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Linux.Capture.Daemon;

/// <summary>Where the daemon listens, and how a connection to it is opened.</summary>
/// <remarks>
/// Its own seam so <see cref="DaemonLayerLink"/> can be tested against a connect that never
/// returns, which no local socket produces on demand.
/// </remarks>
public interface IDaemonEndpoint
{
    /// <summary>The endpoint as a user would name it, for reasons and log lines: the socket's path.</summary>
    string Name { get; }

    /// <summary>
    /// Whether there is something to connect to, with a reason a user understands when there is
    /// not. Cheap: it looks, it does not connect.
    /// </summary>
    PlatformAvailability Probe();

    /// <summary>Opens one connection.</summary>
    /// <param name="cancellationToken">Gives the connect up.</param>
    /// <returns>The connection; disposing it closes it.</returns>
    ValueTask<Stream> ConnectAsync(CancellationToken cancellationToken);
}
