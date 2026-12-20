using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Capture.Daemon;
using CapFrameX.Service.Linux.Capture.FrameSource;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Linux.Tests.Daemon;

/// <summary>
/// Stands in for <c>capframex-daemon</c>, protocol version 2, without a socket: every connection is
/// a pair of in-memory byte streams.
/// </summary>
/// <remarks>
/// <para>
/// It answers as the daemon's <c>server.c</c> does: a welcome for a hello, with a refusal and the
/// end of the connection for another protocol version; the processes it knows for a client it
/// accepted; frames only for the processes a client subscribed to. A test that needs a daemon
/// which misbehaves sends the bytes itself through <see cref="FakeDaemonClient.Send"/>.
/// </para>
/// <para>
/// Its messages are encoded by hand (<see cref="DaemonWire"/>), not with the code under test. What
/// it cannot show is how the real daemon behaves: that is read from its sources here, and observed
/// only on a Linux machine.
/// </para>
/// </remarks>
internal sealed class FakeDaemon : IDaemonEndpoint
{
    /// <summary>The build number this daemon names in its welcome.</summary>
    public const uint BuildVersion = 7;

    private readonly List<FakeDaemonClient> _clients = [];
    private readonly Dictionary<int, byte[]> _processes = [];
    private readonly Lock _gate = new();

    public string Name => "/home/tester/.config/capframex/capframex-client.sock";

    /// <summary>Whether the daemon runs. One that does not has no socket either.</summary>
    public bool Running { get; private set; } = true;

    /// <summary>The protocol version the daemon speaks; a client of another one is turned away.</summary>
    public uint ProtocolVersion { get; set; } = 2;

    /// <summary>Whether the daemon answers a hello at all; a daemon that hangs does not.</summary>
    public bool AnswersHello { get; set; } = true;

    /// <summary>What its welcome names as <c>CFX_FEATURE_*</c>: hotkeys, as the real one does.</summary>
    public uint Features { get; set; } = 1;

    /// <summary>
    /// Makes the client's end of the next connections, for a test that needs one that misbehaves;
    /// <c>null</c> for the ordinary one.
    /// </summary>
    public Func<MemoryPipe, MemoryPipe, MemoryConnection>? ConnectionFactory { get; set; }

    /// <summary>Every connection accepted so far, in the order they arrived.</summary>
    public IReadOnlyList<FakeDaemonClient> Clients
    {
        get
        {
            lock (_gate)
            {
                return [.. _clients];
            }
        }
    }

    public PlatformAvailability Probe() =>
        Running
            ? PlatformAvailability.Available
            : PlatformAvailability.Unavailable($"The CapFrameX capture daemon is not running: its socket {Name} does not exist.");

