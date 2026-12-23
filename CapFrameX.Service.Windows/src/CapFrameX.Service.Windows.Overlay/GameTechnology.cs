#nullable enable

using System.Collections.Generic;
using CapFrameX.OSD.Integration;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>
/// What a game upscales and generates frames with, as 1.9 finds it out: the hook, or the Vulkan layer in a Vulkan game, sees the calls.
/// Only what ran within the last seconds is named, never what is merely loaded or set, so without either of them in the game nothing is.
/// </summary>
internal sealed class GameTechnology
{
    private readonly UpscalingTechnologyVersionService _versions = new();

    /// <summary>The keys it reads.</summary>
    public static IReadOnlyCollection<string> Keys => OverlayGameKeys.All;

    /// <summary>A reading in 1.9's words; <c>null</c> where nothing in the game tells it now.</summary>
    /// <param name="processId">The game.</param>
    /// <param name="key">One of <see cref="Keys"/>.</param>
    public string? Read(int processId, string key) => processId <= 0 ? null : key switch
    {
        OverlayGameKeys.UpscalerVersion => _versions.GetUpscalerVersion(processId),
        OverlayGameKeys.FrameGenerationVersion => _versions.GetFrameGenerationVersion(processId),
        OverlayGameKeys.FrameGenerationFactor => _versions.GetFrameGenerationFactor(processId),
        OverlayGameKeys.FrameGenerationTechnology when FrameGenerationTelemetryReader.TryRead(processId, out var telemetry) =>
            HookOverlayStatusEvaluator.DescribeFrameGenerationTechnology(telemetry.Technology),
        OverlayGameKeys.FrameGenerationStatus when FrameGenerationTelemetryReader.TryRead(processId, out var telemetry) => telemetry.Activity switch
        {
            UpscalingVersionText.ActivityActive => "On",
            UpscalingVersionText.ActivityInactive => "Off",
            _ => null,
        },
        _ => null,
    };
}
