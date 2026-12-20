using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Capture.FrameSource;
using CapFrameX.Service.Linux.Capture.Hotkeys;
using CapFrameX.Service.Linux.Capture.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Linux.Capture.Daemon;

/// <summary>
/// The layer link of the service: a client of <c>capframex-daemon</c>, which the CapFrameX Vulkan
/// layers inside the games send their frames to.
/// </summary>
/// <remarks>
/// <para>
/// How the daemon is spoken to, as version 2 of its protocol defines it
/// (<c>native/protocol/capframex_protocol.h</c>; <see cref="LayerProtocol"/> holds the client's
/// part of it):
/// </para>
/// <list type="bullet">
/// <item>One connection per start of the link. The client says hello with the protocol version it
/// speaks and waits for the daemon's welcome. A daemon of another version answers too, with its own
/// version and a refusal, and closes the connection: that ends the link with a reason, since no
/// later attempt can go better.</item>
/// <item>After the welcome the daemon describes every process that has the layer connected, again
/// whenever something about one changed - a swap chain above all - and says when the layer of a
/// process disconnected. All of it is passed on to the listener.</item>
/// <item>Frames come for the processes the client subscribed to, any number of them on the one
/// connection. A subscription may precede its process and outlives it, so every request of the
/// frame source becomes a subscription and every release ends it. The daemon tells a layer to send
/// frames only while somebody subscribed, which is why a game nobody asks about pays nothing.</item>
/// <item>The hotkeys go over the same connection, because the daemon passes them to the layers of
/// the processes this client subscribed to. A daemon from before them says so by not naming the
/// feature in its welcome; it is not sent any, and everything else goes on.</item>
/// <item>Whatever the client sends is queued to the one writer of the connection: no member of the
/// link waits for the socket, and two messages cannot interleave. Requests made before the welcome
/// are remembered and sent with it.</item>
/// <item>A layer never waits for the daemon. What it could not send it throws away and counts in
/// its next message (<see cref="DroppedFrames"/>); its frames are numbered per swap chain, so a
/// frame that got lost anywhere on the way shows as a gap (<see cref="MissedFrames"/>).</item>
/// </list>
/// <para>
/// Nothing the daemon sends is trusted beyond its header. A payload whose length does not fit its
/// type is ignored, a frame whose times cannot be right is counted and not passed on
/// (<see cref="ImplausibleFrames"/>), frames of a process nobody asked for are dropped, and a type
/// this client does not know is skipped, because a later protocol may add one. Only a length beyond
/// <see cref="LayerProtocolReader.MaxPayloadSize"/> ends the connection: the stream cannot be read
/// on after it.
/// </para>
/// </remarks>
public sealed class DaemonLayerLink : ILayerLink, ILayerHotkeys
{
    /// <summary>The first <c>CFX_LAYER_VERSION</c> that reads hotkeys; an older layer skips them.</summary>
    public const uint FirstLayerWithHotkeys = 3;

    /// <summary>How long a connect may take before the daemon counts as not answering.</summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How long the daemon may take to answer the hello. A connect succeeds as soon as the kernel
    /// queued it, whether or not anybody ever accepts it: without this limit a daemon that hangs
    /// would leave the link waiting, connected and silent.
    /// </summary>
    public static readonly TimeSpan WelcomeTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How long a failed attempt keeps <see cref="Availability"/> unavailable. Longer than the
    /// pause between two attempts of a watched frame source, so the answer does not flicker.
    /// </summary>
    public static readonly TimeSpan FailureMemory = TimeSpan.FromSeconds(5);

    private const int ReadBufferSize = 64 * 1024;
    private const string UnknownName = "Unknown";

    private static readonly TimeSpan ConnectLogInterval = TimeSpan.FromMinutes(1);

    private readonly IDaemonEndpoint _endpoint;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();

    private Session? _session;
    private Failure? _failure;
    private IReadOnlyList<LayerHotkey> _hotkeys = [];
    private long _droppedFrames;
    private long _missedFrames;
    private long _implausibleFrames;
    private long? _connectLogged;

