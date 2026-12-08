namespace CapFrameX.Service.Contracts.Aggregation;

/// <summary>
/// How saved captures are aggregated: the options of CapFrameX 1.x's aggregation page.
/// </summary>
/// <remarks>
/// A section of their own, apart from the capture's run history, as 1.x keeps them apart: the
/// history is set up for a benchmark session, the aggregation for whatever the user puts together
/// afterwards. The defaults are 1.x's.
/// </remarks>
/// <param name="SecondMetric">Key of the second metric every run is measured by, or "none".</param>
/// <param name="ThirdMetric">Key of the third metric, or "none".</param>
/// <param name="RelatedMetric">Which of the three the outlier analysis compares: one of <see cref="AggregationSettingValues.RelatedMetrics"/>.</param>
/// <param name="OutlierPercentage">How far from the median a run may lie before it is an outlier, in per cent.</param>
public sealed record AggregationSettingsDto(
    string SecondMetric,
    string ThirdMetric,
    string RelatedMetric,
    int OutlierPercentage);

/// <summary>Changes to the aggregation options; a field left out is left alone.</summary>
/// <param name="SecondMetric">Key of the second metric, or "none".</param>
/// <param name="ThirdMetric">Key of the third metric, or "none".</param>
/// <param name="RelatedMetric">Which metric the outlier analysis compares.</param>
/// <param name="OutlierPercentage">How far from the median a run may lie, in per cent.</param>
public sealed record AggregationSettingsPatch(
    string? SecondMetric = null,
    string? ThirdMetric = null,
    string? RelatedMetric = null,
    int? OutlierPercentage = null);

/// <summary>The values the aggregation options accept.</summary>
public static class AggregationSettingValues
{
    /// <summary>Which metric the outlier analysis compares.</summary>
    public static IReadOnlyList<string> RelatedMetrics { get; } = ["average", "second", "third"];

    /// <summary>The smallest outlier percentage; 1.x offers 1 to 9.</summary>
    public const int MinimumOutlierPercentage = 1;

    /// <summary>The largest outlier percentage.</summary>
    public const int MaximumOutlierPercentage = 9;
}
