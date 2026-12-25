#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Overlay.Rtss;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>
/// The overlay on Windows: a scene in the shared memory that CapFrameX's renderers inside the game read, as CapFrameX 1.x
/// publishes it.
/// </summary>
/// <remarks>
/// <para>
/// Every call notes what is wanted, and <see cref="Bring"/> makes it so under one lock: the channels are written before the
/// renderer in the game may draw, and it stops before they are withdrawn.
/// </para>
/// <para>
/// The names of the channels exist once per PC, and CapFrameX 1.x writes the same ones. While it runs, this backend writes
/// nothing and is unavailable; what is wanted stays noted, and goes out once 1.x has ended.
/// </para>
/// <para>
/// Nothing exists before a scene is applied, and everything goes with it. The readers take an overlay away whose values stop
/// coming (3 s for a design), so the refreshes of the values are its heartbeat, and nothing here writes on its own.
/// </para>
/// </remarks>
public sealed class WindowsOverlayBackend : IOverlayBackend
{
    /// <summary>How often the target is looked at while the overlay is wanted there.</summary>
    public static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(1);

    /// <summary>What a scene may take in the renderer's format, in bytes; the same for the values.</summary>
    public const int MaximumSceneBytes = HookDesignChannel.PayloadCapacity;

    private readonly OverlayChannelNames _names;
    private readonly Func<IInGameRenderer> _createRenderer;
    private readonly Func<int, Action, HookFreeRenderer> _createWindow;
    private readonly Func<Action, RtssRenderer> _createRtss;
    private readonly Func<bool> _hasRtss;
    private readonly GameTechnology _technology = new();
    private readonly IOverlayTargetPolicy _policy;
    private readonly Func<bool> _legacyRuns;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();

    // What is wanted.
    private string? _scene;
    private SceneSeries _series;
    private ulong _sceneRevision;
    private string _values = NoValues;
    private ulong _valuesRevision;
    private OverlayOptions _options = new();
    private int _target;
    private bool _visible;

    // What there is.
    private OverlayChannels? _channels;
    private volatile IInGameRenderer? _renderer;
    private volatile FrameRing? _ring;
    private volatile HookFreeRenderer? _window;
    private volatile RtssRenderer? _rtss;
    private ITimer? _watch;
    private bool _shown;
    private bool _legacy;
    private TargetVerdict _verdict = new(true);
    private string? _problem;
    private OverlayBackendState _state = OverlayBackendState.Off;
    private bool _disposed;

    private const string NoValues = "{}";

    /// <summary>Creates the backend; nothing of it reaches out before a scene is applied.</summary>
    /// <param name="configurationFolder">
    /// The service's folder for settings, which gets one for what the hook learns; <c>null</c> keeps that in memory.
    /// </param>
    /// <param name="loggers">Receive the log lines of the backend and those of 1.x's files in it.</param>
    /// <param name="time">The clock; the system clock by default.</param>
    /// <param name="hookProblem">Why the hook goes into no game, if it does not.</param>
    /// <param name="whoElseCanChange">
    /// Who but an administrator can change a folder; <c>null</c> for nobody. RTSS is only started where that is so, and without this never.
    /// </param>
    public WindowsOverlayBackend(
        string? configurationFolder, ILoggerFactory loggers, TimeProvider? time = null, string? hookProblem = null, Func<string, string?>? whoElseCanChange = null)
        : this(
            OverlayChannelNames.Live,
            () => new InGameRenderer(
                OverlayChannelNames.Live.Visibility,
                configurationFolder,
                new LateEntry(LateEntry.ReadStart(Environment.ProcessId) ?? DateTime.UtcNow, DateTime.UtcNow),
                VulkanLayerSighting.Of,
                LayerRegistration.FindProblem,
                time ?? TimeProvider.System,
                hookProblem),
            (processId, ready) => new HookFreeRenderer(
                processId,
                said => new OsdWindow(said),
                HookFreeRenderer.Displays.OfThisPc(),
                ready,
                time ?? TimeProvider.System,
                loggers.CreateLogger<HookFreeRenderer>()),
            new OverlayTargetPolicy(),
            static () => LegacyApplication.IsRunning(),
            time,
            loggers.CreateLogger<WindowsOverlayBackend>(),
            ready => new RtssRenderer(
                new RtssMemory(RtssMemory.LiveName, Environment.ProcessId),
                RtssServer.OfThisPc(whoElseCanChange ?? (static folder => $"nobody has looked who can change '{folder}'")),
                ready,
                time ?? TimeProvider.System,
                loggers.CreateLogger<RtssRenderer>()),
            static () => RtssInstallation.Find() is not null)
    {
        HostLogSink.Connect(loggers);

        // The one thing before a design is shown: a service that was killed left its text in RTSS, where it would stand until RTSS ends.
        new RtssMemory(RtssMemory.LiveName, Environment.ProcessId).ClearAbandoned(IsProcessRunning);
    }