    public ValueTask<Stream> ConnectAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!Running)
            {
                throw new SocketException((int)SocketError.ConnectionRefused);
            }

            var toClient = new MemoryPipe();
            var toDaemon = new MemoryPipe();
            var client = new FakeDaemonClient(this, toDaemon, toClient);

            _clients.Add(client);

            return new ValueTask<Stream>(ConnectionFactory?.Invoke(toClient, toDaemon) ?? new MemoryConnection(toClient, toDaemon));
        }
    }

    /// <summary>Waits for a connection, and for the daemon to have answered its hello.</summary>
    /// <param name="index">Which connection, in the order they arrived.</param>
    public async Task<FakeDaemonClient> ClientAsync(int index = 0)
    {
        FakeDaemonClient? found = null;

        await Eventually.Until(
            () =>
            {
                var clients = Clients;

                found = clients.Count > index ? clients[index] : null;

                return found is { Received.Count: > 0 };
            },
            $"connection {index + 1} and its hello");

        return found!;
    }

    /// <summary>
    /// A layer connected, or what the daemon knows of its process changed: every accepted client
    /// is told.
    /// </summary>
    /// <param name="processInfo">A <c>cfx_process_info</c>, see <see cref="DaemonWire.ProcessInfo"/>.</param>
    public void Announce(byte[] processInfo)
    {
        lock (_gate)
        {
            _processes[BitConverter.ToInt32(processInfo)] = processInfo;

            foreach (var client in _clients.Where(client => client.Greeted))
            {
                client.Send(DaemonWire.Message(DaemonWire.ProcessType, processInfo));
            }
        }
    }

    /// <summary>The layer of a process disconnected: every accepted client is told.</summary>
    public void Gone(int processId)
    {
        lock (_gate)
        {
            _processes.Remove(processId);

            foreach (var client in _clients.Where(client => client.Greeted))
            {
                client.Send(DaemonWire.Gone(processId));
            }
        }
    }

    /// <summary>A layer sent frames: the clients that subscribed to its process get them, in one message.</summary>
    public void Frames(int processId, uint dropped, params byte[][] frames)
    {
        lock (_gate)
        {
            foreach (var client in _clients.Where(client => client.Subscriptions.Contains(processId)))
            {
                client.Send(DaemonWire.FramesMessage(processId, dropped, frames));
            }
        }
    }

    /// <summary>The daemon is stopped: its socket is gone, and every connection is closed in order.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            Running = false;
            _processes.Clear();

            foreach (var client in _clients)
            {
                client.Close();
            }
        }
    }

    /// <summary>The daemon is started again. It knows nothing of before.</summary>
    public void Restart()
    {
        lock (_gate)
        {
            Running = true;
        }
    }

    /// <summary>Handles one message of a client the way the daemon does. Called by the client's reader.</summary>
    internal void Handle(FakeDaemonClient client, uint type, byte[] payload)
    {
        lock (_gate)
        {
            if (type == DaemonWire.HelloType)
            {
                if (!AnswersHello)
                {
                    return;
                }

                var accepted = payload.Length >= 8 && BitConverter.ToUInt32(payload) == ProtocolVersion;

                client.Send(DaemonWire.Welcome(ProtocolVersion, accepted, BuildVersion, Features));

                if (!accepted)
                {
                    client.Close();

                    return;
                }

                if (client.Greeted)
                {
                    return;
                }

                client.Greeted = true;

                foreach (var process in _processes.Values)
                {
                    client.Send(DaemonWire.Message(DaemonWire.ProcessType, process));
                }

                return;
            }

            if (!client.Greeted)
            {
                // "it did not introduce itself" - unless this daemon is the one that does not answer.
                if (AnswersHello)
                {
                    client.Close();
                }

                return;
            }

            if (type is DaemonWire.SubscribeType or DaemonWire.UnsubscribeType && payload.Length >= 8)
            {
                var processId = BitConverter.ToInt32(payload);

                if (type == DaemonWire.SubscribeType)
                {
                    client.Subscribe(processId);
                }
                else
                {
                    client.Unsubscribe(processId);
                }
            }
        }
    }
}

/// <summary>One connection of a client, as the fake daemon has it.</summary>
internal sealed class FakeDaemonClient
{
    private readonly FakeDaemon _daemon;
    private readonly MemoryPipe _fromClient;
    private readonly MemoryPipe _toClient;
    private readonly List<(uint Type, byte[] Payload, byte[] Bytes)> _received = [];
    private readonly HashSet<int> _subscriptions = [];
    private readonly Lock _gate = new();
    private volatile bool _closedHere;
    private volatile bool _closedByPeer;
    private volatile bool _greeted;

    public FakeDaemonClient(FakeDaemon daemon, MemoryPipe fromClient, MemoryPipe toClient)
    {
        _daemon = daemon;
        _fromClient = fromClient;
        _toClient = toClient;
        _ = ReadAsync();
    }

    /// <summary>
    /// The complete messages the client sent, in order: type, payload, and all of its bytes with
    /// the header.
    /// </summary>
    public IReadOnlyList<(uint Type, byte[] Payload, byte[] Bytes)> Received
    {
        get
        {
            lock (_gate)
            {
                return [.. _received];
            }
        }
    }

