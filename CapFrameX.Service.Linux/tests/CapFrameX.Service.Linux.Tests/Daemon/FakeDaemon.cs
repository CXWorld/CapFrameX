using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Linux.Capture.FrameSource;
using CapFrameX.Service.Linux.Capture.Protocol;

namespace CapFrameX.Service.Linux.Tests.Daemon;

/// <summary>
/// Stands in for <c>capframex-daemon</c> on a real Unix domain socket: it accepts connections,
/// records what a client sends and sends what a test tells it to.
/// </summary>
/// <remarks>
/// It does not imitate the daemon's behaviour - a test plays the daemon by hand, message for
/// message - so nothing here proves how the real daemon answers. Windows 10 and later have Unix
/// domain sockets, which is why these tests run where no Linux is.
/// </remarks>
internal sealed class FakeDaemon : IAsyncDisposable
{
    private readonly Socket _listener;
    private readonly List<FakeDaemonClient> _clients = [];
    private readonly Lock _gate = new();
    private readonly bool _ownsFolder;

    /// <summary>Starts listening on a new socket in a new, short temporary folder.</summary>
    public FakeDaemon()
        : this(Path.Combine(NewFolder(), "d.sock"), ownsFolder: true)
    {
    }

    /// <summary>Starts listening on a given path, as a daemon that was started again does.</summary>
    public FakeDaemon(string socketPath)
        : this(socketPath, ownsFolder: false)
    {
    }

    private FakeDaemon(string socketPath, bool ownsFolder)
    {
        SocketPath = socketPath;
        _ownsFolder = ownsFolder;
        File.Delete(socketPath);

        _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listener.Bind(new UnixDomainSocketEndPoint(socketPath));
        _listener.Listen(16);
        _ = AcceptAsync();
    }

    public string SocketPath { get; }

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

    /// <summary>A folder whose path leaves room for a socket name within the 108 bytes of an address.</summary>
    public static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "cfx-" + Guid.NewGuid().ToString("N")[..8]);

        Directory.CreateDirectory(folder);

        return folder;
    }

    /// <summary>
    /// Waits for the connection that opened with a message of the given type: the control connection
    /// with its status request, or the frame connection of a process with its start request.
    /// </summary>
    /// <param name="opening">Type of the first message.</param>
    /// <param name="processId">For a frame connection, the process it asked for.</param>
    /// <param name="skip">How many matching connections to pass over, to find a later one.</param>
    public async Task<FakeDaemonClient> ClientAsync(LayerMessageType opening, int? processId = null, int skip = 0)
    {
        FakeDaemonClient? found = null;

        await Eventually.Until(
            () =>
            {
                found = Clients
                    .Where(client => client.Received is [var first, ..]
                        && first.Header.Type == opening
                        && (processId is null || (first.Payload.Length == 4 && BinaryPrimitives.ReadInt32LittleEndian(first.Payload) == processId)))
                    .Skip(skip)
                    .FirstOrDefault();

                return found is not null;
            },
            $"a connection that opens with {opening}" + (processId is null ? string.Empty : $" for PID {processId}"));

        return found!;
    }

    /// <summary>The daemon goes away: no more connections, and every open one is closed.</summary>
    public void Stop()
    {
        _listener.Dispose();

        foreach (var client in Clients)
        {
            client.Close();
        }

        // A daemon that ends in order removes its socket (ipc_cleanup); .NET only does it on Windows.
        File.Delete(SocketPath);
    }

    public ValueTask DisposeAsync()
    {
        Stop();

        if (_ownsFolder)
        {
            Directory.Delete(Path.GetDirectoryName(SocketPath)!, recursive: true);
        }

        return ValueTask.CompletedTask;
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = new FakeDaemonClient(await _listener.AcceptAsync());

                lock (_gate)
                {
                    _clients.Add(client);
                }
            }
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException or OperationCanceledException)
        {
            // Stopped.
        }
    }
}

/// <summary>One connection a client opened to the fake daemon.</summary>
internal sealed class FakeDaemonClient
{
    private readonly Socket _socket;
    private readonly List<(LayerMessageHeader Header, byte[] Payload)> _received = [];
    private readonly Lock _gate = new();
    private volatile bool _closedByPeer;

    public FakeDaemonClient(Socket socket)
    {
        _socket = socket;
        _ = ReadAsync();
    }

    /// <summary>The complete messages the client sent, in order.</summary>
    public IReadOnlyList<(LayerMessageHeader Header, byte[] Payload)> Received
    {
        get
        {
            lock (_gate)
            {
                return [.. _received];
            }
        }
    }

    /// <summary>Whether the client closed the connection.</summary>
    public bool ClosedByPeer => _closedByPeer;

    /// <summary>Sends the given bytes in one write, whatever they hold.</summary>
    public async Task SendAsync(params byte[][] parts)
    {
        var bytes = parts.SelectMany(part => part).ToArray();
        var sent = 0;

        while (sent < bytes.Length)
        {
            sent += await _socket.SendAsync(bytes.AsMemory(sent));
        }
    }

