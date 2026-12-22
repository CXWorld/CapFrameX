#nullable enable

using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;
using CapFrameX.Overlay;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>What is to be drawn, as the coordinator wants it.</summary>
/// <param name="Scene">The renderer's template.</param>
/// <param name="SceneRevision">Its number.</param>
/// <param name="Series">What its charts draw.</param>
/// <param name="Values">The values of its keys.</param>
/// <param name="ValuesRevision">Their number.</param>
/// <param name="Options">Size and place.</param>
internal sealed record OverlayPicture(
    string Scene, ulong SceneRevision, SceneSeries Series, string Values, ulong ValuesRevision, OverlayOptions Options);

/// <summary>How the window came along.</summary>
internal enum HookFreeState
{
    /// <summary>It is not there yet.</summary>
    Starting,

    /// <summary>It shows the scene, or would if it were not hidden.</summary>
    Drawing,

    /// <summary>The scene is not one it takes.</summary>
    Rejected,

    /// <summary>It never came, or is gone.</summary>
    Failed,
}

/// <summary>
/// The overlay in a window above the game: nothing of CapFrameX is in the game, which works everywhere, and Windows puts the two
/// pictures together. 1.9's hook-free overlay (<c>OsdOverlayBridge</c>) for a scene.
/// </summary>
/// <remarks>
/// <para>
/// What 1.9 learned about it holds here. Every change of the window costs the game a moment of the GPU, so the scene goes to
/// it once and values only when they changed, which is once per refresh of the overlay. A window that comes or goes makes Windows sort
/// the planes of the display anew, so it stays while the overlay is switched off, and how it hides follows the way the game reaches
/// the display (<see cref="HookFreeHideMethods"/>).
/// </para>
/// <para>
/// It is made for one target and goes with it. The frames go on into its charts while it is hidden, as long as they come for
/// another reason, so that a chart that is shown again goes on where the game is.
/// </para>
/// <para>Called under the backend's lock, but for <see cref="OnFrame"/>.</para>
/// </remarks>
internal sealed class HookFreeRenderer : IDisposable
{
    /// <summary>How often a window that is starting is asked whether it is there.</summary>
    internal static readonly TimeSpan StartInterval = TimeSpan.FromMilliseconds(25);

    /// <summary>How long that is waited for.</summary>
    internal static readonly TimeSpan StartPatience = TimeSpan.FromSeconds(5);

    /// <summary>1.9's bounds: beyond them it was no frame.</summary>
    private const double LongestMs = 10_000;

    private readonly IOsdWindow _window;
    private readonly int _processId;
    private readonly Displays _displays;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Action _ready;
    private readonly HookFreeFeedDiagnostics _diagnostics;
    private readonly DominantPresentMode _presentMode = new();
    private readonly long _startedAt;
    private ITimer? _starting;
    private volatile Box<SceneSeries>? _series;
    private ulong _scene;
    private ulong _values;
    private (int Display, OverlayOptions Options)? _placed;
    private Box<string?>? _display;
    private bool _shown;
    private volatile bool _verbose;

    /// <summary>What there is to know about displays: which one a game is on, its number in Windows' list and its planes.</summary>
    /// <param name="OfGame">The device name of a game's display.</param>
    /// <param name="IsThere">Whether a display that was chosen is connected.</param>
    /// <param name="Number">The number of a display by its device name; that of the main one for a name nobody has.</param>
    /// <param name="Planes">What the display can do for a game below a window.</param>
    /// <param name="Verbose">Whether the extended log lines are asked for.</param>
    internal sealed record Displays(
        Func<int, string?> OfGame, Func<string, bool> IsThere, Func<string?, int> Number, Func<string?, MpoSupportInfo> Planes, Func<bool> Verbose)
    {
        /// <summary>Those of this PC. The switch of the log is 1.9's.</summary>
        public static Displays OfThisPc() => new(
            new GameDisplay().Of,
            static id => PcDisplays.All().Any(display => string.Equals(display.Id, id, StringComparison.OrdinalIgnoreCase)),
            DisplayMonitorResolver.GetMonitorIndexCached,
            MpoSupportProbe.Query,
            static () => Environment.GetEnvironmentVariable("CFX_OSD_VERBOSE_LOG") == "1");
    }