    /// <summary>The processes the client is subscribed to right now.</summary>
    public IReadOnlySet<int> Subscriptions
    {
        get
        {
            lock (_gate)
            {
                return new HashSet<int>(_subscriptions);
            }
        }
    }

    /// <summary>Whether the daemon accepted the client's hello.</summary>
    public bool Greeted
    {
        get => _greeted;
        set => _greeted = value;
    }

    /// <summary>Whether the client closed the connection.</summary>
    public bool ClosedByPeer => _closedByPeer;

    /// <summary>
    /// Sends the given bytes in one write, whatever they hold. The client gets them in one read,
    /// as long as its buffer takes them: so a test decides what a read ends with.
    /// </summary>
    public void Send(params byte[][] parts) => _toClient.Write(parts.SelectMany(part => part).ToArray());

    /// <summary>Waits until the client's subscription to a process arrived.</summary>
    public Task Subscribed(int processId) =>
        Eventually.Until(() => Subscriptions.Contains(processId), $"the subscription to PID {processId}");

    /// <summary>The messages the client sent after its hello, as (type, process id).</summary>
    public IReadOnlyList<(uint Type, int ProcessId)> Requests() =>
        [.. Received.Skip(1).Select(message => (message.Type, BitConverter.ToInt32(message.Payload)))];

    /// <summary>
    /// Closes the connection from the daemon's side, in order: the client reads the end of the
    /// stream, and what it writes from then on goes nowhere.
    /// </summary>
    public void Close()
    {
        _closedHere = true;
        _toClient.Complete();
        _fromClient.Complete();
    }

    /// <summary>Drops the connection without the orderly end, as a daemon that is killed can.</summary>
    public void Abort()
    {
        _closedHere = true;
        _toClient.Complete(new IOException("Connection reset by peer"));
        _fromClient.Complete();
    }

    internal void Subscribe(int processId)
    {
        lock (_gate)
        {
            _subscriptions.Add(processId);
        }
    }

    internal void Unsubscribe(int processId)
    {
        lock (_gate)
        {
            _subscriptions.Remove(processId);
        }
    }

    private async Task ReadAsync()
    {
        var pending = new List<byte>();
        var buffer = new byte[8192];

        try
        {
            while (true)
            {
                var read = await _fromClient.ReadAsync(buffer, CancellationToken.None);

                if (read == 0)
                {
                    break;
                }

                pending.AddRange(buffer.AsSpan(0, read));

                while (pending.Count >= DaemonWire.HeaderSize)
                {
                    var bytes = pending.ToArray();
                    var total = DaemonWire.HeaderSize + (int)BitConverter.ToUInt32(bytes, 4);

                    if (bytes.Length < total)
                    {
                        break;
                    }

                    var type = BitConverter.ToUInt32(bytes, 0);
                    var payload = bytes[DaemonWire.HeaderSize..total];

                    lock (_gate)
                    {
                        _received.Add((type, payload, bytes[..total]));
                    }

                    pending.RemoveRange(0, total);
                    _daemon.Handle(this, type, payload);
                }
            }
        }
        catch (IOException)
        {
            // Closed from this side.
        }

        _closedByPeer = !_closedHere;
    }
}

/// <summary>
/// One direction of an in-memory connection: what one side writes, the other reads - one write per
/// read, unless the reader's buffer is smaller.
/// </summary>
internal sealed class MemoryPipe
{
    private readonly Channel<byte[]> _chunks = Channel.CreateUnbounded<byte[]>();
    private byte[]? _current;
    private int _offset;

    /// <summary>Hands bytes to the reader. <c>false</c> when the pipe was closed.</summary>
    public bool Write(ReadOnlySpan<byte> data) => data.IsEmpty || _chunks.Writer.TryWrite(data.ToArray());

    /// <summary>Closes the pipe: the reader gets what was written, then the end or the error.</summary>
    public void Complete(Exception? error = null) => _chunks.Writer.TryComplete(error);

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        while (_current is null || _offset == _current.Length)
        {
            if (!await _chunks.Reader.WaitToReadAsync(cancellationToken))
            {
                return 0;
            }

            if (_chunks.Reader.TryRead(out var chunk))
            {
                _current = chunk;
                _offset = 0;
            }
        }

