#nullable enable

using System;
using System.Text.Json;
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

    /// <summary>
    /// Whether a scene draws display times: 1.9's rule (<c>OverlayRuntimeDesign.NeedsDisplayTimes</c>), a chart of them, or a line
    /// or a stutter threshold in one. The other charts of that scene show PresentMon's frames then as well.
    /// </summary>
    public static bool IsDrawnBy(JsonElement scene) => scene.ValueKind == JsonValueKind.Object
        && scene.TryGetProperty("root", out var root) && HasDisplayTimes(root);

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

    private static bool HasDisplayTimes(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (Text(node, "type") == "chart" && (Text(node, "series") == "displaytimes" || AnyIn(node, "lines", static line => Text(line, "series") == "displaytimes")))
        {
            return true;
        }

        return AnyIn(node, "children", HasDisplayTimes);
    }

    private static string? Text(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool AnyIn(JsonElement node, string name, Func<JsonElement, bool> holds)
    {
        if (node.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                if (holds(item))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
