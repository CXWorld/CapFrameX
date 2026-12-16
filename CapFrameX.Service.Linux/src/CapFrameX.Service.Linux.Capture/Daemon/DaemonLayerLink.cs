using System.Net.Sockets;
using System.Runtime.InteropServices;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Capture.FrameSource;
using CapFrameX.Service.Linux.Capture.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Linux.Capture.Daemon;

/// <summary>
/// The layer link of phase L1: a client of the existing <c>capframex-daemon</c>, which the old
/// Vulkan layer <c>VK_LAYER_capframex_capture</c> sends its frames to.
/// </summary>
/// <remarks>
/// <para>
/// <b>Phase L3 replaces this class and nothing else.</b> There the service is the socket server the
/// layers connect to, with a new transport, and the daemon is deleted (Linux plan 3.1);
/// <see cref="LayerFrameSource"/> and everything above <see cref="ILayerLink"/> stay.
/// </para>
/// <para>
/// How the daemon is spoken to, as its sources say (<c>common.h</c>, <c>ipc.c</c>, <c>main.c</c>):
/// </para>
/// <list type="bullet">
/// <item>One <i>control</i> connection asks for the status once
/// (<see cref="LayerMessageType.StatusRequest"/>) and is answered with one
/// <see cref="LayerMessageType.GameStarted"/> per process the daemon knows. From then on the daemon
/// broadcasts <c>GameStarted</c>, <c>GameUpdated</c> and <c>GameStopped</c> to every client that is
/// not a layer.</item>
/// <item>The daemon keeps one frame subscription per connection - a second
/// <see cref="LayerMessageType.StartCapture"/> replaces the first - so every requested process gets
/// a <i>frame</i> connection of its own, which sends <c>StartCapture</c> with the process id and
/// then only reads. Closing it ends the subscription.</item>
/// <item>The daemon announces a process twice, from two origins with different knowledge: its
/// process monitor (executable path, the executable's file name) and the layer's hello (the
/// process' <c>comm</c> name, the present timing flag, no path). Only a process a layer announced
/// can deliver frames, so only such a process is passed on, with what the monitor added.</item>
/// <item>A layer that disconnects is not reported; <c>GameStopped</c> exists only for the
/// processes of the monitor. <see cref="LayerFrameSource"/> finds the other exits itself.</item>
/// <item>The daemon serves at most 16 connections, layers included, and closes any further one
/// right after accepting it. A frame connection that ends is opened again after
/// <see cref="FrameRetryDelay"/> while its process is still requested.</item>
/// <item>The daemon takes whatever one <c>recv</c> returns as one message
/// (<c>handle_client_message</c>). So this client writes one message per connection and never two
/// in a row - and a layer whose frames arrive faster than the daemon reads them loses all but the
/// first of each read. Nothing here can repair that; <see cref="MissedFrames"/> counts what the
/// frame numbers say is missing.</item>
/// </list>
/// <para>
/// Nothing the daemon sends is trusted beyond its header: payload lengths are checked against the
/// message type, a frame of another process than the connection asked for is dropped, and a length
/// beyond <see cref="LayerProtocolReader.MaxPayloadSize"/> ends the connection, because the stream
/// cannot be read on after it.
/// </para>
/// </remarks>
public sealed class DaemonLayerLink : ILayerLink
{
    /// <summary>How long a connect may take before the daemon counts as not answering.</summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(3);

    /// <summary>How long a frame connection that ended waits before it is opened again.</summary>
    public static readonly TimeSpan FrameRetryDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long a failed connect keeps <see cref="Availability"/> unavailable. Longer than the
    /// pause between two attempts of a watched frame source, so the answer does not flicker.
    /// </summary>
    public static readonly TimeSpan FailureMemory = TimeSpan.FromSeconds(5);

    private const int ReadBufferSize = 64 * 1024;

    // The daemon reads 4096 bytes at once, 60 frame messages: it cannot drop more in a row. A
    // larger jump of the frame number is another swap chain or a new one, not a loss.
    private const ulong LongestLossInARow = 59;

    private static readonly TimeSpan ConnectLogInterval = TimeSpan.FromMinutes(1);

    private readonly IDaemonEndpoint _endpoint;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();

    private Session? _session;
    private Failure? _failure;
    private long _missedFrames;
    private long? _connectLogged;

