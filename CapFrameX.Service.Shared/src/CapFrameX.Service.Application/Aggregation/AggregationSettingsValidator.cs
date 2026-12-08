using CapFrameX.Service.Analysis;
using CapFrameX.Service.Contracts.Aggregation;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Application.Aggregation;

/// <summary>
/// Checks changes to the aggregation section and describes it, for the shared settings store, and
/// reads the options of one request against it.
/// </summary>
/// <remarks>
/// Its own type so the shared validator gains one call rather than the aggregation rules. The
/// values are 1.x's: a second and a third metric over frame times other than the average, which
/// always stands first, an outlier percentage of 1 to 9.
/// </remarks>
public static class AggregationSettingsValidator
{
    /// <summary>The key of "no metric", which leaves a column empty.</summary>
    public const string None = "none";

    /// <summary>Applies a patch to a copy of the section, collecting every fault.</summary>
    /// <param name="patch">What to change.</param>
    /// <param name="result">The copy to change.</param>
    /// <param name="errors">Where the faults go.</param>
    public static void Apply(AggregationSettingsPatch patch, PersistedAggregationSettings result, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(errors);

        if (patch.SecondMetric is { } second && Metric(second, "secondMetric", errors) is { } secondKey)
        {
            result.SecondMetric = secondKey;
        }

        if (patch.ThirdMetric is { } third && Metric(third, "thirdMetric", errors) is { } thirdKey)
        {
            result.ThirdMetric = thirdKey;
        }

        if (patch.RelatedMetric is { } related && Related(related, errors) is { } relatedKey)
        {
            result.RelatedMetric = relatedKey;
        }

        if (patch.OutlierPercentage is { } percentage && Percentage(percentage, errors))
        {
            result.OutlierPercentage = percentage;
        }
    }

    /// <summary>The section as the API shows it.</summary>
    /// <param name="settings">The section, or <c>null</c> from a file that has none.</param>
    public static AggregationSettingsDto Describe(PersistedAggregationSettings? settings)
    {
        settings ??= new PersistedAggregationSettings();

        return new AggregationSettingsDto(
            settings.SecondMetric,
            settings.ThirdMetric,
            settings.RelatedMetric,
            settings.OutlierPercentage);
    }

    /// <summary>
    /// The options of one request: what it names, checked, and the settings for what it leaves out.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="settings">The aggregation settings.</param>
    /// <param name="errors">Where the faults go.</param>
    public static AggregationSettingsDto Resolve(AggregationRequest request, AggregationSettingsDto settings, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(errors);

        var second = request.SecondMetric is { } wantedSecond ? Metric(wantedSecond, "secondMetric", errors) : settings.SecondMetric;
        var third = request.ThirdMetric is { } wantedThird ? Metric(wantedThird, "thirdMetric", errors) : settings.ThirdMetric;
        var related = request.RelatedMetric is { } wantedRelated ? Related(wantedRelated, errors) : settings.RelatedMetric;
        var percentage = request.OutlierPercentage is { } wantedPercentage && Percentage(wantedPercentage, errors)
            ? wantedPercentage
            : settings.OutlierPercentage;

        return new AggregationSettingsDto(
            second ?? settings.SecondMetric,
            third ?? settings.ThirdMetric,
            related ?? settings.RelatedMetric,
            percentage);
    }

    /// <summary>The metric a stored key names; <see cref="EMetric.None"/> for "none" and anything unknown.</summary>
    /// <param name="key">A metric key.</param>
    public static EMetric Parse(string? key) =>
        MetricCatalog.TryParse(key, out var metric) ? metric : EMetric.None;

    /// <summary>The metrics a second or third column may show: 1.x's list without the average.</summary>
    public static IEnumerable<EMetric> Columns =>
        MetricCatalog.Supported.Where(metric => metric != EMetric.Average && MetricCatalog.Source(metric) == MetricSource.Frametimes);

    private static string? Metric(string value, string field, List<string> errors)
    {
        if (string.Equals(value.Trim(), None, StringComparison.OrdinalIgnoreCase))
        {
            return None;
        }

        if (MetricCatalog.TryParse(value, out var metric) && Columns.Contains(metric))
        {
            return MetricCatalog.Key(metric);
        }

        errors.Add($"'{value}' is not a metric for {field}. Known metrics: {None}, {string.Join(", ", Columns.Select(MetricCatalog.Key))}.");

        return null;
    }

    private static string? Related(string value, List<string> errors)
    {
        var match = AggregationSettingValues.RelatedMetrics
            .FirstOrDefault(candidate => string.Equals(candidate, value.Trim(), StringComparison.OrdinalIgnoreCase));

        if (match is null)
        {
            errors.Add($"'{value}' is not a value of relatedMetric. Known values: {string.Join(", ", AggregationSettingValues.RelatedMetrics)}.");
        }

        return match;
    }

    private static bool Percentage(int percentage, List<string> errors)
    {
        if (percentage is < AggregationSettingValues.MinimumOutlierPercentage or > AggregationSettingValues.MaximumOutlierPercentage)
        {
            errors.Add(
                $"outlierPercentage has to be between {AggregationSettingValues.MinimumOutlierPercentage} "
                + $"and {AggregationSettingValues.MaximumOutlierPercentage}.");

            return false;
        }

        return true;
    }
}