    /// <summary>Creates the link to the daemon behind a Unix domain socket; nothing connects yet.</summary>
    /// <param name="socketPath">
    /// Path of the daemon's client socket; <see cref="DaemonSocketPath.For"/> builds the one the
    /// daemon and the layers agree on.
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
    /// Whether the daemon can be reached: its socket exists, and the last attempt, if one failed
    /// within <see cref="FailureMemory"/>, did not. One <c>stat</c> call, none once the daemon
    /// welcomed this client.
    /// </summary>
    public PlatformAvailability Availability
    {
        get
        {
            Failure? failure;

            lock (_gate)
            {
                if (_session is { Welcomed: true })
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

    /// <inheritdoc />
    public FrameMetrics Metrics => LayerFrameMapper.EveryFrame;

    /// <summary>
    /// The daemon's build and protocol version as its welcome named them, for example
    /// <c>daemon 2, protocol 2</c>; empty before the welcome and after the link ended.
    /// </summary>
    public string Version
    {
        get
        {
            lock (_gate)
            {
                return _session?.Version ?? string.Empty;
            }
        }
    }

    /// <inheritdoc />
    public event Action<LayerHotkeyPress>? HotkeyPressed;

    /// <inheritdoc />
    public bool? DaemonKnowsHotkeys
    {
        get
        {
            lock (_gate)
            {
                return _session is { Welcomed: true } session ? session.KnowsHotkeys : null;
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<LayerHotkeyProcess> HotkeyProcesses
    {
        get
        {
            lock (_gate)
            {
                return _session is { } session
                    ? [.. session.Processes.Values.Select(known => known.Hotkeys).OfType<LayerHotkeyProcess>()]
                    : [];
            }
        }
    }

    /// <summary>
    /// Frames the layers threw away because the daemon did not read them in time: the sum of what
    /// the frame messages of requested processes reported. For diagnostics; a capture of such a
    /// process misses these frames.
    /// </summary>
    public long DroppedFrames => Interlocked.Read(ref _droppedFrames);

    /// <summary>
    /// Frames that did not arrive, as far as the layers' frame numbers show it: the sum of the gaps
    /// between two consecutive frames of one swap chain of one process that this link received.
    /// What a layer dropped shows here as well as in <see cref="DroppedFrames"/>; a gap beyond that
    /// was lost elsewhere, for instance while a layer had lost the daemon. A number that goes
    /// backwards starts over without counting.
    /// </summary>
    public long MissedFrames => Interlocked.Read(ref _missedFrames);

    /// <summary>
    /// Frames that arrived with times that cannot be right and were not passed on; see
    /// <see cref="LayerFrameMapper.IsPlausible"/>.
    /// </summary>
    public long ImplausibleFrames => Interlocked.Read(ref _implausibleFrames);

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
        _ = Task.Run(() => RunAsync(session));
    }

    /// <inheritdoc />
    public void Stop() => Detach(null)?.Cancel();

    /// <inheritdoc />
    public void RequestFrames(int processId)
    {
        lock (_gate)
        {
            if (_session is not { } session || !session.Requested.Add(processId))
            {
                return;
            }

            // Before the welcome the request is only remembered; the welcome sends it.
            if (session.Welcomed)
            {
                session.Send(LayerMessageWriter.Subscribe(processId, Now()));
            }
        }
    }

    /// <inheritdoc />
    public void ReleaseFrames(int processId)
    {
        lock (_gate)
        {
            if (_session is not { } session)
            {
                return;
            }

            session.Processes.Remove(processId);

            if (session.Requested.Remove(processId) && session.Welcomed)
            {
                session.Send(LayerMessageWriter.Unsubscribe(processId, Now()));
            }
        }
    }

    /// <inheritdoc />
    public void SetHotkeys(IReadOnlyList<LayerHotkey> hotkeys)
    {
        ArgumentNullException.ThrowIfNull(hotkeys);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hotkeys.Count, LayerProtocol.MaxHotkeys);

        lock (_gate)
        {
            _hotkeys = [.. hotkeys];

            // Otherwise the welcome of the next connection sends them.
            if (_session is { Welcomed: true, KnowsHotkeys: true } session)
            {
                session.Send(LayerMessageWriter.Hotkeys(_hotkeys, Now()));
            }
        }
    }

    private async Task RunAsync(Session session)
    {
        string? loss;

        try
        {
            var probe = _endpoint.Probe();

            loss = probe.IsAvailable
                ? await ConverseAsync(session)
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

    /// <summary>Connects, says hello and talks to the daemon until the connection ends.</summary>
    /// <returns>Why it ended, phrased for a user; <c>null</c> when the link was stopped meanwhile.</returns>
    private async Task<string?> ConverseAsync(Session session)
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
                + $"{ConnectTimeout.TotalSeconds:0} s. It may hang; restart it with 'systemctl --user restart capframex-daemon'.");
        }
        catch (Exception exception) when (exception is SocketException or IOException)
        {
            return Remember(
                $"The CapFrameX capture daemon does not answer on {_endpoint.Name} ({exception.Message}). "
                + "The socket may be left over from a daemon that was killed; "
                + "start it again with 'systemctl --user start capframex-daemon'.");
        }

        await using (stream)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_session, session))
                {
                    return null;
                }

                // The first message of the connection: nothing else is queued before the welcome.
                session.Send(LayerMessageWriter.Hello(Now()));
            }

            // Ends the reader and the writer together: the link was stopped, or one of them gave up.
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(session.Token);

            var writing = WriteAsync(session, stream, ending);
            string? loss = null;
            string? writeLoss;

            try
            {
                loss = await ReadAsync(session, stream, ending.Token);
            }
            catch (OperationCanceledException) when (!session.Token.IsCancellationRequested)
            {
                // The writer ended the connection; it says why.
            }
            finally
            {
                // The writer is done before the stream under it is closed.
                await ending.CancelAsync();
                writeLoss = await writing;
            }

            var reason = loss ?? writeLoss ?? "The connection to the CapFrameX capture daemon ended.";

            // Whatever ended it before the daemon took this client is an attempt that failed; a
            // daemon that had answered is worth the next attempt.
            return session.Welcomed ? reason : Remember(reason);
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

    /// <summary>
    /// The one writer of a connection: sends what the session queued, in the order it was queued.
    /// </summary>
    /// <returns>
    /// Why the connection is over when a write failed, phrased for a user; <c>null</c> when the
    /// writer was told to end. Never throws.
    /// </returns>
    private async Task<string?> WriteAsync(Session session, Stream stream, CancellationTokenSource ending)
    {
        try
        {
            await foreach (var message in session.Outgoing.ReadAllAsync(ending.Token))
            {
                await stream.WriteAsync(message, ending.Token);
            }

            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The reader may wait for an answer to what was never sent; it ends with the writer.
            _ = ending.CancelAsync();

            return $"The connection to the CapFrameX capture daemon broke ({exception.Message}).";
        }
    }

    /// <summary>Reads the daemon's messages until the connection ends.</summary>
    /// <returns>Why it ended, phrased for a user.</returns>
    /// <exception cref="OperationCanceledException">The link was stopped, or the writer gave up.</exception>
    private async Task<string> ReadAsync(Session session, Stream stream, CancellationToken ending)
    {
        using var deadline = new CancellationTokenSource(WelcomeTimeout, _time);
        using var untilWelcome = CancellationTokenSource.CreateLinkedTokenSource(ending, deadline.Token);

        var reader = new LayerProtocolReader(ReadBufferSize);
        var buffer = new byte[ReadBufferSize];
        var batch = new List<FrameSample>(LayerProtocol.MaxFramesPerMessage);

        while (true)
        {
            // Only this method sets it, so it cannot change during a read.
            var welcomed = session.Welcomed;
            int read;

            try
            {
                read = await stream.ReadAsync(buffer, welcomed ? ending : untilWelcome.Token);
            }
            catch (OperationCanceledException) when (!welcomed && deadline.IsCancellationRequested && !ending.IsCancellationRequested)
            {
                return $"The CapFrameX capture daemon on {_endpoint.Name} did not answer within {WelcomeTimeout.TotalSeconds:0} s. "
                    + "It may hang, or something else listens on its socket; "
                    + "restart it with 'systemctl --user restart capframex-daemon'.";
            }
            catch (Exception exception) when (exception is IOException or SocketException)
            {
                return $"The connection to the CapFrameX capture daemon broke ({exception.Message}).";
            }

            if (read == 0)
            {
                return welcomed
                    ? "The CapFrameX capture daemon closed the connection: it was stopped or restarted, or it gave up on "
                        + "this service for not reading its frames. If it does not run any more, start it with "
                        + "'systemctl --user start capframex-daemon'."
                    : $"The CapFrameX capture daemon on {_endpoint.Name} closed the connection without an answer. "
                        + "It may be stopping, or have more clients than it serves; if this stays, "
                        + "restart it with 'systemctl --user restart capframex-daemon'.";
            }

            reader.Append(buffer.AsSpan(0, read));

            try
            {
                if (Drain(session, reader, batch) is { } loss)
                {
                    return loss;
                }
            }
            catch (InvalidDataException exception)
            {
                return $"The CapFrameX capture daemon on {_endpoint.Name} sent data this service cannot read, "
                    + $"so the connection was dropped. {exception.Message}";
            }
        }
    }

    /// <summary>Handles every complete message the reader holds.</summary>
    /// <returns>Why the link is over, phrased for a user; <c>null</c> to read on.</returns>
    /// <exception cref="InvalidDataException">A message announced a payload beyond the protocol's limit.</exception>
    private string? Drain(Session session, LayerProtocolReader reader, List<FrameSample> batch)
    {
        while (reader.TryReadMessage(out var header, out var payload))
        {
            if (header.Type == LayerMessageType.ClientWelcome)
            {
                if (Welcome(session, header, payload.Span) is { } loss)
                {
                    return loss;
                }

                continue;
            }

            // Before the daemon took this client, nothing but its answer means anything.
            if (!session.Welcomed)
            {
                continue;
            }

            switch (header.Type)
            {
                case LayerMessageType.Process:
                    Announce(session, header, payload.Span);
                    break;

                case LayerMessageType.ProcessGone:
                    Withdraw(session, header, payload.Span);
                    break;

                case LayerMessageType.Frames:
                    Deliver(session, header, payload.Span, batch);
                    break;

                case LayerMessageType.HotkeyPressed:
                    Press(session, header, payload.Span);
                    break;

                default:
                    // A message of a later protocol. Its header said how long it is, which is all
                    // that skipping it takes.
                    break;
            }
        }

        return null;
    }

    /// <summary>Takes the daemon's answer to the hello, and sends what was requested meanwhile.</summary>
    /// <returns>Why the link is over when the daemon refused; <c>null</c> otherwise.</returns>
    private string? Welcome(Session session, LayerMessageHeader header, ReadOnlySpan<byte> payload)
    {
        if (!LayerWelcome.TryRead(payload, out var welcome))
        {
            ReportMalformed(session, header);

            return null;
        }

        if (session.Welcomed)
        {
            return null;
        }

        if (!welcome.Accepted)
        {
            return $"The CapFrameX capture daemon on {_endpoint.Name} speaks protocol version {welcome.ProtocolVersion}, "
                + $"this service version {LayerProtocol.Version}. The daemon and the service come from the same CapFrameX "
                + "package, so one of them is older than the other - usually because it still runs from before an "
                + "update. Restart the daemon with 'systemctl --user restart capframex-daemon' and restart CapFrameX; "
                + "if the versions still differ, install CapFrameX again.";
        }

        var version = $"daemon {welcome.DaemonVersion}, protocol {welcome.ProtocolVersion}";

        lock (_gate)
        {
            if (!ReferenceEquals(_session, session))
            {
                return null;
            }

            session.Welcomed = true;
            session.KnowsHotkeys = welcome.KnowsHotkeys;
            session.Version = version;
            _failure = null;

            var now = Now();

            if (session.KnowsHotkeys && _hotkeys.Count > 0)
            {
                session.Send(LayerMessageWriter.Hotkeys(_hotkeys, now));
            }

            foreach (var processId in session.Requested)
            {
                session.Send(LayerMessageWriter.Subscribe(processId, now));
            }
        }

        LogConnected(version);

        return null;
    }

    /// <summary>Passes a process on that the daemon described, new or changed.</summary>
    private void Announce(Session session, LayerMessageHeader header, ReadOnlySpan<byte> payload)
    {
        if (!LayerProcessInfo.TryRead(payload, out var info) || info.ProcessId <= 0)
        {
            ReportMalformed(session, header);

            return;
        }

        // Zero is a present mode too: only with a swap chain the field says anything.
        var presentMode = info.SwapchainCount > 0 ? LayerPresentMode.From(info.PresentMode) : null;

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

            known.PresentMode = presentMode;
            known.Hotkeys = HotkeysOf(info);
        }

        session.Listener.OnProcessAppeared(Describe(info, presentMode));
    }

