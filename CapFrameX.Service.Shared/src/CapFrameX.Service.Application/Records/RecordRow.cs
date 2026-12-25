using System.Text.Json;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Analysis;
using CapFrameX.Service.Contracts.Analysis;
using CapFrameX.Service.Records;
using CapFrameX.Statistics.NetStandard.Contracts;
using Session = CapFrameX.Service.Data.Models.Session;

namespace CapFrameX.Service.Application.Records;

/// <summary>
/// What a capture contributes to its row: the fields the record list shows, searches and sorts by.
/// </summary>
/// <remarks>
/// In one place for the scan and the import, so that a record reads the same whether it points at its file or holds its capture.
/// </remarks>
/// <param name="Summary">The fields of the list.</param>
/// <param name="Metrics">
/// The frame rates beside them, through the analysis adapter rather than a second calculation: a list that disagreed with the record
/// it opens would be worse than a list with no numbers at all.
/// </param>
/// <param name="Info">What the capture recorded about itself.</param>
/// <param name="Hash">Identity of the capture, as CapFrameX computes it over its runs; <c>null</c> where it has none.</param>
internal sealed record RecordRow(RecordSummary Summary, IReadOnlyList<MetricDto> Metrics, ISessionInfo? Info, string? Hash)
{
    private static readonly AnalysisRequest ListMetrics = new()
    {
        Metrics = [EMetric.Average, EMetric.P1, EMetric.P99],
    };

    /// <summary>Computes it. This is the slow part, for which nobody needs the <see cref="RecordGate"/>.</summary>
    /// <param name="capture">The parsed capture.</param>
    /// <param name="path">The file it came from.</param>
    /// <param name="analysis">Computes the metrics.</param>
    /// <param name="sparklinePoints">Upper bound for the sparkline.</param>
    public static RecordRow Of(ISession capture, string path, AnalysisService analysis, int sparklinePoints) =>
        new(RecordSummaryFactory.Create(capture, path, sparklinePoints),
            analysis.Analyze(capture, ListMetrics).Metrics,
            capture.Info,
            string.IsNullOrWhiteSpace(capture.Hash) ? null : capture.Hash);

    /// <summary>
    /// The same for a file nobody has vouched for: what is in it can be a capture to the parser and still be nothing to compute with, and
    /// one such file must not end the scan or the import of all the others.
    /// </summary>
    /// <param name="read">What the parser made of the file; what is wrong with it where nothing can be computed.</param>
    /// <param name="path">The file.</param>
    /// <param name="analysis">Computes the metrics.</param>
    /// <param name="sparklinePoints">Upper bound for the sparkline.</param>
    public static RecordRow? Try(ref RecordReadResult read, string path, AnalysisService analysis, int sparklinePoints)
    {
        if (read.Session is not { } capture)
        {
            return null;
        }

        try
        {
            return Of(capture, path, analysis, sparklinePoints);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            read = RecordReadResult.NoCapture($"'{path}' cannot be computed with: {exception.Message}", "The capture is damaged.");

            return null;
        }
    }

    /// <summary>Writes it into the row.</summary>
    /// <param name="record">The row.</param>
    public void WriteTo(Session record)
    {
        // So an import of the same capture, from this folder or anywhere else, recognises it.
        record.Hash = Hash;
        record.UpdatedAt = DateTime.UtcNow;

        record.GameName = Summary.GameName ?? string.Empty;
        record.ProcessName = Summary.ProcessName ?? string.Empty;
        record.Processor = Summary.Processor ?? string.Empty;
        record.Gpu = Summary.Gpu ?? string.Empty;
        record.CreatedAt = Summary.CreatedAt.UtcDateTime;

        record.Comment = Info?.Comment;
        record.Motherboard = Info?.Motherboard;
        record.SystemRam = Info?.SystemRam;
        record.Os = Info?.OS ?? string.Empty;
        record.ApiInfo = Info?.ApiInfo;
        record.GpuDriverVersion = Info?.GPUDriverVersion;
        record.BaseDriverVersion = Info?.BaseDriverVersion;
        record.DriverPackage = Info?.DriverPackage;
        record.PresentationMode = Info?.PresentationMode;
        record.ResolutionInfo = Info?.ResolutionInfo;

        record.IndexVersion = RecordIndexPlanner.CurrentIndexVersion;
        record.DurationSeconds = Finite(Summary.DurationSeconds);
        record.RunCount = Summary.RunCount;
        record.FrameCount = Summary.FrameCount;
        record.SparklineJson = JsonSerializer.Serialize(Summary.Sparkline.Select(value => Finite(value) ?? 0));
        record.HasPcLatency = Summary.HasPcLatency;
        record.HasDisplayChange = Summary.HasDisplayChange;

        record.AverageFps = Metric(EMetric.Average);
        record.P1Fps = Metric(EMetric.P1);
        record.P99Fps = Metric(EMetric.P99);
    }

    private double? Metric(EMetric metric) => Finite(Metrics.FirstOrDefault(value => value.Key == MetricCatalog.Key(metric))?.Value);

    /// <summary>A frame time that is no number makes numbers that are none either, which neither the database nor JSON can keep.</summary>
    private static double? Finite(double? value) => value is { } number && double.IsFinite(number) ? number : null;
}
