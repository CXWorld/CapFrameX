#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CapFrameX.Service.Application.Overlay.Rows;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Windows.Overlay.Rtss;

/// <summary>What became of a design that RTSS is to show.</summary>
/// <param name="Delivery">How far it got.</param>
/// <param name="Detail">Why not further, for the user.</param>
/// <param name="Game">The game, once RTSS is in it.</param>
internal readonly record struct RtssState(OverlayDelivery Delivery, string? Detail = null, RtssGame Game = default);

/// <summary>
/// The overlay by RTSS (RivaTuner Statistics Server), a program of its own that is in the games and draws the texts of others: the design goes to it as rows
/// (<see cref="OverlayRows"/>).
/// </summary>
/// <remarks>
/// <para>
/// RTSS draws in every program it is in, not in the target alone. So there is a text only while there is a target.
/// </para>
/// <para>
/// It is started where it does not run, as 1.x does, but once for each game and not again and again: whoever closes it wants it closed until the next. Starting it brings
/// it into every program that runs. A game with Vulkan can no longer show it then, and one was taken down by it in 1.x, so there it has to wait. And this
/// service is an administrator, so it only starts a program that nobody else could have put there.
/// </para>
/// <para>Hidden and ended, nothing of ours is left in RTSS' memory. Its settings and its own switch are the user's.</para>
/// <para>Called under the backend's lock, but for <see cref="OnFrame"/>.</para>
/// </remarks>
internal sealed class RtssRenderer : IDisposable
{
    /// <summary>How long RTSS may take to come up, and to come into a game.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>How long a memory with RTSS' signature is believed: a game may hold on to that of an RTSS that crashed.</summary>
    internal static readonly TimeSpan Belief = TimeSpan.FromSeconds(10);

    private const double LongestMs = 10_000;

    private readonly RtssMemory _memory;
    private readonly RtssServer _server;
    private readonly Action _changed;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Lock _frames = new();
    private readonly Queue<float> _displayTimes = new();

    private (ulong Revision, OverlayRows Rows)? _rows;
    private volatile int _target;
    private volatile string? _runtime;
    private long _targetSince;
    private bool _written;
    private bool _disposed;

    // The start of RTSS.
    private volatile Attempt? _attempt;
    private long? _lookedAt;

    private sealed class Attempt(int target, long at)
    {
        public int Target { get; } = target;

        public long At { get; } = at;

        /// <summary>RTSS ran with this game. When it is gone, somebody has closed it.</summary>
        public bool WasThere { get; init; }

        public volatile string? Problem;
    }

    /// <summary>Creates it; RTSS hears nothing yet.</summary>
    /// <param name="memory">RTSS' memory.</param>
    /// <param name="server">RTSS itself.</param>
    /// <param name="changed">Told when there is something new without a call, on any thread. Then the design is to be shown again.</param>
    /// <param name="time">The clock.</param>
    /// <param name="logger">The service's log.</param>
    public RtssRenderer(RtssMemory memory, RtssServer server, Action changed, TimeProvider time, ILogger logger) =>
        (_memory, _server, _changed, _time, _logger) = (memory, server, changed, time, logger);

    /// <summary>What became of it.</summary>
    public RtssState State { get; private set; } = new(OverlayDelivery.Waiting);

    /// <summary>Says which game it is for.</summary>
    /// <param name="processId">The game; 0 for none.</param>
    public void Follow(int processId)
    {
        if (processId == _target)
        {
            return;
        }

        _target = processId;
        _targetSince = _time.GetTimestamp();
        _runtime = null;

        lock (_frames)
        {
            _displayTimes.Clear();
        }
    }

    /// <summary>Shows a design, or its values of now.</summary>
    /// <param name="picture">The design with everything about it.</param>
    public void Show(OverlayPicture picture)
    {
        try
        {
            if (_rows is not { } known || known.Revision != picture.SceneRevision)
            {
                _rows = (picture.SceneRevision, OverlayRows.Of(picture.Scene));
            }
        }
        catch (OverlaySceneException exception)
        {
            Hide();
            State = new RtssState(OverlayDelivery.Rejected, exception.Message);

            return;
        }

        if (!IsRunning())
        {
            _written = false;
            State = Bring();

            return;
        }

        if (_attempt is not { WasThere: true } || _attempt.Target != _target)
        {
            _attempt = new Attempt(_target, _time.GetTimestamp()) { WasThere = true };
        }

        if (_target == 0)
        {
            Hide();
            State = new RtssState(OverlayDelivery.Waiting);

            return;
        }

        var game = _memory.Find(_target);
        float[] displayTimes;

        lock (_frames)
        {
            displayTimes = [.. _displayTimes];
        }

        var text = RtssText.Compose(_rows.Value.Rows, OverlayRowValues.Of(picture.Values), picture.Options, game?.Height ?? 0, displayTimes, _server.Display(_target).Background);
        var writing = _memory.Write(text.Text, text.Objects);

        _written |= writing is RtssWriting.Written;
        State = Describe(writing, game);
    }

    /// <summary>Takes the text away.</summary>
    public void Hide()
    {
        if (_written)
        {
            _memory.Clear();
            _written = false;
        }
    }

    /// <summary>Looks again whether RTSS is in the game.</summary>
    public void Refresh()
    {
        if (_written && _target != 0)
        {
            State = Describe(_memory.IsThere() ? RtssWriting.Written : RtssWriting.NotRunning, _memory.Find(_target));
        }
    }

