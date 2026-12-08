namespace CapFrameX.Service.Application.Aggregation;

/// <summary>
/// The aggregation section of the settings file.
/// </summary>
/// <remarks>
/// Flat, mutable and with a default on every property, like the rest of the file, so a file written
/// before the section existed loads with CapFrameX 1.x's defaults: P1 and P0.2 beside the average,
/// outliers measured on the second metric, 3 per cent.
/// </remarks>
public sealed class PersistedAggregationSettings
{
    /// <summary>Key of the second metric.</summary>
    public string SecondMetric { get; set; } = "p1";

    /// <summary>Key of the third metric.</summary>
    public string ThirdMetric { get; set; } = "p0dot2";

    /// <summary>Which metric the outlier analysis compares.</summary>
    public string RelatedMetric { get; set; } = "second";

    /// <summary>How far from the median a run may lie, in per cent.</summary>
    public int OutlierPercentage { get; set; } = 3;

    /// <summary>A copy, so a rejected patch leaves the live section untouched.</summary>
    public PersistedAggregationSettings Copy() => (PersistedAggregationSettings)MemberwiseClone();
}
