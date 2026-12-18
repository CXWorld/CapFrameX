using System.Text;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Capture.Daemon;
using CapFrameX.Service.Linux.Capture.Protocol;
using CapFrameX.Service.Linux.Overlay.Protocol;
using CapFrameX.Service.Linux.Overlay.Scenes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Linux.Overlay;

/// <summary>
/// The overlay on Linux: CapFrameX's Vulkan overlay layer inside the game, reached by way of
/// <c>capframex-daemon</c>.
/// </summary>
/// <remarks>
/// <para>
/// The service is the daemon's one publisher (<c>native/protocol/capframex_overlay_protocol.h</c>). It
/// has a connection of its own for that, beside the one the frames come over, and only while a scene
/// is applied: without one the daemon is not even asked.
/// </para>
/// <para>
/// Every call notes what is wanted; one task brings it to the daemon. A connection that breaks is
/// made again once per <see cref="RetryInterval"/>, and the new one is told everything from the start,
/// so a daemon that is restarted or updated shows the overlay again by itself.
/// </para>
/// <para>
/// The pictures of a scene are decoded here and go to the layer as pixels: a design may come from
/// anywhere, and no decoder runs inside the game.
/// </para>
/// </remarks>
public sealed class DaemonOverlayBackend : IOverlayBackend
{
    /// <summary>How long the daemon may take to accept a connection and to answer the hello.</summary>
    public static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(3);

    /// <summary>The pause before a connection is tried again.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long a target may take to show up at the daemon before its game counts as one without the
    /// layer: the layer looks for the daemon once per second.
    /// </summary>
    public static readonly TimeSpan ArrivalTimeout = TimeSpan.FromSeconds(3);

    /// <summary>How long a daemon that cannot show an overlay keeps <see cref="Availability"/> unavailable.</summary>
    public static readonly TimeSpan FailureMemory = TimeSpan.FromSeconds(5);

    private readonly IDaemonEndpoint _endpoint;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();

    // What is wanted. Guarded by the lock; every change sets _wake.
    private OverlayScene? _scene;
    private ulong _sceneRevision;
    private OverlayOptions _options = new();
    private int _target;
    private bool _visible;
    private byte[]? _values;
    private ulong _valuesRevision;
    private TaskCompletionSource _wake = NewSignal();

    // What became of it.
    private readonly Dictionary<int, OverlayProcess> _processes = [];
    private int _lastGone;
    private long _waitingSince;
    private bool _connected;
    private string? _problem;
    private (string Reason, long At)? _refusal;
    private OverlayBackendState _state = OverlayBackendState.Off;

    private CancellationTokenSource? _running;
    private Task _conversation = Task.CompletedTask;
    private bool _disposed;

    /// <summary>Creates the backend; nothing connects before a scene is applied.</summary>
    /// <param name="endpoint">Where the daemon listens.</param>
    /// <param name="time">The clock of timeouts and revisions; the system clock by default.</param>
    /// <param name="logger">Receives the backend's log lines.</param>
    public DaemonOverlayBackend(IDaemonEndpoint endpoint, TimeProvider? time = null, ILogger<DaemonOverlayBackend>? logger = null)
    {
        _endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<DaemonOverlayBackend>.Instance;

        // Revisions begin with the clock: a layer that lives through a restart of the service sees
        // another number for another scene.
        _sceneRevision = _valuesRevision = (ulong)Math.Max(1, _time.GetUtcNow().ToUnixTimeMilliseconds());
    }

    /// <inheritdoc />
    public event Action? StateChanged;

    /// <summary>Whether the daemon is there and, if it was asked lately, has an overlay.</summary>
    public PlatformAvailability Availability
    {
        get
        {
            lock (_gate)
            {
                if (_connected)
                {
                    return PlatformAvailability.Available;
                }

                if (_refusal is { } refusal && _time.GetElapsedTime(refusal.At) < FailureMemory)
                {
                    return PlatformAvailability.Unavailable(refusal.Reason);
                }
            }

            return _endpoint.Probe();
        }
    }

