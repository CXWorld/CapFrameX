using CapFrameX.Service.Linux.Capture.Daemon;

namespace CapFrameX.Service.Linux.Tests.Daemon;

/// <summary>
/// The daemon and the layers build the sockets' directory themselves; the service has to arrive at
/// the same one, or it waits on a socket nobody opens.
/// </summary>
/// <remarks>
/// The paths are Linux paths, compared with forward slashes: where these tests run on Windows,
/// <see cref="Path.Combine(string, string)"/> joins with the other one.
/// </remarks>
public sealed class DaemonSocketPathTests
{
    private static string For(string home, string? overrideDirectory = null) =>
        DaemonSocketPath.For(home, overrideDirectory).Replace('\\', '/');

    [Fact]
    public void The_client_socket_lies_under_the_home_directorys_config_folder()
    {
        Assert.Equal("/home/tester/.config/capframex/capframex-client.sock", For("/home/tester"));
        Assert.Equal("/home/tester/.config/capframex/capframex-client.sock", For("/home/tester", null));
    }

    [Fact]
    public void An_absolute_directory_in_the_variable_takes_the_place_of_the_one_under_home()
    {
        Assert.Equal("/run/user/1000/cfx/capframex-client.sock", For("/home/tester", "/run/user/1000/cfx"));
        Assert.Equal("/tmp/cfx-test/capframex-client.sock", For("/home/tester", "/tmp/cfx-test/"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative/path")]
    [InlineData("./here")]
    [InlineData("~/sockets")]
    [InlineData(" /leading/space")]
    public void Anything_but_an_absolute_path_in_the_variable_is_ignored_as_the_daemon_ignores_it(string overrideDirectory)
    {
        Assert.Equal("/home/tester/.config/capframex/capframex-client.sock", For("/home/tester", overrideDirectory));
    }

    [Fact]
    public void The_variable_is_the_one_the_daemon_and_the_layers_read()
    {
        Assert.Equal("CAPFRAMEX_SOCKET_DIR", DaemonSocketPath.DirectoryVariable);
    }

    [Fact]
    public void Without_a_home_directory_there_is_no_path_to_guess()
    {
        Assert.Throws<ArgumentException>(() => DaemonSocketPath.For(string.Empty));
        Assert.Throws<ArgumentNullException>(() => DaemonSocketPath.For(null!));
    }
}
