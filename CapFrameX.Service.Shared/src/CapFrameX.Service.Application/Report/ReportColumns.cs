using CapFrameX.Extensions.NetStandard;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Contracts.Report;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Application.Report;

/// <summary>
/// Every column a report can show: CapFrameX 1.x's report columns (<c>ReportInfo</c>), in its order.
/// </summary>
/// <remarks>
/// The game is the first column and always shown, as in 1.x; the settings order the others. A
/// column's label is the heading 1.x copies to the clipboard, so a spreadsheet pasted from either
/// application lines up; its name is what the 2.0 views call it.
/// </remarks>
public static class ReportColumns
{
    /// <summary>The game: the first column, always shown.</summary>
    public const string Game = "game";

    /// <summary>When the capture was made: the day.</summary>
    public const string Date = "date";

    /// <summary>When the capture was made: the time of day.</summary>
    public const string Time = "time";

    /// <summary>How many frame times the statistics are made of.</summary>
    public const string Frames = "frames";

    /// <summary>How long the capture ran.</summary>
    public const string Duration = "duration";

    /// <summary>The processor the capture names.</summary>
    public const string Cpu = "cpu";

    /// <summary>The graphics card the capture names.</summary>
    public const string Gpu = "gpu";

    /// <summary>The memory the capture names.</summary>
    public const string Ram = "ram";

    /// <summary>The capture's comment.</summary>
    public const string Comment = "comment";

    /// <summary>The magnitude of the animation error, 99th percentile.</summary>
    public const string AnimationErrorP99 = "animationErrorP99";

    /// <summary>The magnitude of the animation error, averaged.</summary>
    public const string AnimationErrorAverage = "animationErrorAverage";

    /// <summary>The input lag estimate.</summary>
    public const string AppLatency = "appLatency";

    /// <summary>The average GPU-busy time.</summary>
    public const string GpuBusyAverage = "gpuBusyAverage";

    /// <summary>How far the GPU-busy time lies from the frame time.</summary>
    public const string GpuBusyDeviation = "gpuBusyDeviation";

    /// <summary>Frames per second per 10 W of CPU power.</summary>
    public const string CpuFpsPerTenWatts = "cpuFpsPerTenWatts";

    /// <summary>Frames per second per 10 W of GPU power.</summary>
    public const string GpuFpsPerTenWatts = "gpuFpsPerTenWatts";

    /// <summary>The CPU package's power.</summary>
    public const string CpuPower = "cpuPower";

    /// <summary>The GPU's power.</summary>
    public const string GpuPower = "gpuPower";

    /// <summary>The GPU's simulated total board power.</summary>
    public const string GpuTbpSim = "gpuTbpSim";

    /// <summary>The load of the busiest CPU thread.</summary>
    public const string CpuMaxThreadLoad = "cpuMaxThreadLoad";

    /// <summary>The highest CPU core clock.</summary>
    public const string CpuClock = "cpuClock";

    /// <summary>The CPU package's temperature.</summary>
    public const string CpuTemperature = "cpuTemperature";

    /// <summary>The GPU core's load.</summary>
    public const string GpuLoad = "gpuLoad";

    /// <summary>The GPU core's clock.</summary>
    public const string GpuClock = "gpuClock";

    /// <summary>The GPU core's temperature.</summary>
    public const string GpuTemperature = "gpuTemperature";

    /// <summary>1.x's copied headings of the frame rate statistics (<c>ReportInfo</c>'s display names).</summary>
    private static readonly IReadOnlyDictionary<EMetric, string> FrameRateLabels = new Dictionary<EMetric, string>
    {
        [EMetric.Max] = "Max FPS",
        [EMetric.P99] = "P99 FPS",
        [EMetric.P95] = "P95 FPS",
        [EMetric.Average] = "Average FPS",
        [EMetric.Median] = "Median FPS",
        [EMetric.P5] = "P5 FPS",
        [EMetric.P1] = "P1 FPS",
        [EMetric.OnePercentLowAverage] = "1% low average FPS",
        [EMetric.OnePercentLowIntegral] = "1% low integral FPS",
        [EMetric.P0dot2] = "P0.2 FPS",
        [EMetric.P0dot1] = "P0.1 FPS",
        [EMetric.ZerodotOnePercentLowAverage] = "0.1% low average FPS",
        [EMetric.ZerodotOnePercentLowIntegral] = "0.1% low integral FPS",
        [EMetric.Min] = "Min FPS",
        [EMetric.AdaptiveStd] = "Adaptive STDEV",
    };

    /// <summary>
    /// The columns a new installation shows, in their order: 1.x's defaults
    /// (<c>ReportDataGridColumnSettings</c>).
    /// </summary>
    public static IReadOnlyList<string> Default { get; } =
    [
        Date,
        Time,
        Comment,
        .. ReportStatistics.FrameRateMetrics.Where(metric => metric != EMetric.AdaptiveStd).Select(MetricCatalog.Key),
        AnimationErrorP99,
        MetricCatalog.Key(EMetric.AdaptiveStd),
        CpuFpsPerTenWatts,
        GpuFpsPerTenWatts,
    ];

    /// <summary>Every column after the game, in 1.x's order.</summary>
    public static IReadOnlyList<string> Keys { get; } = [.. Describe(1).Skip(1).Select(column => column.Key)];

    /// <summary>Whether a key names a column the settings may list.</summary>
    /// <param name="key">The key.</param>
    public static bool IsKnown(string key) => Keys.Contains(key, StringComparer.Ordinal);