    /// <inheritdoc />
    public OverlayBackendState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <inheritdoc />
    public ValueTask ApplyAsync(string? templateJson, CancellationToken cancellationToken = default)
    {
        ulong revision;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            revision = ++_sceneRevision;
        }

        // Outside the lock: decoding the pictures of a design takes tens of milliseconds.
        var scene = templateJson is null ? null : OverlayScene.Build(templateJson, revision);

        if (scene?.Problem is { } problem)
        {
            _logger.LogWarning("Overlay: {Problem}", problem);
        }

        CancellationTokenSource? ended = null;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (revision < _sceneRevision)
            {
                return ValueTask.CompletedTask; // a later call was faster
            }

            _scene = scene;

            if (scene is null)
            {
                ended = _running;
                _running = null;
                _values = null;
            }
            else if (_running is null)
            {
                _running = new CancellationTokenSource();
                _conversation = RunAsync(_running.Token, _conversation);
            }

            Wake();
        }

        ended?.Cancel();
        Evaluate();

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask SetTargetAsync(int? processId, CancellationToken cancellationToken = default) =>
        Want(() =>
        {
            if (_target != (processId ?? 0))
            {
                _target = processId ?? 0;
                _waitingSince = _time.GetTimestamp();
            }
        });

    /// <inheritdoc />
    public ValueTask SetVisibleAsync(bool visible, CancellationToken cancellationToken = default) =>
        Want(() => _visible = visible);

    /// <inheritdoc />
    public ValueTask SetOptionsAsync(OverlayOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        return Want(() => _options = options);
    }

    /// <inheritdoc />
    public ValueTask PublishValuesAsync(string valuesJson, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(valuesJson);

        var values = Encoding.UTF8.GetBytes(valuesJson);

        if (values.Length > OverlayProtocol.MaxValues)
        {
            _logger.LogWarning("Overlay: {Size} bytes of values are more than the overlay takes; they are left out.", values.Length);

            return ValueTask.CompletedTask;
        }

        return Want(() =>
        {
            _values = values;
            _valuesRevision++;
        });
    }

    /// <summary>Not yet: the renderer is part of the layer and has no way out of it.</summary>
    public ValueTask<byte[]?> RenderPreviewAsync(
        string templateJson,
        int width,
        int height,
        CancellationToken cancellationToken = default) => ValueTask.FromResult<byte[]?>(null);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource? ended;
        Task conversation;

        lock (_gate)
        {
            _disposed = true;
            _scene = null;
            ended = _running;
            _running = null;
            conversation = _conversation;
        }

        if (ended is not null)
        {
            await ended.CancelAsync();
        }

        await conversation;
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Notes a wish and wakes whoever brings it to the daemon.</summary>
    private ValueTask Want(Action change)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return ValueTask.CompletedTask;
            }

            change();
            Wake();
        }

        Evaluate();

        return ValueTask.CompletedTask;
    }

    private void Wake() => _wake.TrySetResult();

    /// <summary>Works the state out again, and tells when it is another one.</summary>
    private void Evaluate()
    {
        lock (_gate)
        {
            var state = Describe();

            if (state == _state)
            {
                return;
            }

            _state = state;
        }

        StateChanged?.Invoke();
    }

    private OverlayBackendState Describe()
    {
        if (_scene is null)
        {
            return OverlayBackendState.Off;
        }

        if (!_connected)
        {
            return new OverlayBackendState(OverlayDelivery.Waiting, Detail: _problem);
        }

        if (_target == 0)
        {
            return new OverlayBackendState(OverlayDelivery.Waiting);
        }

        if (!_processes.TryGetValue(_target, out var process))
        {
            // It ended, or it only just started: the target changes a little later than its layer.
            if (_target == _lastGone || _time.GetElapsedTime(_waitingSince) < ArrivalTimeout)
            {
                return new OverlayBackendState(OverlayDelivery.Waiting);
            }

            return new OverlayBackendState(
                OverlayDelivery.Unreachable,
                Detail: "The game has not loaded the CapFrameX overlay layer. It does when it starts with the layer installed.");
        }

        var delivery = process.State switch
        {
            OverlayReportState.Drawing => OverlayDelivery.Drawing,
            OverlayReportState.Hidden => OverlayDelivery.Hidden,
            OverlayReportState.Rejected => OverlayDelivery.Rejected,
            OverlayReportState.Failed => OverlayDelivery.Failed,
            _ => OverlayDelivery.Waiting,
        };

        // Switched off, and the layer has not said so yet - or never will, being told before it drew.
        if (!_visible && (delivery is OverlayDelivery.Drawing or OverlayDelivery.Waiting))
        {
            delivery = OverlayDelivery.Hidden;
        }
        else if (_visible && delivery is OverlayDelivery.Hidden)
        {
            // Switched on again; the layer says so with its next present.
            delivery = OverlayDelivery.Waiting;
        }

        return new OverlayBackendState(
            delivery,
            Contracts.Overlay.OverlayDeliveryPaths.VulkanLayer,
            process.Detail.Length > 0 ? process.Detail : _scene.Problem,
            process.Width,
            process.Height);
    }

    /// <summary>Keeps a connection to the daemon until the scene is taken back.</summary>
    private async Task RunAsync(CancellationToken cancellationToken, Task previous)
    {
        // Never on the caller, and never beside the conversation before.
        await Task.Yield();
        await previous;

        while (!cancellationToken.IsCancellationRequested)
        {
            string? problem;

            try
            {
                problem = _endpoint.Probe() is { IsAvailable: false } missing
                    ? missing.Reason
                    : await ConverseAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                problem = null;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                problem = $"The connection to the CapFrameX daemon failed: {exception.Message}";
            }

            lock (_gate)
            {
                if (problem is not null && problem != _problem)
                {
                    _logger.LogInformation("Overlay: {Problem}", problem);
                }

                _connected = false;
                _problem = problem;
                _processes.Clear();
            }

            Evaluate();

            try
            {
                await Task.Delay(RetryInterval, _time, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>One connection, from the hello to its end. Returns why it ended, phrased for a user.</summary>
    private async Task<string?> ConverseAsync(CancellationToken cancellationToken)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Stream stream;

        using (var timeout = new CancellationTokenSource(AnswerTimeout, _time))
        using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ending.Token, timeout.Token))
        {
            try
            {
                stream = await _endpoint.ConnectAsync(linked.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return "The CapFrameX daemon does not accept a connection.";
            }
        }

        await using (stream)
        {
            var reader = new OverlayMessageReader(stream);

            await stream.WriteAsync(OverlayMessageWriter.Hello(), ending.Token);

            if (await GreetAsync(reader, ending.Token) is { } refusal)
            {
                lock (_gate)
                {
                    _refusal = (refusal, _time.GetTimestamp());
                }

                return refusal;
            }

            lock (_gate)
            {
                _connected = true;
                _waitingSince = _time.GetTimestamp();
                _problem = null;
                _refusal = null;
            }

            _logger.LogInformation("Overlay: connected to the CapFrameX daemon.");
            Evaluate();

            var reading = ReadAsync(reader, ending.Token);
            var writing = WriteAsync(stream, ending.Token);

            await Task.WhenAny(reading, writing);
            await ending.CancelAsync();

            try
            {
                await Task.WhenAll(reading, writing);
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException)
            {
                // Whichever ended first says why below; the other only followed.
            }

            cancellationToken.ThrowIfCancellationRequested();

            return "The connection to the CapFrameX daemon ended.";
        }
    }

    /// <summary>Waits for the welcome. Returns why there is none.</summary>
    private async Task<string?> GreetAsync(OverlayMessageReader reader, CancellationToken cancellationToken)
    {
        const string TooOld = "The CapFrameX daemon that runs is older than this service and has no overlay. "
            + "Install the current one and restart it with 'systemctl --user restart capframex-daemon'.";

        using var timeout = new CancellationTokenSource(AnswerTimeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

        try
        {
            if (await reader.ReadAsync(linked.Token) is not { } message)
            {
                // It closes a connection that begins with a hello it does not know.
                return TooOld;
            }

            return message.Type != OverlayMessageType.ClientWelcome || message.Payload.Length < OverlayProtocol.ClientWelcome.Size
                ? "The CapFrameX daemon answered with something this service does not understand."
                : OverlayProtocol.ClientWelcome.Accepted.ReadUInt32(message.Payload) != 0 ? null
                : OverlayProtocol.ClientWelcome.OverlayVersion.ReadUInt32(message.Payload) < OverlayProtocol.Version ? TooOld
                : "The CapFrameX daemon that runs is newer than this service; update CapFrameX.";
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return "The CapFrameX daemon does not answer.";
        }
    }

    private async Task ReadAsync(OverlayMessageReader reader, CancellationToken cancellationToken)
    {
        while (await reader.ReadAsync(cancellationToken) is { } message)
        {
            if (message.Type == OverlayMessageType.Process && OverlayProcess.TryRead(message.Payload, out var process))
            {
                lock (_gate)
                {
                    _processes[process.ProcessId] = process;
                    _lastGone = _lastGone == process.ProcessId ? 0 : _lastGone;
                }

                _logger.LogDebug(
                    "Overlay: process {ProcessId} {State} {Width}x{Height} {Detail}",
                    process.ProcessId,
                    process.State,
                    process.Width,
                    process.Height,
                    process.Detail);
            }
            else if (message.Type == OverlayMessageType.ProcessGone && message.Payload.Length >= OverlayProtocol.ProcessRef.Size)
            {
                lock (_gate)
                {
                    _lastGone = OverlayProtocol.ProcessRef.Pid.ReadInt32(message.Payload);
                    _processes.Remove(_lastGone);
                }
            }

            Evaluate();
        }
    }

    /// <summary>Brings what is wanted to the daemon, and only what it was not told on this connection yet.</summary>
    private async Task WriteAsync(Stream stream, CancellationToken cancellationToken)
    {
        OverlayOptions? sentOptions = null;
        OverlayScene? sentScene = null;
        ulong sentValues = 0;
        (int, bool)? sentTarget = null;

        while (true)
        {
            OverlayScene? scene;
            OverlayOptions options;
            byte[]? values;
            ulong valuesRevision;
            (int ProcessId, bool Visible) target;
            Task wake;

            lock (_gate)
            {
                (scene, options, values, valuesRevision) = (_scene, _options, _values, _valuesRevision);
                target = (_target, _visible);

                if (_wake.Task.IsCompleted)
                {
                    _wake = NewSignal();
                }

                wake = _wake.Task;
            }

            if (options != sentOptions)
            {
                await stream.WriteAsync(OverlayMessageWriter.Options(options), cancellationToken);
                sentOptions = options;
            }

            if (scene is not null && !ReferenceEquals(scene, sentScene))
            {
                await OverlayMessageWriter.WriteSceneAsync(stream, scene.File, scene.Revision, cancellationToken);
                sentScene = scene;
            }

            if (values is not null && valuesRevision != sentValues)
            {
                await stream.WriteAsync(OverlayMessageWriter.Values(values, valuesRevision), cancellationToken);
                sentValues = valuesRevision;
            }

            // Last, so a process finds everything in place when it is told that it is the one.
            if (target != sentTarget)
            {
                await stream.WriteAsync(OverlayMessageWriter.Target(target.ProcessId, target.Visible), cancellationToken);
                sentTarget = target;
            }

            await wake.WaitAsync(cancellationToken);
        }
    }
}