    /// <summary>The same with names, renderer, rules and neighbours of a test's own.</summary>
    internal WindowsOverlayBackend(
        OverlayChannelNames names,
        Func<IInGameRenderer> createRenderer,
        Func<int, Action, HookFreeRenderer> createWindow,
        IOverlayTargetPolicy policy,
        Func<bool> legacyRuns,
        TimeProvider? time = null,
        ILogger? logger = null,
        Func<Action, RtssRenderer>? createRtss = null,
        Func<bool>? hasRtss = null)
    {
        _names = names;
        _createRenderer = createRenderer;
        _createWindow = createWindow;
        _policy = policy;
        _legacyRuns = legacyRuns;
        _createRtss = createRtss ?? (static _ => throw new InvalidOperationException("There is no RTSS here."));
        _hasRtss = hasRtss ?? (static () => false);
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger.Instance;

        // A game keeps the shared memory while the service restarts, and with it the numbers it knows. Numbers that begin with
        // the PC's clock are always new ones to it.
        _sceneRevision = _valuesRevision = (ulong)Stopwatch.GetTimestamp();
        _policy.Changed += OnPolicyChanged;
    }

    /// <inheritdoc />
    public event Action? StateChanged;

    /// <summary>Whether this service may draw: not while CapFrameX 1.x runs.</summary>
    public PlatformAvailability Availability => _legacyRuns()
        ? PlatformAvailability.Unavailable(LegacyApplication.Reason)
        : PlatformAvailability.Available;

    /// <inheritdoc />
    public IReadOnlyList<OverlayWay> Ways
    {
        get
        {
            bool isChosen;

            lock (_gate)
            {
                isChosen = _options.Way is OverlayWay.Rtss;
            }

            // Installed or removed while the service runs, too. One that is chosen stays to be seen, with the reason in the state.
            return isChosen || _hasRtss() ? [OverlayWay.InGame, OverlayWay.HookFree, OverlayWay.Rtss] : [OverlayWay.InGame, OverlayWay.HookFree];
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<OverlayDisplay> Displays => PcDisplays.All();

    /// <inheritdoc />
    public IReadOnlyCollection<string> GameReadings => GameTechnology.Keys;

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
        var series = templateJson is null ? default : Validate(templateJson);

        return Change(refresh: false, throwDisposed: true, () =>
        {
            if (templateJson is null)
            {
                End();

                return;
            }

            if (templateJson == _scene)
            {
                return;
            }

            // A design in place of a shown one goes out with its first values, in one piece with them: with those of the design
            // before, it would be drawn once without its readings.
            _scene = templateJson;
            _series = series;
            _sceneRevision++;

            if (!_shown)
            {
                Bring();
            }
        });
    }

    /// <inheritdoc />
    public ValueTask SetTargetAsync(int? processId, CancellationToken cancellationToken = default) => Change(refresh: true, throwDisposed: false, () =>
    {
        var target = processId ?? 0;

        if (target == _target)
        {
            return;
        }

        if (_target != 0)
        {
            _policy.Forget(_target);
        }

        _target = target;
        Bring();
    });

    /// <inheritdoc />
    public ValueTask SetVisibleAsync(bool visible, CancellationToken cancellationToken = default) => Change(refresh: true, throwDisposed: false, () =>
    {
        if (visible != _visible)
        {
            _visible = visible;
            Bring();
        }
    });

    /// <inheritdoc />
    public ValueTask SetOptionsAsync(OverlayOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        return Change(refresh: false, throwDisposed: false, () =>
        {
            if (options != _options)
            {
                _options = options;
                Bring();
            }
        });
    }

    /// <inheritdoc />
    public ValueTask PublishValuesAsync(string valuesJson, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(valuesJson);

        if (Encoding.UTF8.GetByteCount(valuesJson) > MaximumSceneBytes)
        {
            _logger.LogWarning("Overlay: {Size} characters of values are more than the overlay takes; they are left out.", valuesJson.Length);

            return ValueTask.CompletedTask;
        }

        return Change(refresh: false, throwDisposed: false, () =>
        {
            if (_scene is null)
            {
                return;
            }

            if (valuesJson != _values)
            {
                _values = valuesJson;
                _valuesRevision++;
            }

            Bring();
        });
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return ValueTask.CompletedTask;
            }

            End();
            _disposed = true;
        }

