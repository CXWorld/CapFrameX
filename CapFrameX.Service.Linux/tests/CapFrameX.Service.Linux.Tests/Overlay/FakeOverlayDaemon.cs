using System.Net.Sockets;
using System.Text;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Capture.Daemon;
using CapFrameX.Service.Linux.Tests.Daemon;

namespace CapFrameX.Service.Linux.Tests.Overlay;

/// <summary>
/// Stands in for the publisher's side of <c>capframex-daemon</c>, overlay protocol version 1, over
/// in-memory connections. Its messages are written and read by hand from
/// <c>capframex_overlay_protocol.h</c>, not with the code under test.
/// </summary>
internal sealed class FakeOverlayDaemon : IDaemonEndpoint
{
    private readonly Lock _gate = new();
    private readonly List<Publisher> _publishers = [];

    public string Name => "/home/tester/.config/capframex/capframex-client.sock";

    /// <summary>Whether the daemon runs.</summary>
    public bool Running { get; set; } = true;

    /// <summary>The overlay protocol it speaks; 0 for a daemon from before there was one.</summary>
    public uint Version { get; set; } = 1;

    /// <summary>Whether it answers at all.</summary>
    public bool Answers { get; set; } = true;

    /// <summary>Every connection so far.</summary>
    public IReadOnlyList<Publisher> Publishers
    {
        get
        {
            lock (_gate)
            {
                return [.. _publishers];
            }
        }
    }

    public PlatformAvailability Probe() =>
        Running ? PlatformAvailability.Available : PlatformAvailability.Unavailable("The CapFrameX capture daemon is not running.");

    public ValueTask<Stream> ConnectAsync(CancellationToken cancellationToken)
    {
        if (!Running)
        {
            throw new SocketException((int)SocketError.ConnectionRefused);
        }

        var toClient = new MemoryPipe();
        var toDaemon = new MemoryPipe();
        var publisher = new Publisher(this, toDaemon, toClient);

        lock (_gate)
        {
            _publishers.Add(publisher);
        }

        return new ValueTask<Stream>(new MemoryConnection(toClient, toDaemon));
    }

    /// <summary>Waits for a connection whose hello was accepted.</summary>
    public async Task<Publisher> PublisherAsync(int index = 0)
    {
        await Eventually.Until(() => Publishers.Count > index && Publishers[index].Greeted, $"connection {index + 1} of the publisher");

        return Publishers[index];
    }

    /// <summary>One connection, and what the daemon knows from it.</summary>
    internal sealed class Publisher
    {
        private readonly FakeOverlayDaemon _daemon;
        private readonly MemoryPipe _fromClient;
        private readonly MemoryPipe _toClient;
        private readonly Lock _gate = new();
        private readonly List<uint> _types = [];
        private readonly MemoryStream _receiving = new();
        private (ulong Revision, uint Size) _announced;

        public Publisher(FakeOverlayDaemon daemon, MemoryPipe fromClient, MemoryPipe toClient)
        {
            (_daemon, _fromClient, _toClient) = (daemon, fromClient, toClient);
            _ = ReadAsync();
        }

        public bool Greeted { get; private set; }

        public bool ClosedByPeer { get; private set; }

        /// <summary>The complete scenes it sent.</summary>
        public List<(ulong Revision, byte[] File)> Scenes { get; } = [];

        public List<(ulong Revision, string Json)> Values { get; } = [];

        public (int ProcessId, bool Visible)? Target { get; private set; }

        public uint[]? Options { get; private set; }

        /// <summary>What it did against the protocol, where the real daemon closes the connection.</summary>
        public string? Offence { get; private set; }

        /// <summary>The types of its messages after the hello, data pieces of a scene once.</summary>
        public IReadOnlyList<uint> Types
        {
            get
            {
                lock (_gate)
                {
                    return [.. _types];
                }
            }
        }