    /// <summary>Creates the link to the daemon behind a Unix domain socket; nothing connects yet.</summary>
    /// <param name="socketPath">
    /// Path of the daemon's socket. The daemon and the layer use
    /// <c>$HOME/.config/capframex/capframex.sock</c>.
    /// </param>
    /// <param name="time">The clock of timeouts and delays; the system clock by default.</param>
    /// <param name="logger">Receives the link's log lines.</param>
    public DaemonLayerLink(string socketPath, TimeProvider? time = null, ILogger<DaemonLayerLink>? logger = null)
        : this(new UnixSocketDaemonEndpoint(socketPath), time, logger)
    {
    }

    /// <summary>Creates the link to the daemon behind an endpoint; nothing connects yet.</summary>
    /// <param name="endpoint">Where the daemon listens.</param>
    /// <param name="time">The clock of timeouts and delays; the system clock by default.</param>
    /// <param name="logger">Receives the link's log lines.</param>
    public DaemonLayerLink(IDaemonEndpoint endpoint, TimeProvider? time = null, ILogger<DaemonLayerLink>? logger = null)
    {
        _endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<DaemonLayerLink>.Instance;
    }

    /// <summary>
    /// Whether the daemon can be reached: its socket exists, and the last connect, if one failed
    /// within <see cref="FailureMemory"/>, did not. One <c>stat</c> call, none while connected.
    /// </summary>
    public PlatformAvailability Availability
    {
        get
        {
            Failure? failure;

            lock (_gate)
            {
                if (_session is { Connected: true })
                {
                    return PlatformAvailability.Available;
                }

                failure = _failure;
            }

            var probe = _endpoint.Probe();

            if (!probe.IsAvailable)
            {
                return probe;
            }

            return failure is not null && _time.GetElapsedTime(failure.Timestamp) < FailureMemory
                ? failure.Verdict
                : probe;
        }
    }

    /// <summary>Empty: the daemon's protocol carries no version of the daemon or the layer.</summary>
    public string Version => string.Empty;

    /// <summary>
    /// Frames the daemon did not pass on, as far as the layer's frame numbers show it: the sum of
    /// the gaps of up to 59 between two frames of one connection. An estimate for diagnostics - the
    /// numbers count per swap chain, so a process with two of them can show gaps without a loss.
    /// </summary>
    public long MissedFrames => Interlocked.Read(ref _missedFrames);

    /// <inheritdoc />
    public void Start(ILayerLinkListener listener)
    {
        ArgumentNullException.ThrowIfNull(listener);

        Session session;

        lock (_gate)
        {
            if (_session is not null)
            {
                return;
            }

            session = new Session(listener);
            _session = session;
        }

        // On the thread pool, so that not even a connect that completes at once runs on the caller.
        _ = Task.Run(() => RunControlAsync(session));
    }

    /// <inheritdoc />
    public void Stop() => Detach(null)?.Cancel();

    /// <inheritdoc />
    public void RequestFrames(int processId)
    {
        Session session;
        Feed feed;

        lock (_gate)
        {
            if (_session is not { } current || current.Feeds.ContainsKey(processId))
            {
                return;
            }

            session = current;
            feed = new Feed(processId);
            session.Feeds.Add(processId, feed);
        }

        _ = Task.Run(() => RunFeedAsync(session, feed));
    }

    /// <inheritdoc />
    public void ReleaseFrames(int processId)
    {
        Feed? feed;

        lock (_gate)
        {
            if (_session is not { } session)
            {
                return;
            }

            session.Processes.Remove(processId);
            session.Feeds.Remove(processId, out feed);
        }

        feed?.Cancel();
    }

    private async Task RunControlAsync(Session session)
    {
        string? loss;

        try
        {
            var probe = _endpoint.Probe();

            loss = probe.IsAvailable
                ? await ControlAsync(session)
                : probe.Reason ?? "The CapFrameX capture daemon cannot be reached.";
        }
        catch (OperationCanceledException) when (session.Token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(exception, "Vulkan layer: the connection to the capture daemon failed unexpectedly.");
            loss = $"The connection to the CapFrameX capture daemon failed ({exception.Message}).";
        }

        if (loss is null || Detach(session) is null)
        {
            return;
        }

        session.Cancel();
        _logger.LogDebug("Vulkan layer: the link to the capture daemon at {Endpoint} ended - {Reason}", _endpoint.Name, loss);
        session.Listener.OnLinkLost(loss);
    }

