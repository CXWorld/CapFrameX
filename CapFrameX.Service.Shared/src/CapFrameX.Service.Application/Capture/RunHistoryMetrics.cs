using CapFrameX.Service.Analysis;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Application.Capture;

/// <summary>The metrics a run history compares, by the keys the settings store.</summary>
public static class RunHistoryMetrics
{
    /// <summary>The key of "no metric", which leaves a column of the history empty.</summary>
    public const string None = "none";

    /// <summary>The metric a key names; <see cref="EMetric.None"/> for <see cref="None"/> and anything unknown.</summary>
    /// <param name="key">A metric key, as <see cref="MetricCatalog.Key"/> writes it.</param>
    public static EMetric Parse(string? key) =>
        MetricCatalog.TryParse(key, out var metric) ? metric : EMetric.None;
}
