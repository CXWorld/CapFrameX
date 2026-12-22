namespace CapFrameX.Service.Application.Overlay;

/// <summary>
/// The keys CapFrameX 1.x writes when its editor saves a design: it binds the meaning a design came
/// with ("fps") to the source it found ("metric/OnlineAverage").
/// </summary>
/// <remarks>
/// A design stays as it is: the service reads these keys beside the ones that name a meaning, it
/// does not rewrite them. The names are those of 1.x's <c>OverlayTelemetryService</c>. They are
/// complete, so some stand for a meaning this service has no value for yet; such a key is bound as
/// soon as its meaning is.
/// </remarks>
internal static class SavedOverlayKeys
{
    private const string MetricPrefix = "metric/";
    private const string RamTotalPrefix = "derived/ram-total/";
    private const string SensorPrefix = "sensor:";
    private const string SensorIdPrefix = "sensor-id:";

    // Between a sensor's names and its id, where a machine has the sensor twice.
    private const string IdSeparator = ":runtime:";

    private static readonly Dictionary<string, string> Meanings = new(StringComparer.Ordinal)
    {
        ["Framerate"] = "fpsCurrent",
        ["Frametime"] = "frametimeCurrent",
        ["DisplayTime"] = "displayTime",
        ["OnlineAverage"] = "fps",
        ["OnlineP1"] = "fpsP1",
        ["OnlineP0dot1"] = "fpsP0dot1",
        ["OnlineP0dot2"] = "fpsP0dot2",
        ["Online1PercentLow"] = "fps1pctLow",
        ["Online0dot1PercentLow"] = "fps0dot1pctLow",
        ["Online0dot2PercentLow"] = "fps0dot2pctLow",
        ["OnlineFrameTimeAverage"] = "frametime",
        ["OnlineGpuActiveTimeAverage"] = "gpuActiveTime",
        ["OnlineCpuActiveTimeAverage"] = "cpuActiveTime",
        ["OnlineGpuActiveTimePercentageDeviation"] = "gpuActiveDeviation",
        ["OnlineStutteringPercentage"] = "stuttering",
        ["OnlinePcLatency"] = "pcLatency",
        ["OnlineAnimationError"] = "animationError",
        ["OnlinePresentMode"] = "presentMode",
        ["OnlineFrameWarp"] = "frameWarp",
        ["PmdGpuPowerCurrent"] = "pmdGpuPower",
        ["PmdCpuPowerCurrent"] = "pmdCpuPower",
        ["PmdSystemPowerCurrent"] = "pmdSystemPower",
        ["ProcessName"] = "processName",
        ["GraphicsAPI"] = "graphicsApi",
        ["CaptureServiceStatus"] = "captureStatus",
        ["CaptureTimer"] = "captureTimer",
        ["RunHistory"] = "runHistory",
        ["RunHistoryCount"] = "runCount",
        ["RunHistoryAggregation"] = "runAggregation",
        ["RunHistoryOutlierCount"] = "runOutlierCount",
        ["RunHistoryTable"] = "runHistoryTable",
        ["HookOverlayStatus"] = "hookStatus",
        ["FrameGenerationTechnology"] = "frameGenerationTechnology",
        ["FrameGenerationStatus"] = "frameGenerationStatus",
        ["FrameGenerationVersion"] = "frameGenerationVersion",
        ["FrameGenerationFactor"] = "frameGenerationFactor",
        ["UpscalerVersion"] = "upscalerVersion",
        ["CxAppCpuUsage"] = "appCpuLoad",
        ["SystemTime"] = "systemTime",
        ["CustomCPU"] = "cpuName",
        ["CustomCPUShort"] = "cpuNameShort",
        ["CustomGPU"] = "gpuName",
        ["CustomGPUShort"] = "gpuNameShort",
        ["CustomRAM"] = "ramDescription",
        ["Mainboard"] = "mainboardName",
        ["OS"] = "osVersion",
        ["GPUDriver"] = "gpuDriver",
        ["Resolution"] = "resolution",
        ["BatteryLifePercent"] = "batteryLevel",
        ["BatteryLifeRemaining"] = "batteryRemaining",
        ["Ping"] = "ping",
    };

    /// <summary>The meaning a saved key stands for; <c>null</c> when it is no such key.</summary>
    /// <param name="key">The key of a design.</param>
    public static string? Meaning(string key) =>
        key.StartsWith(MetricPrefix, StringComparison.Ordinal) ? Meanings.GetValueOrDefault(key[MetricPrefix.Length..])
        // 1.x adds used and available memory where no sensor reports the total.
        : key.StartsWith(RamTotalPrefix, StringComparison.Ordinal) ? "ramTotal"
        : null;

    /// <summary>The key 1.x writes for one sensor.</summary>
    /// <param name="names">Device, type and sensor: "RTX 5090/load/GPU Core".</param>
    /// <param name="id">The sensor's id, where the machine has several of these names.</param>
    public static string SensorKey(string names, string? id = null) =>
        SensorPrefix + Uri.EscapeDataString(names) + (id is null ? string.Empty : IdSeparator + Uri.EscapeDataString(id));

    /// <summary>
    /// Reads a key that names one sensor: its names ("RTX 5090/load/GPU Core"), its id, or both.
    /// </summary>
    /// <param name="key">The key of a design.</param>
    /// <param name="names">Device, type and sensor, or <c>null</c>.</param>
    /// <param name="id">The sensor's id on the machine that saved the design, or <c>null</c>.</param>
    /// <returns>Whether it is such a key.</returns>
    public static bool TryReadSensor(string key, out string? names, out string? id)
    {
        names = id = null;

        if (key.StartsWith(SensorIdPrefix, StringComparison.Ordinal))
        {
            id = Uri.UnescapeDataString(key[SensorIdPrefix.Length..]);
            return true;
        }

        if (!key.StartsWith(SensorPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        // The names are escaped, colons too, so the separator cannot be part of one.
        var parts = key[SensorPrefix.Length..].Split(IdSeparator, 2);
        names = Uri.UnescapeDataString(parts[0]);
        id = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : null;
        return true;
    }
}
