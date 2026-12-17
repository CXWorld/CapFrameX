using System.Net.Sockets;
using CapFrameX.Service.Linux.Capture.Daemon;

namespace CapFrameX.Service.Linux.Tests.Daemon;

/// <summary>
/// The one piece between the link and the daemon that the in-memory daemon leaves out: the Unix
/// domain socket itself.
/// </summary>
/// <remarks>
/// Windows 10 and later have Unix domain stream sockets, which is why this runs where no Linux is.
/// The listener here answers a hello by hand; everything a daemon does beyond that is the business
/// of <see cref="DaemonLayerLinkTests"/>.
/// </remarks>
public sealed class UnixSocketDaemonEndpointTests : IDisposable
{
    // A folder of its own with a short name: a socket address holds 108 bytes of path.
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("cfx-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task The_link_says_hello_and_takes_the_welcome_over_a_real_socket()
    {
        var path = Path.Combine(_folder.FullName, "capframex-client.sock");

        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen(1);

        var listening = new RecordingListener();
        var link = new DaemonLayerLink(path);

        Assert.True(link.Availability.IsAvailable);

        link.Start(listening);

        try
        {
            using var accepted = await listener.AcceptAsync().WaitAsync(TimeSpan.FromSeconds(10));

            // The hello: a header of 16 bytes and cfx_client_hello.
            var hello = new byte[24];
            var received = 0;

            while (received < hello.Length)
            {
                var read = await accepted.ReceiveAsync(hello.AsMemory(received)).AsTask().WaitAsync(TimeSpan.FromSeconds(10));

                Assert.NotEqual(0, read);
                received += read;
            }

            Assert.Equal(DaemonWire.HelloType, BitConverter.ToUInt32(hello, 0));
            Assert.Equal(2u, BitConverter.ToUInt32(hello, 16));

            await accepted.SendAsync(DaemonWire.Welcome(2, accepted: true, daemonVersion: 5));
            await accepted.SendAsync(DaemonWire.ProcessMessage(DaemonWire.ProcessInfo(4711, "vkcube", executablePath: "/usr/bin/vkcube")));

            await Eventually.Until(() => listening.Appeared.Count == 1, "the process over the socket");

            Assert.Equal("daemon 5, protocol 2", link.Version);
            Assert.Equal("vkcube", listening.Appeared[0].Name);

            // The daemon ends in order: the client reads the end of the stream.
            accepted.Shutdown(SocketShutdown.Both);
            accepted.Close();

            await Eventually.Until(() => listening.Lost.Count == 1, "the lost link");

            Assert.Contains("closed the connection", listening.Lost[0]);
        }
        finally
        {
            link.Stop();
        }
    }

    [Fact]
    public void A_socket_that_is_not_there_is_the_daemon_that_is_not_running()
    {
        var path = Path.Combine(_folder.FullName, "capframex-client.sock");
        var endpoint = new UnixSocketDaemonEndpoint(path);

        var probe = endpoint.Probe();

        Assert.Equal(path, endpoint.Name);
        Assert.False(probe.IsAvailable);
        Assert.Contains("is not running", probe.Reason);
        Assert.Contains(path, probe.Reason);
        Assert.Contains("systemctl --user start capframex-daemon", probe.Reason);
    }
}