    /// <summary>
    /// What a process' layer says about its keys; <c>null</c> for one without a swap chain, which
    /// shows no window anybody could press a key in.
    /// </summary>
    private static LayerHotkeyProcess? HotkeysOf(LayerProcessInfo info) => info.SwapchainCount == 0
        ? null
        : new LayerHotkeyProcess(
            info.Name.Length > 0 ? info.Name : UnknownName,
            info.LayerVersion < FirstLayerWithHotkeys ? LayerHotkeyState.Outdated
                : (info.Flags & LayerProtocol.ProcessHotkeysRead) != 0 ? LayerHotkeyState.Read
                : (info.Flags & LayerProtocol.ProcessHotkeysFailed) != 0 ? LayerHotkeyState.Failed
                : LayerHotkeyState.Unknown,
            (info.Flags & (LayerProtocol.ProcessX11 | LayerProtocol.ProcessWayland)) != 0);

    /// <summary>Passes a press on.</summary>
    private void Press(Session session, LayerMessageHeader header, ReadOnlySpan<byte> payload)
    {
        if (!LayerHotkeyPress.TryRead(payload, out var press))
        {
            ReportMalformed(session, header);

            return;
        }

        lock (_gate)
        {
            if (!ReferenceEquals(_session, session))
            {
                return;
            }
        }

        HotkeyPressed?.Invoke(press);
    }

