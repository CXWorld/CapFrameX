using CapFrameX.Service.Analysis;
using CapFrameX.Service.Contracts.Comparison;

namespace CapFrameX.Service.Application.Comparison;

/// <summary>
/// What a saved set may hold, checked before anything is written.
/// </summary>
/// <remarks>
/// The limits are the database's columns and the comparison view's: a name of 200 characters, a
/// note of 1000, three metrics, and no more records than a table can still show. The records are
/// not looked up: a set refers to records, and one that names a record the library does not have -
/// deleted since it was chosen, or not yet indexed again - is still a set, whose item is reported
/// as missing when it is read.
/// </remarks>
public static class ComparisonSetRules
{
    /// <summary>The longest name.</summary>
    public const int NameLength = 200;

    /// <summary>The longest note.</summary>
    public const int DescriptionLength = 1000;

    /// <summary>The longest name of a record within a set.</summary>
    public const int LabelLength = 200;

    /// <summary>The longest caption kept for a record; a longer one is cut, not refused.</summary>
    public const int CaptionLength = 300;

    /// <summary>The most records one set holds: far beyond a chart's eight, still a table.</summary>
    public const int MaximumItems = 200;

    /// <summary>The most metrics the bars show side by side, as in 1.x.</summary>
    public const int MaximumMetrics = 3;

    /// <summary>The longest of the view's own words (a label context, an order, a tab).</summary>
    private const int WordLength = 40;

    /// <summary>A set's name as it is stored, or why it cannot be one.</summary>
    /// <param name="name">What the caller sent.</param>
    /// <param name="error">Why it is refused.</param>
    public static string? Name(string? name, out string? error)
    {
        var trimmed = name?.Trim() ?? string.Empty;

        error = trimmed.Length == 0
            ? "A set needs a name."
            : trimmed.Length > NameLength
                ? $"A set's name has at most {NameLength} characters."
                : null;

        return error is null ? trimmed : null;
    }

    /// <summary>A note as it is stored: empty is none.</summary>
    /// <param name="description">What the caller sent.</param>
    /// <param name="error">Why it is refused.</param>
    public static string? Description(string? description, out string? error)
    {
        var trimmed = description?.Trim();

        error = trimmed is { Length: > DescriptionLength } ? $"A set's note has at most {DescriptionLength} characters." : null;

        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>The records of a set as they are stored, or why they cannot be.</summary>
    /// <param name="items">What the caller sent.</param>
    /// <param name="error">Why they are refused.</param>
    public static IReadOnlyList<ComparisonSetItemRequest>? Items(
        IReadOnlyList<ComparisonSetItemRequest>? items,
        out string? error)
    {
        error = null;

        if (items is null || items.Count == 0)
        {
            error = "A set needs at least one record.";

            return null;
        }

        if (items.Count > MaximumItems)
        {
            error = $"A set holds at most {MaximumItems} records.";

            return null;
        }

        var seen = new HashSet<Guid>();
        var clean = new List<ComparisonSetItemRequest>(items.Count);

        foreach (var item in items)
        {
            if (item is null || item.RecordId == Guid.Empty)
            {
                error = "Every record of a set needs its id.";

                return null;
            }

            // Twice in one comparison is the same capture drawn twice in one colour after another.
            if (!seen.Add(item.RecordId))
            {
                error = $"Record {item.RecordId} is in the set twice.";

                return null;
            }

            var label = item.Label?.Trim();

            if (label is { Length: > LabelLength })
            {
                error = $"A record's name in a set has at most {LabelLength} characters.";

                return null;
            }

            var caption = item.Caption?.Trim();

            clean.Add(new ComparisonSetItemRequest(
                item.RecordId,
                string.IsNullOrEmpty(label) ? null : label,
                string.IsNullOrEmpty(caption) ? null : caption[..Math.Min(caption.Length, CaptionLength)]));
        }

        return clean;
    }

    /// <summary>The view's options as they are stored, or why they cannot be.</summary>
    /// <remarks>
    /// Only what the service can judge is judged: the metrics, which the analysis has to know, and
    /// a range that is a range. The view's own words - which label, which order, which tab - are its
    /// to read back, and only their length is limited.
    /// </remarks>
    /// <param name="options">What the caller sent; nothing for the view's defaults.</param>
    /// <param name="error">Why they are refused.</param>
    public static ComparisonOptionsDto? Options(ComparisonOptionsDto? options, out string? error)
    {
        error = null;

        if (options is null)
        {
            return new ComparisonOptionsDto();
        }

        if (options.Metrics is { } metrics)
        {
            if (metrics.Count is 0 or > MaximumMetrics)
            {
                error = $"A comparison shows one to {MaximumMetrics} metrics.";

                return null;
            }

            foreach (var key in metrics)
            {
                if (!MetricCatalog.TryParse(key, out _))
                {
                    error = $"'{key}' is not a metric.";

                    return null;
                }
            }
        }

        foreach (var word in new[] { options.LabelFirst, options.LabelSecond, options.Sort, options.Tab, options.Curve, options.Samples })
        {
            if (word is { Length: > WordLength })
            {
                error = $"An option of the comparison view has at most {WordLength} characters.";

                return null;
            }
        }

        if (options.RangeStart is null != options.RangeEnd is null)
        {
            error = "A range needs its start and its end.";

            return null;
        }

        if (options.RangeStart is { } start && options.RangeEnd is { } end &&
            (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start))
        {
            error = "A range starts at zero or later and ends after it starts.";

            return null;
        }

        return options;
    }
}