    /// <summary>Makes the window; it is not to be seen before <see cref="Show"/>.</summary>
    /// <param name="processId">The game.</param>
    /// <param name="create">Makes a window that tells what it does.</param>
    /// <param name="displays">What is known about displays.</param>
    /// <param name="ready">Told once the window is there or will not come, on any thread. Then it is to be shown again.</param>
    /// <param name="time">The clock.</param>
    /// <param name="logger">The service's log.</param>
    public HookFreeRenderer(
        int processId, Func<Action<string>, IOsdWindow> create, Displays displays, Action ready, TimeProvider time, ILogger logger)
    {
        (_processId, _displays, _ready, _time, _logger) = (processId, displays, ready, time, logger);
        _diagnostics = new HookFreeFeedDiagnostics(message => _logger.LogInformation("HookFree feed: {Message}", message));
        _window = create(message => _logger.LogInformation("HookFree OSD: {Message}", message));
        _diagnostics.OnTargetPidChanged(0, processId, HookFreeFeedDiagnostics.Now());
        FollowSwitch();
        _startedAt = time.GetTimestamp();
        _window.Start();
        _starting = time.CreateTimer(_ => LookWhetherItIsThere(), null, StartInterval, StartInterval);
    }

    /// <summary>The game it is made for.</summary>
    public int ProcessId => _processId;

    /// <summary>How it came along.</summary>
    public HookFreeState State { get; private set; }

    /// <summary>What the overlay costs on this display; <c>null</c> for nothing out of the ordinary.</summary>
    public string? Warning { get; private set; }

    /// <summary>Shows a picture, or brings the one that is shown up to date.</summary>
    public void Show(OverlayPicture picture)
    {
        _series = new Box<SceneSeries>(picture.Series);

        if (State is HookFreeState.Failed || !Exists())
        {
            return;
        }

        var newScene = picture.SceneRevision != _scene;

        if (newScene || picture.ValuesRevision != _values)
        {
            var update = newScene ? HookFreeDesignUpdate.Template : HookFreeDesignUpdate.Metrics;
            _diagnostics.OnDesignFeed(HookFreeDesignTrigger.Refresh, update, waits: false);

            State = _window.Apply(newScene ? picture.Scene : null, picture.Values) ? HookFreeState.Drawing
                : newScene || State is HookFreeState.Rejected ? HookFreeState.Rejected
                : State;
            (_scene, _values) = (picture.SceneRevision, picture.ValuesRevision);

            // A scene brings the core's own place and size with it.
            if (newScene)
            {
                _placed = null;
            }
        }

        Place(picture.Options);

        if (!_shown && State is HookFreeState.Drawing)
        {
            _window.Show();
            _shown = true;
        }
    }

    /// <summary>Hides it. The window stays, by the way that costs this game least.</summary>
    public void Hide()
    {
        if (!_shown)
        {
            return;
        }

        var mode = _presentMode.At(Seconds(_time.GetTimestamp()));
        var method = HookFreeHideMethods.Choose(mode);

        _logger.LogInformation("HookFree OSD: hides by {Method}; pid {ProcessId} presents {PresentMode}", method, _processId, mode ?? "nothing known");
        _window.Hide(method);
        _shown = false;
    }

    /// <summary>Looks at the window and at the display the game is on. Once per second while it is shown.</summary>
    /// <param name="options">Size and place.</param>
    public void Refresh(OverlayOptions options)
    {
        FollowSwitch();
        _diagnostics.Tick(HookFreeFeedDiagnostics.Now());

        if (Exists())
        {
            Place(options);
        }
    }