    /// <summary>
    /// Closes the connection from the daemon's side, in order: the client reads the end of the
    /// stream. Disposing alone, with the read below still pending, resets it instead.
    /// </summary>
    public void Close()
    {
        try
        {
            _socket.Shutdown(SocketShutdown.Both);
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
        {
            // Closed already.
        }

        _socket.Dispose();
    }

    /// <summary>
    /// Drops the connection without the orderly end, as a daemon that is killed does. Whether the
    /// client then reads an error or the end of the stream is the system's choice.
    /// </summary>
    public void Abort() => _socket.Dispose();

    private async Task ReadAsync()
    {
        var pending = new List<byte>();
        var buffer = new byte[8192];

        try
        {
            while (true)
            {
                var read = await _socket.ReceiveAsync(buffer);

                if (read == 0)
                {
                    break;
                }

                pending.AddRange(buffer.AsSpan(0, read));

                while (pending.Count >= LayerMessageHeader.Size)
                {
                    var bytes = pending.ToArray();

                    LayerMessageHeader.TryRead(bytes, out var header);

                    var total = LayerMessageHeader.Size + (int)header.PayloadSize;

                    if (bytes.Length < total)
                    {
                        break;
                    }

                    lock (_gate)
                    {
                        _received.Add((header, bytes[LayerMessageHeader.Size..total]));
                    }

                    pending.RemoveRange(0, total);
                }
            }
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException or OperationCanceledException)
        {
            // Closed from one side or the other.
        }

        _closedByPeer = true;
    }
}

/// <summary>
/// The daemon's messages, encoded by hand from <c>common.h</c> and not with the code under test.
/// </summary>
internal static class DaemonWire
{
    public const int GameSize = 4880;

    public static byte[] Message(LayerMessageType type, ReadOnlySpan<byte> payload, ulong timestampNs = 42)
    {
        var buffer = new byte[16 + payload.Length];

        BinaryPrimitives.WriteUInt32LittleEndian(buffer, (uint)type);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), (uint)payload.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(8), timestampNs);
        payload.CopyTo(buffer.AsSpan(16));

        return buffer;
    }

    /// <summary>A header that announces a payload which does not follow.</summary>
    public static byte[] Header(LayerMessageType type, uint payloadSize)
    {
        var buffer = new byte[16];

        BinaryPrimitives.WriteUInt32LittleEndian(buffer, (uint)type);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), payloadSize);

        return buffer;
    }

    /// <summary>
    /// <c>GameDetectedPayload</c> as the daemon's process monitor fills it: a path, nothing of a layer.
    /// </summary>
    public static byte[] MonitorGame(LayerMessageType type, int processId, string name, string executablePath) =>
        Message(type, Game(processId, name, executablePath));

    /// <summary>
    /// <c>GameDetectedPayload</c> as a layer's hello or swap chain causes it: no path, the layer's values.
    /// </summary>
    public static byte[] LayerGame(
        LayerMessageType type, int processId, string name, string gpu = "", uint width = 0, uint height = 0, bool presentTiming = false) =>
        Message(type, Game(processId, name, gpu: gpu, width: width, height: height, presentTiming: presentTiming));

    public static byte[] Game(
        int processId,
        string name,
        string executablePath = "",
        string launcher = "",
        string gpu = "",
        uint width = 0,
        uint height = 0,
        bool presentTiming = false)
    {
        var buffer = new byte[GameSize];

        BinaryPrimitives.WriteInt32LittleEndian(buffer, processId);
        Encoding.UTF8.GetBytes(name).CopyTo(buffer, 4);
        Encoding.UTF8.GetBytes(executablePath).CopyTo(buffer, 260);
        Encoding.UTF8.GetBytes(launcher).CopyTo(buffer, 4356);
        Encoding.UTF8.GetBytes(gpu).CopyTo(buffer, 4612);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4868), width);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4872), height);
        buffer[4876] = presentTiming ? (byte)1 : (byte)0;

        return buffer;
    }

    /// <summary>One <c>MSG_FRAMETIME_DATA</c> with one <c>FrameDataPoint</c>, as the daemon forwards it.</summary>
    public static byte[] FrameMessage(
        int processId,
        ulong frameNumber,
        ulong timestampNs,
        float frametimeMs,
        ulong actualPresentTimeNs = 0,
        float msUntilRenderComplete = 0,
        float msUntilDisplayed = 0,
        float actualFrametimeMs = 0) =>
        Message(
            LayerMessageType.FrametimeData,
            Frame(processId, frameNumber, timestampNs, frametimeMs, actualPresentTimeNs, msUntilRenderComplete, msUntilDisplayed, actualFrametimeMs));

    public static byte[] Frame(
        int processId,
        ulong frameNumber,
        ulong timestampNs,
        float frametimeMs,
        ulong actualPresentTimeNs = 0,
        float msUntilRenderComplete = 0,
        float msUntilDisplayed = 0,
        float actualFrametimeMs = 0)
    {
        var buffer = new byte[52];

        BinaryPrimitives.WriteUInt64LittleEndian(buffer, frameNumber);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(8), timestampNs);
        BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(16), frametimeMs);
        BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(20), frametimeMs > 0 ? 1000f / frametimeMs : 0);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(24), processId);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(28), actualPresentTimeNs);
        BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(36), msUntilRenderComplete);
        BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(40), msUntilDisplayed);
        BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(44), actualFrametimeMs);

        return buffer;
    }
}

/// <summary>Records what a layer link reports.</summary>
internal sealed class RecordingListener : ILayerLinkListener
{
    private readonly Lock _gate = new();
    private readonly List<LayerProcess> _appeared = [];
    private readonly List<int> _exited = [];
    private readonly List<FrameSample> _frames = [];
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
