namespace CapFrameX.Service.Linux.Capture.Daemon;

/// <summary>Where the capture daemon listens.</summary>
public static class DaemonSocketPath
{
    /// <summary>
    /// The socket the daemon and the layer agree on: <c>$HOME/.config/capframex/capframex.sock</c>.
    /// </summary>
    /// <remarks>
    /// Both build this path themselves from the home directory (<c>create_socket</c> in the
    /// daemon's <c>ipc.c</c>, <c>get_socket_path</c> in the layer's <c>ipc_client.c</c>), so it is
    /// under <c>.config</c> whatever <c>XDG_CONFIG_HOME</c> says, and the service has to look
    /// there rather than in its own configuration folder.
    /// </remarks>
    /// <param name="homeDirectory">The user's home directory.</param>
    public static string For(string homeDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(homeDirectory);

        return Path.Combine(homeDirectory, ".config", "capframex", "capframex.sock");
    }
}