        var count = Math.Min(buffer.Length, _current.Length - _offset);

        _current.AsMemory(_offset, count).CopyTo(buffer);
        _offset += count;

        return count;
    }
}

/// <summary>The client's end of an in-memory connection.</summary>
internal class MemoryConnection(MemoryPipe incoming, MemoryPipe outgoing) : Stream
{
    private int _disposed;

    public override bool CanRead => true;

    public override bool CanWrite => true;

    public override bool CanSeek => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        return incoming.ReadAsync(buffer, cancellationToken);
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        return outgoing.Write(buffer.Span) ? ValueTask.CompletedTask : throw new IOException("Broken pipe");
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Write(byte[] buffer, int offset, int count) =>
        WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        // The other side reads the end of the stream.
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            outgoing.Complete();
        }

        base.Dispose(disposing);
    }
}

/// <summary>
/// The messages of protocol version 2, encoded by hand from <c>capframex_protocol.h</c> and not
/// with the code under test. Integers in the byte order of the machine, as the protocol has them.
/// </summary>
internal static class DaemonWire
{
    public const uint HelloType = 0x201;
    public const uint SubscribeType = 0x202;
    public const uint UnsubscribeType = 0x203;
    public const uint WelcomeType = 0x281;
    public const uint ProcessType = 0x282;
    public const uint GoneType = 0x283;
    public const uint FramesType = 0x284;
    public const uint HotkeysType = 0x204;
    public const uint HotkeyPressedType = 0x285;

    public const int HeaderSize = 16;
    public const int ProcessInfoSize = 9224;
    public const int FrameSize = 64;
    public const uint Wine = 1;

    public const uint Immediate = 0;
    public const uint Mailbox = 1;
    public const uint Fifo = 2;
    public const uint FifoRelaxed = 3;

    public static byte[] Message(uint type, ReadOnlySpan<byte> payload, ulong timestampNs = 42)
    {
        var buffer = new byte[HeaderSize + payload.Length];

        Put(buffer, 0, type);
        Put(buffer, 4, (uint)payload.Length);
        Put(buffer, 8, timestampNs);
        payload.CopyTo(buffer.AsSpan(HeaderSize));

        return buffer;
    }

    /// <summary>A header that announces a payload which does not follow.</summary>
    public static byte[] Header(uint type, uint payloadSize)
    {
        var buffer = new byte[HeaderSize];

        Put(buffer, 0, type);
        Put(buffer, 4, payloadSize);

        return buffer;
    }

    /// <summary><c>cfx_welcome</c> in its message.</summary>
    public static byte[] Welcome(uint protocolVersion, bool accepted, uint daemonVersion, uint features = 0)
    {
        var payload = new byte[16];

        Put(payload, 0, protocolVersion);
        Put(payload, 4, accepted ? 1u : 0u);
        Put(payload, 8, daemonVersion);
        Put(payload, 12, features);

        return Message(WelcomeType, payload);
    }

    /// <summary><c>cfx_process_ref</c> in a gone message.</summary>
    public static byte[] Gone(int processId)
    {
        var payload = new byte[8];

        Put(payload, 0, (uint)processId);

        return Message(GoneType, payload);
    }

    /// <summary><c>cfx_client_hotkey_press</c> in its message.</summary>
    public static byte[] HotkeyPressed(int processId, uint id, ulong pressedNs)
    {
        var payload = new byte[16];

        Put(payload, 0, (uint)processId);
        Put(payload, 4, id);
        BitConverter.TryWriteBytes(payload.AsSpan(8), pressedNs);

        return Message(HotkeyPressedType, payload);
    }