        _policy.Changed -= OnPolicyChanged;
        _policy.Dispose();

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public string? ReadGame(string key)
    {
        int target;

        lock (_gate)
        {
            target = _target;
        }

        return _technology.Read(target, key);
    }

    /// <summary>
    /// Takes a frame, of whichever process. It says what kind of game the target is, goes into the ring for a scene that draws
    /// display times, and into the charts of the window where that is the way. Without the lock, which is held while the target is examined.
    /// </summary>
    public void OnFrame(FrameSample frame)
    {
        _renderer?.OnFrame(frame);
        _ring?.Add(frame);
        _window?.OnFrame(frame);
        _rtss?.OnFrame(frame);
    }

    /// <summary>Refuses what the channel cannot carry or the renderer could not begin to read.</summary>
    /// <returns>What the charts of the scene draw.</returns>
    private static SceneSeries Validate(string templateJson)
    {
        if (Encoding.UTF8.GetByteCount(templateJson) is var size and > MaximumSceneBytes)
        {
            throw new OverlaySceneException(string.Create(
                CultureInfo.InvariantCulture,
                $"The design takes {size / 1024d / 1024d:0.0} MB with its pictures; the overlay in a game takes {MaximumSceneBytes / 1024 / 1024} MB."));
        }

        try
        {
            using var document = JsonDocument.Parse(templateJson, new JsonDocumentOptions { MaxDepth = 128 });

            if (document.RootElement.ValueKind != JsonValueKind.Object || templateJson.Contains('\0'))
            {
                throw new OverlaySceneException("This is not an overlay design.");
            }

            return SceneSeries.Of(document.RootElement);
        }
        catch (JsonException exception)
        {
            throw new OverlaySceneException($"This is not an overlay design: {exception.Message}", exception);
        }
    }

