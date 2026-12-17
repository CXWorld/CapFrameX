using CapFrameX.Service.Linux.Capture.Protocol;

namespace CapFrameX.Service.Linux.Capture.Daemon;

/// <summary>Where the capture daemon listens for its clients.</summary>
public static class DaemonSocketPath
{
    /// <summary>
    /// The environment variable that puts the daemon's sockets into another directory
    /// (<c>CAPFRAMEX_SOCKET_DIR</c>). The daemon and the layers read it too, so whoever sets it has
    /// to set it for all three.
    /// </summary>
    public const string DirectoryVariable = LayerProtocol.SocketDirectoryVariable;

    /// <summary>
    /// The daemon's client socket: <c>capframex-client.sock</c> in the directory the daemon and the
    /// layers agree on.
    /// </summary>
    /// <remarks>
    /// That directory is <c>$HOME/.config/capframex</c> - under the home directory because Steam's
    /// container shares it with the host, which holds for neither <c>/tmp</c> nor
    /// <c>$XDG_RUNTIME_DIR</c>, and under <c>.config</c> whatever <c>XDG_CONFIG_HOME</c> says, so the
    /// service has to look there rather than in its own configuration folder. The daemon and the
    /// layers build the path themselves and take another directory from
    /// <see cref="DirectoryVariable"/> only when it holds an absolute path; this method decides
    /// the same way, or the service would wait on a socket nobody opens.
    /// </remarks>
    /// <param name="homeDirectory">The user's home directory.</param>
    /// <param name="overrideDirectory">
    /// The value of <see cref="DirectoryVariable"/>, if any. Anything but an absolute path is
    /// ignored, as the daemon ignores it.
    /// </param>
    public static string For(string homeDirectory, string? overrideDirectory = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(homeDirectory);

        // The daemon's test, character for character: a path of Linux is absolute when it starts
        // with a slash, wherever this code runs.
        return overrideDirectory is ['/', ..]
            ? Path.Combine(overrideDirectory, LayerProtocol.ClientSocketName)
            : Path.Combine(homeDirectory, LayerProtocol.SocketDirectory, LayerProtocol.ClientSocketName);
    }
}