        /// <summary>Reports a process with the overlay layer: <c>cfx_overlay_process</c>.</summary>
        public void Process(int processId, uint state, ulong revision, uint width = 0, uint height = 0, string detail = "")
        {
            var payload = new byte[144];
            BitConverter.TryWriteBytes(payload, processId);
            BitConverter.TryWriteBytes(payload.AsSpan(4), processId);
            BitConverter.TryWriteBytes(payload.AsSpan(8), 1u);
            BitConverter.TryWriteBytes(payload.AsSpan(12), 64u);
            BitConverter.TryWriteBytes(payload.AsSpan(16), state);
            BitConverter.TryWriteBytes(payload.AsSpan(20), width);
            BitConverter.TryWriteBytes(payload.AsSpan(24), height);
            BitConverter.TryWriteBytes(payload.AsSpan(32), revision);
            Encoding.UTF8.GetBytes(detail, payload.AsSpan(40, 103));
            Send(0x482, payload);
        }

        /// <summary>The layer of a process is gone: <c>cfx_overlay_process_ref</c>.</summary>
        public void Gone(int processId) => Send(0x483, [.. BitConverter.GetBytes(processId), 0, 0, 0, 0]);

        public void Send(uint type, byte[] payload) =>
            _toClient.Write([.. BitConverter.GetBytes(type), .. BitConverter.GetBytes(payload.Length), .. new byte[8], .. payload]);

        public void Close()
        {
            _toClient.Complete();
            _fromClient.Complete();
        }

        private async Task ReadAsync()
        {
            var pending = new List<byte>();
            var buffer = new byte[200_000];

            while (await _fromClient.ReadAsync(buffer, CancellationToken.None) is > 0 and var read)
            {
                pending.AddRange(buffer.AsSpan(0, read));

                while (pending.Count >= 16)
                {
                    var bytes = pending.ToArray();
                    var total = 16 + BitConverter.ToInt32(bytes, 4);

                    if (bytes.Length < total)
                    {
                        break;
                    }

                    Handle(BitConverter.ToUInt32(bytes, 0), bytes[16..total]);
                    pending.RemoveRange(0, total);
                }
            }

            ClosedByPeer = true;
        }

        private void Handle(uint type, byte[] payload)
        {
            if (!Greeted)
            {
                if (!_daemon.Answers)
                {
                    return;
                }

                // A daemon from before the overlay closes a connection that begins with a hello it does not know.
                if (type != 0x401 || _daemon.Version == 0)
                {
                    Close();

                    return;
                }

                var accepted = BitConverter.ToUInt32(payload) == _daemon.Version;
                Greeted = accepted;
                Send(0x481, [.. BitConverter.GetBytes(_daemon.Version), .. BitConverter.GetBytes(accepted ? 1 : 0), .. BitConverter.GetBytes(3), 0, 0, 0, 0]);

                if (!accepted)
                {
                    Close();
                }

                return;
            }

            lock (_gate)
            {
                if (type != 0x406 || _types.LastOrDefault() != 0x406)
                {
                    _types.Add(type);
                }

                if (payload.Length > 65536)
                {
                    Offence = "a message longer than the daemon takes";
                }

                switch (type)
                {
                    case 0x402:
                        Target = (BitConverter.ToInt32(payload), BitConverter.ToUInt32(payload, 4) != 0);
                        break;

                    case 0x403:
                        Options = [.. Enumerable.Range(0, 5).Select(index => BitConverter.ToUInt32(payload, index * 4))];
                        break;

                    case 0x404:
                        Values.Add((BitConverter.ToUInt64(payload), Encoding.UTF8.GetString(payload, 8, payload.Length - 8)));
                        break;

                    case 0x405:
                        _announced = (BitConverter.ToUInt64(payload), BitConverter.ToUInt32(payload, 8));
                        _receiving.SetLength(0);
                        break;

                    case 0x406:
                        _receiving.Write(payload);
                        break;

                    case 0x407 when _receiving.Length == _announced.Size && BitConverter.ToUInt64(payload) == _announced.Revision:
                        Scenes.Add((_announced.Revision, _receiving.ToArray()));
                        break;

                    default:
                        Offence = $"message 0x{type:X}";
                        break;
                }
            }
        }
    }
}
