using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Capabilities;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// Reports whether this service can capture, and which optional frame metrics its source delivers
/// (<c>frames.gpuBusy</c>, <c>frames.pcLatency</c>, ...), from the frame source the host registered.
/// </summary>
/// <param name="source">The host's frame source.</param>
/// <param name="hotkeys">The host's hotkey backend, if it has one.</param>
/// <param name="sounds">The host's sound player, if it has one.</param>
public sealed class CaptureCapabilities(IFrameSource source, IHotkeyBackend? hotkeys = null, ISoundPlayer? sounds = null) : ICapabilitySource
{
    private static readonly (FrameMetrics Metric, string Key, string Name)[] Metrics =
    [
        (FrameMetrics.DisplayChange, "displayChange", "Display change intervals"),
        (FrameMetrics.RenderComplete, "renderComplete", "Time until render complete"),
        (FrameMetrics.UntilDisplayed, "untilDisplayed", "Time until displayed"),
        (FrameMetrics.GpuBusy, "gpuBusy", "GPU busy time"),
        (FrameMetrics.CpuBusy, "cpuBusy", "CPU busy time"),
        (FrameMetrics.PcLatency, "pcLatency", "PC latency"),
        (FrameMetrics.AnimationError, "animationError", "Animation error"),
        (FrameMetrics.FrameType, "frameType", "Frame type (frame generation)"),
    ];

    /// <summary>The capability of the hotkey sound.</summary>
    public const string CaptureSoundCapability = "capture.sound";

    /// <summary>
    /// Listed where a pressed hotkey reaches the game as well, so that the settings can say so: a game
    /// may do something with the key itself.
    /// </summary>
    public const string HotkeysReachTheGameCapability = "hotkeys.reachTheGame";

    /// <inheritdoc />
    public IEnumerable<CapabilityDto> GetCapabilities()
    {
        var availability = source.Availability;
        var name = availability.IsAvailable ? $"Frame capture ({source.Info.Name} {source.Info.Version})".Replace(" )", ")") : "Frame capture";

        yield return new CapabilityDto(
            CapabilityIds.Capture,
            name,
            availability.IsAvailable ? CapabilityStates.Available : CapabilityStates.Unavailable,
            "capture",
            availability.Reason);

        foreach (var (metric, key, label) in Metrics)
        {
            var delivered = availability.IsAvailable && source.Info.AvailableMetrics.HasFlag(metric);

            yield return new CapabilityDto(
                CapabilityIds.FrameMetric(key),
                label,
                delivered ? CapabilityStates.Available : CapabilityStates.Unavailable,
                "capture",
                delivered ? null : availability.IsAvailable ? $"{source.Info.Name} does not deliver it." : availability.Reason);
        }

        // The hotkey sound: a host without a player is silent and says so, so the setting is not
        // offered as if it did something.
        var playable = sounds?.Availability ?? PlatformAvailability.Unavailable("This service plays no sounds yet.");

        yield return new CapabilityDto(
            CaptureSoundCapability,
            "Capture announcements",
            playable.IsAvailable ? CapabilityStates.Available : CapabilityStates.Unavailable,
            "capture",
            playable.Reason);

        if (hotkeys is not null)
        {
            // Asked once: on Linux the answer changes with the games that run.
            var pressable = hotkeys.Availability;

            yield return new CapabilityDto(
                CapabilityIds.Hotkeys,
                hotkeys.Name,
                pressable.IsAvailable ? CapabilityStates.Available : CapabilityStates.Unavailable,
                "input",
                pressable.Reason);

            if (hotkeys.KeysReachTheGame)
            {
                yield return new CapabilityDto(
                    HotkeysReachTheGameCapability,
                    "The game gets a hotkey too",
                    CapabilityStates.Available,
                    "input",
                    "The game gets the key as well. Pick one it does nothing with: many games switch to a window or back with F11.");
            }
        }
    }
}