    /// <summary>The entries of a <c>cfx_hotkeys</c>: id, modifiers, keysym, key code.</summary>
    public static IReadOnlyList<(uint Id, uint Modifiers, uint Keysym, uint KeyCode)> Hotkeys(byte[] payload)
    {
        Assert.Equal(136, payload.Length);

        return [.. Enumerable.Range(0, (int)BitConverter.ToUInt32(payload)).Select(index =>
        {
            var at = 8 + (16 * index);

            return (BitConverter.ToUInt32(payload, at), BitConverter.ToUInt32(payload, at + 4), BitConverter.ToUInt32(payload, at + 8), BitConverter.ToUInt32(payload, at + 12));
        })];
    }

    /// <summary>A process message.</summary>
    public static byte[] ProcessMessage(byte[] processInfo) => Message(ProcessType, processInfo);

    /// <summary>
    /// <c>cfx_process_info</c>. Without a swap chain count its swap chain fields stay zero, as the
    /// daemon sends them.
    /// </summary>
    public static byte[] ProcessInfo(
        int processId,
        string name,
        string executablePath = "",
        string programPath = "",
        uint flags = 0,
        string applicationName = "",
        string engineName = "",
        string gpuName = "",
        string launcher = "",
        uint swapchainCount = 0,
        uint width = 0,
        uint height = 0,
        uint presentMode = 0,
        uint vendorId = 0,
        uint driverVersion = 0,
        uint layerVersion = 2)
    {
        var buffer = new byte[ProcessInfoSize];

        Put(buffer, 0, (uint)processId);
        Put(buffer, 4, (uint)processId);
        Put(buffer, 8, flags);
        Put(buffer, 12, layerVersion);
        Put(buffer, 16, 64u);
        Put(buffer, 20, swapchainCount);
        Put(buffer, 24, width);
        Put(buffer, 28, height);
        Put(buffer, 40, presentMode);
        Put(buffer, 48, vendorId);
        Put(buffer, 56, driverVersion);
        Text(buffer, 72, 256, name);
        Text(buffer, 328, 4096, executablePath);
        Text(buffer, 4424, 4096, programPath);
        Text(buffer, 8520, 128, applicationName);
        Text(buffer, 8648, 64, engineName);
        Text(buffer, 8712, 256, gpuName);
        Text(buffer, 8968, 256, launcher);

        return buffer;
    }

    /// <summary>
    /// <c>cfx_frame</c> of a present that began at <paramref name="startNs"/>: the present before it
    /// began <paramref name="frameNs"/> earlier, and both calls took <paramref name="presentNs"/>.
    /// </summary>
    public static byte[] Frame(
        ulong number,
        ulong startNs,
        ulong frameNs = 10_000_000,
        ulong presentNs = 1_000_000,
        uint swapchain = 1,
        ulong displayedNs = 0,
        ulong renderCompleteNs = 0) =>
        RawFrame(number, startNs, startNs + presentNs, startNs - frameNs, startNs - frameNs + presentNs, displayedNs, renderCompleteNs, swapchain);

    /// <summary><c>cfx_frame</c>, field for field.</summary>
    public static byte[] RawFrame(
        ulong number,
        ulong presentStartNs,
        ulong presentEndNs,
        ulong previousStartNs,
        ulong previousEndNs,
        ulong displayedNs = 0,
        ulong renderCompleteNs = 0,
        uint swapchain = 1,
        uint flags = 0)
    {
        var buffer = new byte[FrameSize];

        Put(buffer, 0, number);
        Put(buffer, 8, presentStartNs);
        Put(buffer, 16, presentEndNs);
        Put(buffer, 24, previousStartNs);
        Put(buffer, 32, previousEndNs);
        Put(buffer, 40, displayedNs);
        Put(buffer, 48, renderCompleteNs);
        Put(buffer, 56, swapchain);
        Put(buffer, 60, flags);

        return buffer;
    }

    /// <summary>A frame message: <c>cfx_client_frames_header</c> and its frames.</summary>
    public static byte[] FramesMessage(int processId, uint dropped, params byte[][] frames) =>
        FramesMessage(processId, (uint)frames.Length, dropped, frames);