    /// <summary>Passes on that the layer of a process disconnected.</summary>
    private void Withdraw(Session session, LayerMessageHeader header, ReadOnlySpan<byte> payload)
    {
        if (!LayerProcessRef.TryRead(payload, out var process) || process.ProcessId <= 0)
        {
            ReportMalformed(session, header);

            return;
        }

        lock (_gate)
        {
            if (!ReferenceEquals(_session, session))
            {
                return;
            }

            // The request stays until the frame source releases it; a process id may come back.
            session.Processes.Remove(process.ProcessId);
        }

        session.Listener.OnProcessExited(process.ProcessId);
    }

    /// <summary>Counts, checks and passes on the frames of one frame message.</summary>
    private void Deliver(Session session, LayerMessageHeader header, ReadOnlySpan<byte> payload, List<FrameSample> batch)
    {
        if (!LayerFramesHeader.TryRead(payload, out var frames))
        {
            ReportMalformed(session, header);

            return;
        }

        Known? known = null;

        lock (_gate)
        {
            if (!ReferenceEquals(_session, session))
            {
                return;
            }

            // What this object holds beyond here is the reader's alone; a release only takes it
            // out of the session.
            if (session.Requested.Contains(frames.ProcessId) && !session.Processes.TryGetValue(frames.ProcessId, out known))
            {
                known = new Known();
                session.Processes.Add(frames.ProcessId, known);
            }
        }

        if (known is null)
        {
            ReportUnrequested(session, frames.ProcessId);

            return;
        }

        known.Dropped = Sum(known.Dropped, frames.Dropped);
        Add(ref _droppedFrames, frames.Dropped);

        for (var index = 0; index < frames.Count; index++)
        {
            LayerFrame.TryRead(LayerFramesHeader.Frame(payload, index), out var frame);
            CountMissed(known, frame);

            ulong previousDisplayed = 0;

            if (frame.DisplayedNs != 0)
            {
                // Per swap chain: each has a display of its own to change.
                ref var displayed = ref CollectionsMarshal.GetValueRefOrAddDefault(known.Displayed, frame.SwapchainId, out _);

                previousDisplayed = displayed;
                displayed = frame.DisplayedNs;
            }

            if (LayerFrameMapper.TryMap(frames.ProcessId, frame, known.PresentMode, previousDisplayed, out var sample))
            {
                batch.Add(sample);
            }
            else
            {
                ReportImplausible(known, frames.ProcessId, frame);
            }
        }

        ReportLoss(known, frames.ProcessId);

        if (batch.Count > 0)
        {
            session.Listener.OnFrames(CollectionsMarshal.AsSpan(batch));
            batch.Clear();
        }
    }

