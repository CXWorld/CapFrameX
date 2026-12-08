namespace CapFrameX.Service.Contracts.Capture;

/// <summary>
/// Where the capture stands: the state of its lifecycle, what it would capture and how far it got.
/// </summary>
/// <remarks>
/// Sent on <c>capture.statusChanged</c> whenever any of it changes and answered by
/// <c>GET /api/capture/state</c>. Times are given as of <see cref="AsOf"/>, so a client counts a
/// running capture or a delay up or down by itself instead of asking ten times a second.
/// </remarks>
/// <param name="State">One of <see cref="CaptureStates"/>.</param>
/// <param name="Available">Whether this service can capture at all.</param>
/// <param name="UnavailableReason">Why it cannot, in the service's words; <c>null</c> when it can.</param>
/// <param name="Source">The frame source, for example <c>PresentMon 2.5.1</c>.</param>
/// <param name="Target">What a capture would record now; <c>null</c> without a target.</param>
/// <param name="CaptureTimeSeconds">How long the running or next capture lasts; 0 until it is stopped.</param>
/// <param name="ElapsedSeconds">Seconds the running capture has recorded, as of <see cref="AsOf"/>.</param>
/// <param name="DelayRemainingSeconds">Seconds left of the start delay, as of <see cref="AsOf"/>.</param>
/// <param name="Run">Which run of the history the running capture is (1-based); <c>null</c> without one.</param>
/// <param name="Runs">How many runs the history holds.</param>
/// <param name="AsOf">When the times were taken.</param>
/// <param name="Message">What happened last, for a line in the view: a run saved, a capture that found no frames.</param>
public sealed record CaptureStatusDto(
    string State,
    bool Available,
    string? UnavailableReason,
    string? Source,
    CaptureTargetDto? Target,
    double CaptureTimeSeconds,
    double? ElapsedSeconds,
    double? DelayRemainingSeconds,
    int? Run,
    int Runs,
    DateTimeOffset AsOf,
    string? Message);

/// <summary>The states of the capture lifecycle.</summary>
public static class CaptureStates
{
    /// <summary>Nothing to capture: no frame source, or no process presenting.</summary>
    public const string Idle = "idle";

    /// <summary>A target is known and its frames arrive; a capture starts at once.</summary>
    public const string Armed = "armed";

    /// <summary>A capture was asked for and waits out its start delay.</summary>
    public const string Delay = "delay";

    /// <summary>Frames are being recorded.</summary>
    public const string Capturing = "capturing";

    /// <summary>The capture stopped and is being cut, analysed and written.</summary>
    public const string Processing = "processing";
}

/// <summary>One line of the capture log the view shows.</summary>
/// <param name="At">When it happened.</param>
/// <param name="Text">What happened.</param>
/// <param name="Level"><c>info</c>, <c>warning</c> or <c>error</c>.</param>
public sealed record CaptureLogEntryDto(DateTimeOffset At, string Text, string Level);