    /// <summary>A frame message whose header announces a number of frames of its own.</summary>
    public static byte[] FramesMessage(int processId, uint count, uint dropped, byte[][] frames)
    {
        var payload = new byte[16 + frames.Sum(frame => frame.Length)];
        var offset = 16;

        Put(payload, 0, (uint)processId);
        Put(payload, 4, count);
        Put(payload, 8, dropped);

        foreach (var frame in frames)
        {
            frame.CopyTo(payload, offset);
            offset += frame.Length;
        }

        return Message(FramesType, payload);
    }

    public static void Put(byte[] buffer, int offset, uint value) => BitConverter.TryWriteBytes(buffer.AsSpan(offset, 4), value);

    public static void Put(byte[] buffer, int offset, ulong value) => BitConverter.TryWriteBytes(buffer.AsSpan(offset, 8), value);

    /// <summary>Text as the daemon writes it: UTF-8, cut to leave a terminating zero, zero-padded.</summary>
    public static void Text(byte[] buffer, int offset, int size, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);

        bytes.AsSpan(0, Math.Min(bytes.Length, size - 1)).CopyTo(buffer.AsSpan(offset, size));
    }
}

/// <summary>Records what a layer link reports.</summary>
internal sealed class RecordingListener : ILayerLinkListener
{
    private readonly Lock _gate = new();
    private readonly List<LayerProcess> _appeared = [];
    private readonly List<int> _exited = [];
    private readonly List<FrameSample> _frames = [];
    private readonly List<int> _batches = [];
    private readonly List<string> _lost = [];

    public IReadOnlyList<LayerProcess> Appeared
    {
        get
        {
            lock (_gate)
            {
                return [.. _appeared];
            }
        }
    }

    public IReadOnlyList<int> Exited
    {
        get
        {
            lock (_gate)
            {
                return [.. _exited];
            }
        }
    }

    public IReadOnlyList<FrameSample> Frames
    {
        get
        {
            lock (_gate)
            {
                return [.. _frames];
            }
        }
    }

    /// <summary>How many frames each call delivered.</summary>
    public IReadOnlyList<int> Batches
    {
        get
        {
            lock (_gate)
            {
                return [.. _batches];
            }
        }
    }

    public IReadOnlyList<string> Lost
    {
        get
        {
            lock (_gate)
            {
                return [.. _lost];
            }
        }
    }

    public void OnProcessAppeared(LayerProcess process)
    {
        lock (_gate)
        {
            _appeared.Add(process);
        }
    }

    public void OnProcessExited(int processId)
    {
        lock (_gate)
        {
            _exited.Add(processId);
        }
    }

    public void OnFrames(ReadOnlySpan<FrameSample> frames)
    {
        lock (_gate)
        {
            _frames.AddRange(frames);
            _batches.Add(frames.Length);
        }
    }

    public void OnLinkLost(string reason)
    {
        lock (_gate)
        {
            _lost.Add(reason);
        }
    }
}

/// <summary>Records what is logged, so a test can tell "once" from "every time".</summary>
internal sealed class RecordingLogger<T> : ILogger<T>
{
    private readonly Lock _gate = new();
    private readonly List<(LogLevel Level, string Message)> _entries = [];

    public IReadOnlyList<(LogLevel Level, string Message)> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    /// <summary>The warnings logged so far.</summary>
    public IReadOnlyList<string> Warnings =>
        [.. Entries.Where(entry => entry.Level == LogLevel.Warning).Select(entry => entry.Message)];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (_gate)
        {
            _entries.Add((logLevel, formatter(state, exception)));
        }
    }
}

/// <summary>Waits for what another thread is about to do.</summary>
internal static class Eventually
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    public static async Task Until(Func<bool> condition, string what)
    {
        var watch = Stopwatch.StartNew();

        while (!condition())
        {
            if (watch.Elapsed > Limit)
            {
                Assert.Fail($"Waited {Limit.TotalSeconds:0} s in vain for {what}.");
            }

            await Task.Delay(10);
        }
    }

    /// <summary>
    /// Gives something that must not happen the time to happen. No proof, but what the link does
    /// on its own takes microseconds here.
    /// </summary>
    public static Task Settle() => Task.Delay(150);
}