    /// <summary>Notes a wish, makes it so and tells when the state is another one.</summary>
    /// <param name="refresh">Whether the renderer has to look at the target again.</param>
    /// <param name="throwDisposed">Whether a call after the end is a mistake rather than one that came late.</param>
    /// <param name="change">What changes. Under the lock.</param>
    private ValueTask Change(bool refresh, bool throwDisposed, Action change)
    {
        bool changed;

        lock (_gate)
        {
            if (_disposed)
            {
                ObjectDisposedException.ThrowIf(throwDisposed, this);

                return ValueTask.CompletedTask;
            }

            change();

            if (refresh && _shown)
            {
                _renderer?.Refresh();
                _window?.Refresh(_options);
                _rtss?.Refresh();

                // What kind of game it is shows in its pictures, a moment after it became the target.
                if (TakesWindow() != _window is not null)
                {
                    Bring();
                }
            }

            Watch();
            changed = Evaluate();
        }

        if (changed)
        {
            StateChanged?.Invoke();
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Makes what is wanted so. Under the lock.</summary>
    private void Bring()
    {
        if (_scene is null)
        {
            return;
        }

        _legacy = _legacyRuns();

        if (_legacy)
        {
            StandAside();

            return;
        }

        // A window above a game has nothing in it, so the game need not be examined for that.
        _verdict = _target != 0 && _options.Way is OverlayWay.InGame ? _policy.Check(_target) : new TargetVerdict(true);

        if (_options.Way is OverlayWay.Rtss)
        {
            WithdrawFromGame();
            CloseInGame();
            CloseWindow();
            BringRtss();

            return;
        }

        CloseRtss();

        if (_options.Way is OverlayWay.HookFree)
        {
            // A hook that is in the game stays there and draws no more.
            WithdrawFromGame();
            CloseInGame();
        }
        else
        {
            // The way into the game is opened as soon as there is one that may have it, not only when something is to be seen.
            _renderer ??= _createRenderer();
            _renderer.SetTarget(_verdict.Allowed ? _target : 0);
        }

        if (TakesWindow())
        {
            WithdrawFromGame();
            CloseRing();
            BringWindow();

            return;
        }

        CloseWindow();

        // Hidden, the ring goes on, so that a chart that is shown again goes on where the game is. It never goes on in another game.
        if (_ring is not null && (!_series.DisplayTimes || !_verdict.Allowed || _ring.ProcessId != _target))
        {
            CloseRing();
        }

        if (!_visible || _target == 0 || !_verdict.Allowed)
        {
            WithdrawFromGame();
            _shown = false;

            return;
        }

        try
        {
            if (_series.DisplayTimes)
            {
                _ring ??= new FrameRing(_names.Frames, _target);
            }

            _channels ??= OverlayChannels.Open(_names);
            _channels.Publish(_target, _scene, _sceneRevision, _values, _valuesRevision, _options, _series.DisplayTimes, starting: !_shown);
            _problem = null;
        }
        catch (Exception exception) when (exception is Win32Exception or ArgumentException)
        {
            if (_problem is null)
            {
                _logger.LogWarning(exception, "Overlay: nothing can be published for the game.");
            }

            _problem = $"Windows does not let the service publish the overlay: {exception.Message}";
            WithdrawFromGame();
            _shown = false;

            return;
        }

        _renderer!.SetVisible(true);
        _shown = true;
    }

    /// <summary>
    /// Whether the overlay of this target is a window above it: because that was chosen, or because nothing of CapFrameX may ever be in
    /// the game or can draw there. Not for a reason that may pass within seconds, since a window that comes and goes disturbs the game.
    /// </summary>
    private bool TakesWindow() => _target != 0
        && (_options.Way is OverlayWay.HookFree || _verdict is { Allowed: false, Final: true } || _renderer is { NeverDraws: true });

    /// <summary>Shows or hides the window above the target, which exists from the first moment it is to be seen. Under the lock.</summary>
    private void BringWindow()
    {
        if (_window is not null && _window.ProcessId != _target)
        {
            CloseWindow();
        }

        if (_visible)
        {
            _window ??= _createWindow(_target, OnWindowReady);
            _window.Show(new OverlayPicture(_scene!, _sceneRevision, _series, _values, _valuesRevision, _options));
        }
        else
        {
            _window?.Hide();
        }

        _shown = _visible;
    }

    /// <summary>Gives the design to RTSS, which is started for it before there is a game. Under the lock.</summary>
    private void BringRtss()
    {
        _rtss ??= _createRtss(OnWindowReady);
        _rtss.Follow(_target);

        if (_visible)
        {
            _rtss.Show(new OverlayPicture(_scene!, _sceneRevision, _series, _values, _valuesRevision, _options));
        }
        else
        {
            _rtss.Hide();
        }

        _shown = _visible;
    }

    private void CloseRtss()
    {
        _rtss?.Dispose();
        _rtss = null;
    }

    private static bool IsProcessRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);

            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            return true;
        }
    }

    private void OnWindowReady() => _ = Change(refresh: false, throwDisposed: false, Bring);

    private void CloseWindow()
    {
        _window?.Dispose();
        _window = null;
    }

    /// <summary>Takes the overlay out of the game: hidden first, then without anything to draw. Under the lock.</summary>
    private void WithdrawFromGame()
    {
        _renderer?.SetVisible(false);
        _channels?.Withdraw();
    }

    /// <summary>
    /// Leaves the names to 1.x. Not by hiding: the visibility event is 1.x's as well, and it would keep its own overlay hidden
    /// until the user switches it. Closing the channels empties them once; 1.x fills them with its next refresh.
    /// </summary>
    private void StandAside()
    {
        if (_renderer is null && _channels is null && _window is null && _rtss is null)
        {
            return;
        }

        _logger.LogInformation("Overlay: CapFrameX 1.x is running; the overlay is left to it.");
        Close();
    }

    /// <summary>Ends the overlay and everything it needed. Under the lock.</summary>
    private void End()
    {
        WithdrawFromGame();
        Close();

        if (_target != 0)
        {
            _policy.Forget(_target);
        }

        _scene = null;
        _values = NoValues;
        _legacy = false;
        _problem = null;
        Watch();
    }

    private void Close()
    {
        CloseInGame();
        CloseWindow();
        CloseRtss();
        _shown = false;
    }

    private void CloseInGame()
    {
        _channels?.Dispose();
        _channels = null;
        CloseRing();
        _renderer?.Dispose();
        _renderer = null;
    }

    private void CloseRing()
    {
        // A frame that comes meanwhile goes nowhere: the channel takes none once it is closed.
        var ring = _ring;
        _ring = null;
        ring?.Dispose();
    }

    /// <summary>Looks after the target while the overlay is wanted there, and only then. Under the lock.</summary>
    private void Watch()
    {
        if (_scene is null || !_visible || _target == 0)
        {
            _watch?.Dispose();
            _watch = null;
        }
        else
        {
            _watch ??= _time.CreateTimer(_ => OnWatch(), null, WatchInterval, WatchInterval);
        }
    }

    private void OnWatch() => _ = Change(refresh: true, throwDisposed: false, () =>
    {
        // Published again only for a reason: what keeps an overlay alive are its values.
        if (_scene is not null && _legacyRuns() != _legacy)
        {
            Bring();
        }
    });

    // Raised by a judgement made in the background, for example when an anti-cheat came up after the game.
    private void OnPolicyChanged() => _ = Change(refresh: false, throwDisposed: false, Bring);

    /// <summary>Works the state out again. Under the lock.</summary>
    /// <returns>Whether it is another one.</returns>
    private bool Evaluate()
    {
        var state = Describe();

        if (state == _state)
        {
            return false;
        }

        _state = state;

        return true;
    }

    private OverlayBackendState Describe()
    {
        if (_scene is null)
        {
            return OverlayBackendState.Off;
        }

        if (_legacy)
        {
            return new OverlayBackendState(OverlayDelivery.Waiting, Detail: LegacyApplication.Reason);
        }

        if (!_visible)
        {
            return new OverlayBackendState(OverlayDelivery.Hidden);
        }

        // That RTSS is missing is to be known before there is a game.
        if (_rtss is { State: var rtss } && (_target != 0 || rtss.Delivery is OverlayDelivery.Failed))
        {
            return new OverlayBackendState(rtss.Delivery, OverlayDeliveryPaths.Rtss, rtss.Detail, rtss.Game.Width, rtss.Game.Height);
        }

        if (_target == 0)
        {
            return new OverlayBackendState(OverlayDelivery.Waiting);
        }

        if (_window is { } window)
        {
            return Describe(window);
        }

        if (!_verdict.Allowed)
        {
            // The list of modules of a game that only just started is often not to be had yet.
            return new OverlayBackendState(OverlayDelivery.Waiting, Detail: $"The game cannot be examined yet: {_verdict.Reason}.");
        }

        return _problem is not null
            ? new OverlayBackendState(OverlayDelivery.Failed, Detail: _problem)
            : Describe(_renderer!.Status);
    }

    private OverlayBackendState Describe(HookFreeRenderer window)
    {
        var why = _options.Way is OverlayWay.HookFree ? null
            : _verdict.Allowed ? "The game uses Direct3D 9, which nothing in the game can draw on. A window above it shows the overlay instead."
            : $"The overlay stays out of this game: {_verdict.Reason}. A window above it shows the overlay instead.";

        return window.State switch
        {
            HookFreeState.Drawing => new OverlayBackendState(OverlayDelivery.Drawing, OverlayDeliveryPaths.HookFree, why, Warning: window.Warning),
            HookFreeState.Rejected => new OverlayBackendState(OverlayDelivery.Rejected, OverlayDeliveryPaths.HookFree, "The renderer does not take this design."),
            HookFreeState.Failed => new OverlayBackendState(OverlayDelivery.Failed, OverlayDeliveryPaths.HookFree, "Windows shows no window of CapFrameX above this game."),
            _ => new OverlayBackendState(OverlayDelivery.Waiting, OverlayDeliveryPaths.HookFree, why),
        };
    }

    /// <summary>1.9's status of a renderer in the game, in the words of the port.</summary>
    internal static OverlayBackendState Describe(HookOverlayStatus status)
    {
        var delivery = status.State switch
        {
            EHookOverlayStatus.Active => OverlayDelivery.Drawing,
            EHookOverlayStatus.Hidden => OverlayDelivery.Hidden,
            EHookOverlayStatus.Error or EHookOverlayStatus.Unavailable => OverlayDelivery.Failed,

            // Nothing of it is in the game, and nothing will be before its next start.
            EHookOverlayStatus.Blocked or EHookOverlayStatus.RestartPending => OverlayDelivery.Unreachable,
            _ => OverlayDelivery.Waiting,
        };

        var (width, height) = Picture(status.RenderResolution);
        var path = delivery == OverlayDelivery.Unreachable ? null
            : HookOverlayManager.IsVulkanRuntime(status.Runtime) ? OverlayDeliveryPaths.VulkanLayer
            : HookOverlayManager.IsDxgiRuntime(status.Runtime) ? OverlayDeliveryPaths.Hook
            : null;

        return new OverlayBackendState(delivery, path, status.Detail, width, height);
    }

    private static (int Width, int Height) Picture(string? resolution) =>
        resolution?.Split('x') is [var x, var y]
        && int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var width)
        && int.TryParse(y, NumberStyles.None, CultureInfo.InvariantCulture, out var height)
            ? (width, height)
            : (0, 0);
}