    /// <summary>
    /// Counts the frames between this one and the one before it of its swap chain that never arrived.
    /// </summary>
    private void CountMissed(Known known, in LayerFrame frame)
    {
        ref var last = ref CollectionsMarshal.GetValueRefOrAddDefault(known.FrameNumbers, frame.SwapchainId, out var seen);

        // A number that does not go on is a swap chain that counts anew, not a loss.
        if (seen && frame.FrameNumber > last && frame.FrameNumber - last > 1)
        {
            var missed = frame.FrameNumber - last - 1;

            known.Missed = Sum(known.Missed, missed);
            Add(ref _missedFrames, missed);
        }

        last = frame.FrameNumber;
    }

    /// <summary>What the listener is told of a process: the daemon's description, as far as it knows one.</summary>
    private static LayerProcess Describe(LayerProcessInfo info, LayerPresentMode? presentMode) =>
        new(info.ProcessId, info.Name.Length > 0 ? info.Name : info.ApplicationName.Length > 0 ? info.ApplicationName : UnknownName)
        {
            // Under Wine the executable is Wine's loader, the same file for every game; only the
            // program it runs says which one this is, when the daemon found it.
            ExecutablePath = info.ProgramPath.Length > 0
                ? info.ProgramPath
                : info.IsWine || info.ExecutablePath.Length == 0 ? null : info.ExecutablePath,
            Metrics = LayerFrameMapper.Metrics,
            IsWine = info.IsWine,
            Engine = info.EngineName,
            ApplicationName = info.ApplicationName,
            Launcher = info.Launcher,
            GpuName = info.GpuName,
            GpuDriver = VulkanDrivers.Describe(info.VendorId, info.DriverVersion, info.GpuName),
            Width = (int)Math.Min(info.Width, int.MaxValue),
            Height = (int)Math.Min(info.Height, int.MaxValue),
            PresentMode = presentMode?.Name,
        };