    /// <summary>Every column, the game first.</summary>
    /// <param name="fpsDigits">The places the frame rate statistics are rounded to.</param>
    public static IReadOnlyList<ReportColumnDto> Describe(int fpsDigits)
    {
        var columns = new List<ReportColumnDto>
        {
            Text(Game, "Game", "Game Name", "The game the capture was made in."),
            new(Date, "Date", "Creation date", ReportColumnGroups.Capture, ReportColumnKinds.Date, null, null, "The day the capture was made."),
            new(Time, "Time", "Creation time", ReportColumnGroups.Capture, ReportColumnKinds.Time, null, null, "The time of day the capture was made."),
            new(Frames, "Frames", "# samples", ReportColumnGroups.Capture, ReportColumnKinds.Integer, null, 0, "How many frame times the statistics are made of."),
            Number(Duration, "Duration", "Record time (s)", ReportColumnGroups.Capture, "s", 2, "When the last frame started, from the start of the capture."),
            Text(Cpu, "CPU", "CPU Name", "The processor the capture names."),
            Text(Gpu, "GPU", "GPU Name", "The graphics card the capture names."),
            Text(Ram, "RAM", "RAM", "The memory the capture names."),
            Text(Comment, "Comment", "Comment", "The capture's comment."),
        };

        // 1.x's order: the frame rate statistics, the animation error, then the adaptive standard
        // deviation, frames per watt, latency, GPU-busy and the sensors. The picker groups them.
        foreach (var metric in ReportStatistics.FrameRateMetrics.Where(metric => metric != EMetric.AdaptiveStd))
        {
            columns.Add(FrameRate(metric, fpsDigits));
        }

        // Sensor averages are rounded where the sensor statistics round them: power to one place,
        // loads, clocks and temperatures to whole numbers.
        columns.AddRange(
        [
            Number(AnimationErrorP99, "P99 |animation error|", "P99 |Animation Error| (ms)", ReportColumnGroups.FrameTiming, "ms", fpsDigits,
                "The 99th percentile of how far each frame's animation lay from where its display time puts it."),
            Number(AnimationErrorAverage, "Average |animation error|", "Average |Animation Error| (ms)", ReportColumnGroups.FrameTiming, "ms", fpsDigits,
                "The average of how far each frame's animation lay from where its display time puts it."),
            FrameRate(EMetric.AdaptiveStd, fpsDigits),
            Number(CpuFpsPerTenWatts, "CPU FPS / 10 W", "CPU FPS / 10W", ReportColumnGroups.Power, null, 2,
                "The average frame rate per 10 W of CPU power."),
            Number(GpuFpsPerTenWatts, "GPU FPS / 10 W", "GPU FPS / 10W", ReportColumnGroups.Power, null, 2,
                "The average frame rate per 10 W of GPU power."),
            Number(AppLatency, "App latency", "App latency (ms)", ReportColumnGroups.FrameTiming, "ms", 1,
                "The input lag estimate, from the input to the display, averaged."),
            Number(GpuBusyAverage, "GPU busy", "GPU Active Time Avg.", ReportColumnGroups.FrameTiming, "ms", 1,
                "The average time the GPU was busy per frame."),
            Number(GpuBusyDeviation, "GPU busy deviation", "GPU-Busy Time Dev. (%)", ReportColumnGroups.FrameTiming, "%", 1,
                "How far the average GPU-busy time lies from the average frame time, in percent of it."),
            Number(CpuMaxThreadLoad, "CPU max thread load", "CPU Max Thread Usage (%)", ReportColumnGroups.Sensors, "%", 0,
                "The load of the busiest CPU thread, averaged over the capture."),
            Number(CpuPower, "CPU power", "CPU Power (W)", ReportColumnGroups.Power, "W", 1,
                "The CPU package's power, averaged over the capture."),
            Number(CpuClock, "CPU clock", "CPU Clock (MHz)", ReportColumnGroups.Sensors, "MHz", 0,
                "The highest CPU core clock, averaged over the capture."),
            Number(CpuTemperature, "CPU temperature", "CPU Temp (°C)", ReportColumnGroups.Sensors, "°C", 0,
                "The CPU package's temperature, averaged over the capture."),
            Number(GpuLoad, "GPU load", "GPU Usage (%)", ReportColumnGroups.Sensors, "%", 0,
                "The GPU core's load, averaged over the capture."),
            Number(GpuPower, "GPU power", "GPU Power (W)", ReportColumnGroups.Power, "W", 1,
                "The GPU's power, averaged over the capture."),
            Number(GpuTbpSim, "GPU TBP sim", "GPU TBP Sim(W)", ReportColumnGroups.Power, "W", 1,
                "The GPU's simulated total board power, averaged over the capture."),
            Number(GpuClock, "GPU clock", "GPU Clock (MHz)", ReportColumnGroups.Sensors, "MHz", 0,
                "The GPU core's clock, averaged over the capture."),
            Number(GpuTemperature, "GPU temperature", "GPU Temp (°C)", ReportColumnGroups.Sensors, "°C", 0,
                "The GPU core's temperature, averaged over the capture."),
        ]);

        return columns;
    }

    private static ReportColumnDto FrameRate(EMetric metric, int digits) =>
        Number(
            MetricCatalog.Key(metric),
            MetricCatalog.Name(metric),
            FrameRateLabels[metric],
            ReportColumnGroups.FrameRate,
            "fps",
            digits,
            metric.GetDescription());

    private static ReportColumnDto Text(string key, string name, string label, string description) =>
        new(key, name, label, ReportColumnGroups.Capture, ReportColumnKinds.Text, null, null, description);

    private static ReportColumnDto Number(string key, string name, string label, string group, string? unit, int digits, string description) =>
        new(key, name, label, group, ReportColumnKinds.Number, unit, digits, description);
}