    /// <summary>Runs the control connection until it ends.</summary>
    /// <returns>Why it ended, phrased for a user; <c>null</c> when the link was stopped meanwhile.</returns>
    private async Task<string?> ControlAsync(Session session)
    {
        Stream stream;

        try
        {
            stream = await ConnectAsync(session.Token);
        }
        catch (TimeoutException)
        {
            return Remember(
                $"The CapFrameX capture daemon did not accept a connection on {_endpoint.Name} within "
                + $"{ConnectTimeout.TotalSeconds:0} s. Restart capframex-daemon.");
        }
        catch (Exception exception) when (exception is SocketException or IOException)
        {
            return Remember(
                $"The CapFrameX capture daemon does not answer on {_endpoint.Name} ({exception.Message}). "
                + "The socket may be left over from a daemon that was stopped; start capframex-daemon again.");
        }

        await using (stream)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_session, session))
                {
                    return null;
                }

                session.Connected = true;
                _failure = null;
            }

            LogConnected();

            try
            {
                await stream.WriteAsync(LayerMessageWriter.StatusRequest(Now()), session.Token);
                await ReadAsync(stream, reader => DrainControl(session, reader), session.Token);

                return "The CapFrameX capture daemon closed the connection. It was stopped, or it is at its limit of 16 clients.";
            }
            catch (InvalidDataException exception)
            {
                return $"The CapFrameX capture daemon sent data this service cannot read ({exception.Message}); the connection was dropped.";
            }
            catch (Exception exception) when (exception is IOException or SocketException)
            {
                return $"The connection to the CapFrameX capture daemon broke ({exception.Message}).";
            }
        }
    }

    /// <summary>Keeps the frame connection of one process open until its frames are released.</summary>
    private async Task RunFeedAsync(Session session, Feed feed)
    {
        var batch = new List<FrameSample>(256);
        var token = feed.Token;

        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await using var stream = await ConnectAsync(token);

                    // What was presented while no connection was open is not a loss of the daemon's.
                    feed.LastFrameNumber = null;
                    await stream.WriteAsync(LayerMessageWriter.StartCapture(feed.ProcessId, Now()), token);
                    await ReadAsync(stream, reader => DrainFrames(session, feed, reader, batch), token);

                    _logger.LogDebug(
                        "Vulkan layer: the capture daemon closed the frame connection of PID {ProcessId}; trying again.",
                        feed.ProcessId);
                }
                catch (Exception exception) when (exception is IOException or SocketException or InvalidDataException or TimeoutException)
                {
                    _logger.LogDebug(
                        exception,
                        "Vulkan layer: the frame connection of PID {ProcessId} failed; trying again.",
                        feed.ProcessId);
                }

                batch.Clear();
                await Task.Delay(FrameRetryDelay, _time, token);
            }
        }
        catch (OperationCanceledException)
        {
            // Released, stopped or lost.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(exception, "Vulkan layer: the frame connection of PID {ProcessId} failed unexpectedly.", feed.ProcessId);
        }
    }

    /// <summary>
    /// Connects, and gives up after <see cref="ConnectTimeout"/> whether or not the endpoint honours
    /// the cancellation: a connect to a socket whose backlog is full does not return on its own.
    /// </summary>
    private async Task<Stream> ConnectAsync(CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(ConnectTimeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

        var connect = _endpoint.ConnectAsync(linked.Token).AsTask();

        try
        {
            return await connect.WaitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            // Whatever the abandoned connect still produces is closed, not leaked.
            _ = connect.ContinueWith(
                static finished =>
                {
                    if (finished.IsCompletedSuccessfully)
                    {
                        finished.Result.Dispose();
                    }
                    else
                    {
                        _ = finished.Exception;
                    }
                },
                TaskScheduler.Default);

            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            throw new TimeoutException($"No connection to {_endpoint.Name} within {ConnectTimeout.TotalSeconds:0} s.");
        }
    }

    /// <summary>Reads until the other side closes the connection.</summary>
    private static async Task ReadAsync(Stream stream, Action<LayerProtocolReader> drain, CancellationToken cancellationToken)
    {
        var reader = new LayerProtocolReader(ReadBufferSize);
        var buffer = new byte[ReadBufferSize];

        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);

            if (read == 0)
            {
                return;
            }

            reader.Append(buffer.AsSpan(0, read));
            drain(reader);
        }
    }

    /// <summary>Handles the process messages of the control connection.</summary>
    private void DrainControl(Session session, LayerProtocolReader reader)
    {
        while (reader.TryReadMessage(out var header, out var payload))
        {
            switch (header.Type)
            {
                case LayerMessageType.GameStarted:
                case LayerMessageType.GameUpdated:
                    if (LayerGameInfo.TryRead(payload.Span, out var info) && info.ProcessId > 0)
                    {
                        Announce(session, header.Type, info);
                    }
                    else
                    {
                        ReportMalformed(session, header);
                    }

                    break;

                case LayerMessageType.GameStopped:
                    if (LayerGameInfo.TryReadProcessId(payload.Span, out var processId) && processId > 0)
                    {
                        lock (_gate)
                        {
                            session.Processes.Remove(processId);
                        }

                        session.Listener.OnProcessExited(processId);
                    }
                    else
                    {
                        ReportMalformed(session, header);
                    }

                    break;

                default:
                    // Pong, the ignore list and whatever else the daemon tells its clients.
                    break;
            }
        }
    }

    /// <summary>
    /// Merges the daemon's two descriptions of a process and passes it on once a layer announced it.
    /// </summary>
    private void Announce(Session session, LayerMessageType type, in LayerGameInfo info)
    {
        LayerProcess announcement;

        lock (_gate)
        {
            if (!ReferenceEquals(_session, session))
            {
                return;
            }

            if (!session.Processes.TryGetValue(info.ProcessId, out var known))
            {
                known = new Known();
                session.Processes.Add(info.ProcessId, known);
            }

            // The daemon fills the path only for a process its monitor found (add_tracked_game in
            // main.c); what a layer's hello or swap chain caused never has one.
            if (type == LayerMessageType.GameUpdated || info.ExecutablePath.Length == 0)
            {
                known.HasLayer = true;
                known.PresentTiming = info.PresentTimingSupported;

                if (info.Name.Length > 0)
                {
                    known.LayerName = info.Name;
                }
            }
            else
            {
                known.Path = info.ExecutablePath;

                if (info.Name.Length > 0)
                {
                    known.MonitorName = info.Name;
                }
            }

            if (!known.HasLayer)
            {
                return;
            }

            // The monitor's name is the executable's whole file name; the layer's is the kernel's
            // comm, cut at 15 characters. For Wine both are the comm.
            announcement = new LayerProcess(info.ProcessId, known.MonitorName ?? known.LayerName ?? "Unknown")
            {
                ExecutablePath = known.Path,
                Metrics = LayerFrameMapper.MetricsFor(known.PresentTiming),
            };
        }

        session.Listener.OnProcessAppeared(announcement);
    }

    /// <summary>Handles the frames of one frame connection.</summary>
    private void DrainFrames(Session session, Feed feed, LayerProtocolReader reader, List<FrameSample> batch)
    {
        try
        {
            while (reader.TryReadMessage(out var header, out var payload))
            {
                // The daemon's broadcasts reach every connection; the control connection handles them.
                if (header.Type != LayerMessageType.FrametimeData)
                {
                    continue;
                }

                var frames = payload.Span;
                var offset = 0;

                for (; offset + LayerFrameData.Size <= frames.Length; offset += LayerFrameData.Size)
                {
                    LayerFrameData.TryRead(frames.Slice(offset, LayerFrameData.Size), out var frame);

                    // The daemon routes by process id, so another one here is not a frame of this
                    // connection; a frame time that is no number would poison every statistic.
                    if (frame.ProcessId != feed.ProcessId || !float.IsFinite(frame.FrametimeMs) || frame.FrametimeMs < 0)
                    {
                        ReportRejected(feed, header);

                        continue;
                    }

                    CountMissed(feed, frame.FrameNumber);
                    batch.Add(LayerFrameMapper.Map(frame));
                }

                if (offset != frames.Length)
                {
                    ReportRejected(feed, header);
                }
            }
        }
        finally
        {
            // Also when the reader gave up on what follows: the frames before it were in order.
            if (batch.Count > 0)
            {
                session.Listener.OnFrames(CollectionsMarshal.AsSpan(batch));
                batch.Clear();
            }
        }
    }

    /// <summary>Counts the frames between this one and the one before it that never arrived.</summary>
    private void CountMissed(Feed feed, ulong frameNumber)
    {
        var previous = feed.LastFrameNumber;

        feed.LastFrameNumber = frameNumber;

        if (previous is not { } last || frameNumber <= last + 1 || frameNumber - last - 1 > LongestLossInARow)
        {
            return;
        }

        Interlocked.Add(ref _missedFrames, (long)(frameNumber - last - 1));

        if (feed.ReportedMissed)
        {
            return;
        }

        feed.ReportedMissed = true;
        _logger.LogWarning(
            "Vulkan layer: frames {First} to {Last} of PID {ProcessId} did not arrive. The capture daemon drops frames that reach it faster than it reads them; captures of this process can miss frames. Further gaps are only counted.",
            last + 1,
            frameNumber - 1,
            feed.ProcessId);
    }

    /// <summary>
    /// Says that the daemon answered, at most once per minute: a daemon at its client limit accepts
    /// and closes with every attempt.
    /// </summary>
    private void LogConnected()
    {
        var now = _time.GetTimestamp();
        var announce = false;

        lock (_gate)
        {
            if (_connectLogged is not { } logged || _time.GetElapsedTime(logged, now) >= ConnectLogInterval)
            {
                _connectLogged = now;
                announce = true;
            }
        }

        _logger.Log(
            announce ? LogLevel.Information : LogLevel.Debug,
            "Vulkan layer: connected to the capture daemon at {Endpoint}.",
            _endpoint.Name);
    }

    private void ReportMalformed(Session session, LayerMessageHeader header)
    {
        if (session.ReportedMalformed)
        {
            return;
        }

        session.ReportedMalformed = true;
        _logger.LogWarning(
            "Vulkan layer: ignored a {Type} message of {Size} bytes from the capture daemon, which is not what the protocol defines. Further ones are not logged.",
            header.Type,
            header.PayloadSize);
    }

    private void ReportRejected(Feed feed, LayerMessageHeader header)
    {
        if (feed.ReportedRejected)
        {
            return;
        }

        feed.ReportedRejected = true;
        _logger.LogWarning(
            "Vulkan layer: ignored frame data for PID {ProcessId} that is malformed or belongs to another process ({Size} bytes). Further ones are not logged.",
            feed.ProcessId,
            header.PayloadSize);
    }

    /// <summary>Remembers a failed connect for <see cref="Availability"/>.</summary>
    private string Remember(string reason)
    {
        lock (_gate)
        {
            _failure = new Failure(PlatformAvailability.Unavailable(reason), _time.GetTimestamp());
        }

        return reason;
    }

    /// <summary>
    /// Takes the session out of service: the one given, or with <c>null</c> whichever is running.
    /// </summary>
    /// <returns>The session, for the caller to cancel; <c>null</c> when it was not running any more.</returns>
    private Session? Detach(Session? expected)
    {
        lock (_gate)
        {
            var session = _session;

            if (session is null || (expected is not null && !ReferenceEquals(session, expected)))
            {
                return null;
            }

            _session = null;
            session.Connected = false;
            session.Closing = [.. session.Feeds.Values];
            session.Feeds.Clear();
            session.Processes.Clear();

            return session;
        }
    }

    /// <summary>The time for a message header, in nanoseconds on the monotonic clock.</summary>
    private ulong Now() => (ulong)(_time.GetTimestamp() * (1_000_000_000d / _time.TimestampFrequency));

    /// <summary>A connect that failed, and when.</summary>
    private sealed record Failure(PlatformAvailability Verdict, long Timestamp);

    /// <summary>What the daemon told of one process, from both of its origins.</summary>
    private sealed class Known
    {
        public string? MonitorName { get; set; }

        public string? LayerName { get; set; }

        public string? Path { get; set; }

        public bool HasLayer { get; set; }

        public bool PresentTiming { get; set; }
    }

    /// <summary>The frame connection of one process.</summary>
    private sealed class Feed(int processId)
    {
        private readonly CancellationTokenSource _cancellation = new();

        public int ProcessId { get; } = processId;

        public CancellationToken Token => _cancellation.Token;

        public ulong? LastFrameNumber { get; set; }

        public bool ReportedRejected { get; set; }

        public bool ReportedMissed { get; set; }

        // Asynchronously: whoever releases a process must not run the reader's continuations.
        public void Cancel() => _ = _cancellation.CancelAsync();
    }

    /// <summary>One start of the link: its control connection and its frame connections.</summary>
    private sealed class Session(ILayerLinkListener listener)
    {
        private readonly CancellationTokenSource _cancellation = new();

        public ILayerLinkListener Listener { get; } = listener;

        public CancellationToken Token => _cancellation.Token;

        public Dictionary<int, Feed> Feeds { get; } = [];

        public Dictionary<int, Known> Processes { get; } = [];

        public Feed[] Closing { get; set; } = [];

        public bool Connected { get; set; }

        public bool ReportedMalformed { get; set; }

        /// <summary>Ends every connection of a session that was taken out of service.</summary>
        public void Cancel()
        {
            _ = _cancellation.CancelAsync();

            foreach (var feed in Closing)
            {
                feed.Cancel();
            }
        }
    }
}
