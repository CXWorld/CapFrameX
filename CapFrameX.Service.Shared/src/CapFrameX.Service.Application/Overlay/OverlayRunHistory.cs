using System.Globalization;
using System.Text;
using CapFrameX.Extensions.NetStandard;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>
/// The run history as the overlay shows it: the table of the run history tile, and the single texts
/// CapFrameX 1.x has beside it.
/// </summary>
/// <remarks>
/// The table is one text in the renderer's format (<c>RunHistory.h</c> of CapFrameX.OSD, version 1), which
/// 1.x writes as well (<c>RunHistoryTablePayload</c>): lines end with a line feed, fields are separated by
/// tabs, numbers are in the invariant culture, and a dash stands for one that is missing. The captions
/// are 1.x's short names in English; the overlay of this service has no language of its own yet.
/// </remarks>
internal static class OverlayRunHistory
{
    /// <summary>The most runs the renderer's table takes, and the most a history can have.</summary>
    private const int MaximumRuns = 20;

    private static readonly string AverageCaption = EMetric.Average.GetShortDescription();

    /// <summary>The table of the run history tile.</summary>
    /// <param name="history">The history.</param>
    /// <param name="digits">Decimals of a frame rate.</param>
    public static string Table(CaptureHistoryDto history, int digits)
    {
        var (second, third) = Captions(history);
        digits = Math.Clamp(digits, 0, 6);

        // Which column the deviations are of; without that metric there are none.
        var reference = RunComparison.ParseRelated(history.RelatedMetric) switch
        {
            RelatedMetric.Second => second is null ? -1 : 1,
            RelatedMetric.Third => third is null ? -1 : second is null ? 1 : 2,
            _ => 0,
        };

        var text = new StringBuilder();

        Line("RH1", history.Enabled ? "1" : "0", Whole(Math.Clamp(history.Slots, 0, MaximumRuns)), Whole(digits), Whole(reference));
        Line(["C", .. Columns(AverageCaption, second, third)]);

        foreach (var run in history.Runs.Take(MaximumRuns))
        {
            Line([
                "R",
                .. Values(run.Average, run.Second, run.Third),
                reference >= 0 && run.DeviationPercent is { } deviation ? Number(deviation, 2) : "-",
                run.Outlier ? "1" : "0"]);
        }

        if (history.Aggregated is { } result)
        {
            Line(["A", .. Values(result.Average, result.Second, result.Third)]);
        }

        Line("T", "Result", "Off");

        return text.ToString();

        void Line(params IEnumerable<string> fields) => text.Append(text.Length > 0 ? "\n" : string.Empty).AppendJoin('\t', fields);

        IEnumerable<string> Values(double average, double ofSecond, double ofThird) => Columns(
            Number(average, digits),
            second is null ? null : Number(ofSecond, digits),
            third is null ? null : Number(ofThird, digits));
    }

    /// <summary>The runs so far and their result, a line each as 1.x writes them; <c>null</c> without any.</summary>
    /// <param name="history">The history.</param>
    /// <param name="digits">Decimals of a frame rate.</param>
    public static string? Runs(CaptureHistoryDto history, int digits)
    {
        var lines = history.Runs
            .Select(run => Describe(history, run.Average, run.Second, run.Third, digits) + (run.Outlier ? " [outlier]" : string.Empty))
            .ToList();

        if (Result(history, digits) is { } result)
        {
            lines.Add(result);
        }

        return lines.Count > 0 ? string.Join('\n', lines) : null;
    }

    /// <summary>The aggregated result in one line; <c>null</c> until there is one.</summary>
    /// <param name="history">The history.</param>
    /// <param name="digits">Decimals of a frame rate.</param>
    public static string? Result(CaptureHistoryDto history, int digits) =>
        history.Aggregated is { } result ? Describe(history, result.Average, result.Second, result.Third, digits) : null;

    private static string Describe(CaptureHistoryDto history, double average, double ofSecond, double ofThird, int digits)
    {
        var (second, third) = Captions(history);

        return string.Join(" | ", Columns(
            Named(AverageCaption, average),
            second is null ? null : Named(second, ofSecond),
            third is null ? null : Named(third, ofThird)));

        string Named(string caption, double value) => $"{caption}={Number(value, Math.Clamp(digits, 0, 6))} FPS";
    }

    private static (string? Second, string? Third) Captions(CaptureHistoryDto history) =>
        (Caption(history.SecondMetric), Caption(history.ThirdMetric));

    private static string? Caption(string key) =>
        RunHistoryMetrics.Parse(key) is var metric && metric != EMetric.None ? metric.GetShortDescription() : null;

    private static IEnumerable<string> Columns(params IEnumerable<string?> values) => values.Where(value => value is not null)!;

    private static string Number(double value, int digits) =>
        double.IsFinite(value) ? value.ToString("F" + Whole(digits), CultureInfo.InvariantCulture) : "-";

    private static string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);
}
