using CapFrameX.Service.Linux.Capture.Daemon;

namespace CapFrameX.Service.Linux.Tests.Daemon;

/// <summary>
/// The daemon and the layer build the socket's path themselves; the service has to arrive at the
/// same one, or it waits on a socket nobody opens.
/// </summary>
public sealed class DaemonSocketPathTests
{
    [Fact]
    public void The_socket_lies_under_the_home_directorys_config_folder()
    {
        Assert.Equal(
            Path.Combine("/home/tester", ".config", "capframex", "capframex.sock"),
            DaemonSocketPath.For("/home/tester"));
    }
}