    /// <summary>Takes a frame, of whichever process.</summary>
    /// <param name="frame">The frame.</param>
    public void OnFrame(in FrameSample frame)
    {
        if (frame.ProcessId != _target)
        {
            return;
        }

        _runtime = frame.Runtime;

        if (frame.MsBetweenDisplayChange is { } time and > 0 and < LongestMs)
        {
            lock (_frames)
            {
                _displayTimes.Enqueue((float)time);

                while (_displayTimes.Count > RtssText.ChartSamples)
                {
                    _displayTimes.Dequeue();
                }
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        Hide();
    }

    private RtssState Describe(RtssWriting writing, RtssGame? game) => writing switch
    {
        RtssWriting.NotRunning => new RtssState(OverlayDelivery.Waiting, "RTSS is not running."),
        RtssWriting.TooOld => new RtssState(OverlayDelivery.Failed, TooOld(null)),
        RtssWriting.NoPlace => new RtssState(OverlayDelivery.Failed, "RTSS has no place left for CapFrameX: other programs show their texts in all of them."),
        // The text is there all the same, and is to be seen as soon as the user switches it on.
        _ when game is not null && _server.Display(_target).Switch is not RtssSwitch.On and var off => new RtssState(
            OverlayDelivery.Unreachable,
            $"RTSS shows nothing: its On-Screen Display is switched off{(off is RtssSwitch.OffForTheGame ? " for this game" : string.Empty)}. Switch it on in RTSS to see the overlay."),
        _ when game is { } there => new RtssState(OverlayDelivery.Drawing, null, there),
        _ when _time.GetElapsedTime(_targetSince) < Patience => new RtssState(OverlayDelivery.Waiting, "RTSS is not in the game yet."),
        _ => new RtssState(
            OverlayDelivery.Unreachable, "RTSS is running, but not in this game. The game may be excluded in RTSS, or it keeps other programs out."),
    };

    /// <summary>Whether RTSS runs. Its memory says so, and its program is looked for now and then.</summary>
    private bool IsRunning()
    {
        if (!_memory.IsThere())
        {
            _lookedAt = null;

            return false;
        }

        if (_lookedAt is not { } looked || _time.GetElapsedTime(looked) >= Belief)
        {
            if (!_server.IsRunning())
            {
                _lookedAt = null;

                return false;
            }

            _lookedAt = _time.GetTimestamp();
        }

        return true;
    }

    /// <summary>Starts RTSS, unless there is a reason not to.</summary>
    private RtssState Bring()
    {
        if (_server.Find() is not { } installed)
        {
            return new RtssState(OverlayDelivery.Failed, "RTSS (RivaTuner Statistics Server) is not installed on this PC.");
        }

        if (installed.IsTooOld)
        {
            return new RtssState(OverlayDelivery.Failed, TooOld(installed.Version));
        }

        if (_attempt is { } attempt && attempt.Target == _target)
        {
            return attempt.Problem is { } problem ? new RtssState(OverlayDelivery.Failed, problem)
                : !attempt.WasThere && _time.GetElapsedTime(attempt.At) < Patience ? new RtssState(OverlayDelivery.Waiting, "RTSS is starting.")
                : new RtssState(OverlayDelivery.Unreachable, "RTSS is not running. Start it to see the overlay; CapFrameX starts it again for the next game.");
        }

        if (_server.IsRunning())
        {
            return new RtssState(OverlayDelivery.Waiting, "RTSS is starting.");
        }

        if (_target != 0 && _runtime is not "DXGI" and not "D3D9" && _server.HasVulkan(_target))
        {
            // What its pictures go through is known with the first of them.
            return _runtime is null && _time.GetElapsedTime(_targetSince) < Patience
                ? new RtssState(OverlayDelivery.Waiting, "RTSS is not running.")
                : new RtssState(
                    OverlayDelivery.Unreachable,
                    "RTSS is not running, and a game with Vulkan can only show it when it runs before the game does. CapFrameX starts it once this game has ended.");
        }

        var begun = _attempt = new Attempt(_target, _time.GetTimestamp());

        _logger.LogInformation("Overlay: RTSS is not running and is started: {Program}", installed.Program);
        _ = Task.Run(() => Start(installed.Program, begun));

        return new RtssState(OverlayDelivery.Waiting, "RTSS is starting.");
    }

    /// <summary>Not under the lock: looking through its folder takes a second or two.</summary>
    private void Start(string program, Attempt attempt)
    {
        try
        {
            if (_server.WhoElseCanChange(Path.GetDirectoryName(program)!) is { } who)
            {
                attempt.Problem = $"RTSS is not running. Start it yourself: CapFrameX has administrator rights and does not start a program that others can change ({who}).";
            }
            else if (!_disposed)
            {
                _server.Start(program);
            }
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            attempt.Problem = $"RTSS is not running and could not be started: {exception.Message}";
        }

        if (attempt.Problem is { } problem)
        {
            _logger.LogWarning("Overlay: {Problem}", problem);
        }

        _changed();
    }

    private static string TooOld(Version? version) =>
        $"RTSS{(version is null ? string.Empty : $" {version}")} is too old for CapFrameX, which needs version {RtssInstallation.Oldest} or later.";
}