    /// <summary>
    /// Says that the daemon took this client, at most once per minute: a frame source that is
    /// watched comes back every second while the daemon lets go of it again and again.
    /// </summary>
    private void LogConnected(string version)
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
            "Vulkan layer: connected to the capture daemon at {Endpoint} ({Version}).",
            _endpoint.Name,
            version);
    }

    private void ReportMalformed(Session session, LayerMessageHeader header)
    {
        if (session.ReportedMalformed)
        {
            return;
        }

        session.ReportedMalformed = true;
        _logger.LogWarning(
            "Vulkan layer: ignored a {Type} message of {Size} bytes from the capture daemon, which is not what protocol {Version} defines. Further ones are not logged.",
            header.Type,
            header.PayloadSize,
            LayerProtocol.Version);
    }

    private void ReportUnrequested(Session session, int processId)
    {
        if (session.ReportedUnrequested)
        {
            return;
        }

        session.ReportedUnrequested = true;
        _logger.LogWarning(
            "Vulkan layer: ignored frames of PID {ProcessId}, which this service did not ask the capture daemon for. Further ones are not logged.",
            processId);
    }

    private void ReportLoss(Known known, int processId)
    {
        if (known.ReportedLoss || (known.Dropped == 0 && known.Missed == 0))
        {
            return;
        }

        known.ReportedLoss = true;
        _logger.LogWarning(
            "Vulkan layer: frames of PID {ProcessId} got lost on their way. Its layer threw {Dropped} away because the capture daemon did not read them in time, and the frame numbers show {Missed} missing. Captures of this process can miss frames; further losses are only counted.",
            processId,
            known.Dropped,
            known.Missed);
    }

    private void ReportImplausible(Known known, int processId, in LayerFrame frame)
    {
        Add(ref _implausibleFrames, 1);

        if (known.ReportedImplausible)
        {
            return;
        }

        known.ReportedImplausible = true;
        _logger.LogWarning(
            "Vulkan layer: ignored frame {FrameNumber} of swap chain {SwapChain} of PID {ProcessId}, whose times cannot be right: the previous present from {PreviousStart} to {PreviousEnd} ns, this one from {PresentStart} to {PresentEnd} ns. Further ones are only counted.",
            frame.FrameNumber,
            frame.SwapchainId,
            processId,
            frame.PreviousStartNs,
            frame.PreviousEndNs,
            frame.PresentStartNs,
            frame.PresentEndNs);
    }

    /// <summary>
    /// Remembers an attempt that failed for <see cref="Availability"/>: a connect that did not
    /// succeed, or a connection that ended before the daemon took this client.
    /// </summary>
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
            session.Requested.Clear();
            session.Processes.Clear();
            session.Close();

            return session;
        }
    }

    /// <summary>The time for a message header, in nanoseconds on the monotonic clock.</summary>
    private ulong Now() => (ulong)(_time.GetTimestamp() * (1_000_000_000d / _time.TimestampFrequency));

    /// <summary>A count that stops at its largest value: what a peer sends decides how fast it grows.</summary>
    private static long Sum(long total, ulong more) =>
        more > (ulong)(long.MaxValue - total) ? long.MaxValue : total + (long)more;

    private static void Add(ref long counter, ulong more)
    {
        long seen;

        do
        {
            seen = Interlocked.Read(ref counter);
        }
        while (Interlocked.CompareExchange(ref counter, Sum(seen, more), seen) != seen);
    }

    /// <summary>An attempt that failed, and when.</summary>
    private sealed record Failure(PlatformAvailability Verdict, long Timestamp);

    /// <summary>
    /// What the link keeps of one process. The session's dictionary is guarded by the link's lock;
    /// the object itself belongs to the reader, which alone reads and writes its members.
    /// </summary>
    private sealed class Known
    {
        /// <summary>The present mode of its newest swap chain; <c>null</c> without one.</summary>
        public LayerPresentMode? PresentMode { get; set; }

        /// <summary>What its layer says about its keys. Unlike the rest, read and written under the link's lock.</summary>
        public LayerHotkeyProcess? Hotkeys { get; set; }

        /// <summary>The number of the latest frame of each of its swap chains.</summary>
        public Dictionary<uint, ulong> FrameNumbers { get; } = [];

        /// <summary>When the latest frame of each swap chain that reached the display did so.</summary>
        public Dictionary<uint, ulong> Displayed { get; } = [];

        public long Dropped { get; set; }

        public long Missed { get; set; }

        public bool ReportedLoss { get; set; }

        public bool ReportedImplausible { get; set; }
    }

    /// <summary>One start of the link: its connection, and what was asked of it.</summary>
    private sealed class Session(ILayerLinkListener listener)
    {
        private readonly CancellationTokenSource _cancellation = new();

        // What waits for the writer. Unbounded, so that queueing never waits; its continuations
        // run on the thread pool, never on the thread that queued.
        private readonly Channel<byte[]> _outgoing =
            Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

        public ILayerLinkListener Listener { get; } = listener;

        public CancellationToken Token => _cancellation.Token;

        public ChannelReader<byte[]> Outgoing => _outgoing.Reader;

        /// <summary>The processes whose frames are wanted, whether or not the daemon was told yet.</summary>
        public HashSet<int> Requested { get; } = [];

        public Dictionary<int, Known> Processes { get; } = [];

        /// <summary>Whether the daemon took this client. Set once, by the reader.</summary>
        public bool Welcomed { get; set; }

        /// <summary>Whether that daemon passes hotkeys on. Set with the welcome.</summary>
        public bool KnowsHotkeys { get; set; }

        public string Version { get; set; } = string.Empty;

        public bool ReportedMalformed { get; set; }

        public bool ReportedUnrequested { get; set; }

        /// <summary>Queues a message for the writer. Called under the link's lock, which is what orders them.</summary>
        public void Send(byte[] message) => _outgoing.Writer.TryWrite(message);

        /// <summary>Lets the writer end once it sent what is queued.</summary>
        public void Close() => _outgoing.Writer.TryComplete();

        // Asynchronously: whoever stops the link must not run the reader's continuations.
        public void Cancel() => _ = _cancellation.CancelAsync();
    }
}