    /// <summary>Takes a frame, of whichever process, on the thread that reads them.</summary>
    public void OnFrame(in FrameSample frame)
    {
        if (frame.ProcessId != _processId)
        {
            return;
        }

        _presentMode.Observe(frame.PresentMode, frame.TimeInSeconds);

        if (_series is not { Value: var series } || series == default || !(frame.TimeInSeconds > 0))
        {
            return;
        }

        var time = frame.TimeInSeconds * 1000;
        var length = series.FrameTimes && frame.MsBetweenPresents is > 0 and < LongestMs ? frame.MsBetweenPresents : 0;
        var displayed = series.DisplayTimes && frame.MsBetweenDisplayChange is { } shown and > 0 and < LongestMs ? shown : 0;

        if (_verbose)
        {
            _diagnostics.OnRowAccepted(
                frame.SwapChainId?.ToString("X", CultureInfo.InvariantCulture), frame.Runtime, frame.FrameType, frame.PresentMode,
                frame.AllowsTearing is { } tearing ? (tearing ? "1" : "0") : null, length, time, displayed, HookFreeFeedDiagnostics.Now());
        }

        if (length > 0 || displayed > 0)
        {
            _window.Add(time, length, displayed);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _starting?.Dispose();
        _starting = null;
        _window.Dispose();
    }

    /// <summary>Whether the window is there. One that did not come in time, or was there and is not any more, has failed.</summary>
    private bool Exists()
    {
        if (_window.IsRunning)
        {
            return true;
        }

        if (State is HookFreeState.Drawing or HookFreeState.Rejected || (State is HookFreeState.Starting && _time.GetElapsedTime(_startedAt) >= StartPatience))
        {
            _logger.LogWarning("HookFree OSD: the window above pid {ProcessId} {Fate}.", _processId, State is HookFreeState.Starting ? "did not come up" : "is gone");
            State = HookFreeState.Failed;
        }

        return false;
    }

    private void LookWhetherItIsThere()
    {
        if (!_window.IsRunning && _time.GetElapsedTime(_startedAt) < StartPatience)
        {
            return;
        }

        // Once, though the timer may come again meanwhile. What became of it is found out under the lock.
        if (Interlocked.Exchange(ref _starting, null) is { } timer)
        {
            timer.Dispose();
            _ready();
        }
    }

    private void Place(OverlayOptions options)
    {
        // One that was chosen and is not connected leaves it with the game.
        var display = options.Display is { } chosen && _displays.IsThere(chosen) ? chosen : _displays.OfGame(_processId);
        var number = _displays.Number(display);

        if (_display is not { Value: var before } || before != display)
        {
            _display = new Box<string?>(display);
            Warning = Describe(_displays.Planes(display));
        }

        if (_placed == (number, options))
        {
            return;
        }

        _window.Place(number, (int)options.Anchor, options.MarginX, options.MarginY);

        if (_placed is not { } placed || (placed.Options.ZoomPercent, placed.Options.ScaleWithResolution) != (options.ZoomPercent, options.ScaleWithResolution))
        {
            _window.Size(Math.Clamp(options.ZoomPercent, 50, 250) / 100.0, options.ScaleWithResolution);
        }

        _placed = (number, options);
    }

    private string? Describe(MpoSupportInfo planes)
    {
        _logger.LogInformation("MPO check for the hook-free display {Planes}", planes);

        // Without a plane of its own below the window, Windows makes one picture of the game and the desktop.
        const string Consequence = "Windows puts the game's pictures together with the overlay while it is visible, which adds latency and makes them uneven.";

        return planes.Status switch
        {
            MpoSupportStatus.NoOverlayPlane => $"This display has no plane of its own for a game below a window (MPO). {Consequence}",
            MpoSupportStatus.SwitchedOff => $"Planes of their own for games (MPO) are switched off in Windows (OverlayTestMode = 5). {Consequence}",
            _ => null,
        };
    }

    /// <summary>The switch for the extended log lines is followed while the window is there, as in 1.9.</summary>
    private void FollowSwitch()
    {
        var verbose = _displays.Verbose();
        _verbose = verbose;
        _window.Verbose = verbose;
        _diagnostics.Enabled = verbose;
    }

    private double Seconds(long timestamp) => timestamp / (double)_time.TimestampFrequency;

    /// <summary>A value another thread reads whole.</summary>
    private sealed record Box<T>(T Value);
}
