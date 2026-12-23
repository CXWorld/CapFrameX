#nullable enable

using System;
using CapFrameX.OSD.Integration;
using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>
/// PresentMon's frames of one process in the ring the hook and the Vulkan layer draw a chart from when they are told to
/// (<see cref="HookMetricsChannel.FlagPresentMonGraph"/>). They see the presents of the game by themselves, but only PresentMon
/// knows when a picture reached the display.
/// </summary>
/// <remarks>
/// A ring does not say whose frames it has, so each process gets its own. Every frame counts, also the two of a pair that frame
/// generation makes, which begin at the same time.
/// </remarks>
internal sealed class FrameRing : IDisposable
{
    /// <summary>1.9's bounds: beyond them it was no frame.</summary>
    private const double LongestMs = 10_000;

    private readonly HookFrametimeChannel _channel;

    /// <summary>Creates an empty ring.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="processId">Whose frames it takes.</param>
    public FrameRing(string name, int processId) => (_channel, ProcessId) = (HookFrametimeChannel.Create(name), processId);

    /// <summary>Whose frames it takes.</summary>
    public int ProcessId { get; }

    /// <summary>Takes a frame, of whichever process.</summary>
    public void Add(in FrameSample frame)
    {
        if (frame.ProcessId != ProcessId || frame.MsBetweenPresents is not (> 0 and < LongestMs) || !(frame.TimeInSeconds > 0))
        {
            return;
        }

        // Nothing for a picture that never reached the display.
        var displayed = frame.MsBetweenDisplayChange is { } time and > 0 and < LongestMs ? time : 0;

        _channel.PushSample(frame.TimeInSeconds * 1000, frame.MsBetweenPresents, displayed);
    }

    /// <inheritdoc />
    public void Dispose() => _channel.Dispose();
}
