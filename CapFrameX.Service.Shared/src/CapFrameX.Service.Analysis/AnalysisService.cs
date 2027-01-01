using CapFrameX.Data.Session.Classes;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Contracts.Analysis;
using CapFrameX.Service.Records;
using CapFrameX.Statistics.NetStandard;
using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Analysis;

/// <summary>
/// Turns a capture into the numbers and curves the analysis view shows.
/// </summary>
/// <remarks>
/// Nothing here computes a statistic. Every number comes out of
/// <see cref="FrametimeStatisticProvider"/> and every sequence out of <see cref="SessionExtensions"/>,
/// the same code the desktop app runs, so the two cannot disagree about what a percentile is. What
/// this class does own is the mapping - which window, which run, which sequence a metric needs -
/// and that is what the tests are about.
/// </remarks>
public sealed class AnalysisService
{
    private readonly AnalysisSettings _settings;
    private readonly FrametimeStatisticProvider _provider;
    private readonly FrametimeAnalyzer _analyzer = new();

    /// <summary>Creates the service.</summary>
    /// <param name="settings">The analysis options the user configured.</param>
    public AnalysisService(AnalysisSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _provider = new FrametimeStatisticProvider(settings);
    }

    /// <summary>Analyses one capture.</summary>
    /// <param name="session">The parsed capture.</param>
    /// <param name="request">Which part of it, and which metrics.</param>
    public AnalysisDto Analyze(ISession session, AnalysisRequest request)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        var scoped = Scope(session, request.Run);
        var (start, end) = Window(scoped, request.StartSeconds, request.EndSeconds);

        var presents = scoped.GetFrametimePointsTimeWindow(start, end, _settings, request.OutlierMethod);
        var points = request.DisplayChanges ? DisplayChangePoints(scoped, start, end, request.OutlierMethod) : presents;
        var frametimes = Values(points);
        var presented = request.DisplayChanges ? Values(presents) : frametimes;

        return new AnalysisDto(
            Metrics: Metrics(scoped, request, start, end, frametimes, presented),
            FramePacing: Pacing(points, frametimes),
            PcLatency: Latency(scoped, start, end),
            LShape: LShape(frametimes, request.LShapeMetric),
            Distribution: Points(FrametimeDistributionLine.WithEmptyBins(Distribution(scoped, request, start, end))),
            Window: new AnalysisWindowDto(start, end, presented.Length, request.Run),
            Thresholds: new AnalysisThresholdsDto(
                _settings.StutteringFactor,
                _settings.StutteringThreshold,
                request.OutlierMethod.ToString(),
                _settings.IntervalAverageWindowTime),
            Percentiles: request.IncludeDetails ? Percentiles(frametimes) : null,
            Timings: request.IncludeDetails ? Timings(scoped, start, end, request.OutlierMethod) : null,
            InputLag: request.IncludeDetails ? InputLag(scoped, start, end) : null,
            Variances: request.IncludeDetails ? Variances(scoped, start, end, request.DisplayChanges) : null);
    }

    /// <summary>Returns the curves behind the chart.</summary>
    /// <param name="session">The parsed capture.</param>
    /// <param name="request">Which part of it, and which curves.</param>
    public SeriesResponse Series(ISession session, SeriesRequest request)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        var scoped = Scope(session, request.Run);
        var (start, end) = Window(scoped, request.StartSeconds, request.EndSeconds);
        var kinds = new HashSet<string>(
            request.Kinds ?? SeriesKinds.Default,
            StringComparer.OrdinalIgnoreCase);

        // Outliers are not removed here. Every column is indexed by the frame the time column
        // names, and dropping frames from one curve would misplace every point after the first.
        var points = scoped.GetFrametimePointsTimeWindow(start, end, _settings);
        var time = new double[points.Count];
        var frametimes = new double[points.Count];

        for (var i = 0; i < points.Count; i++)
        {
            time[i] = points[i].X;
            frametimes[i] = points[i].Y;
        }

        var inputLag = kinds.Contains(SeriesKinds.InputLag) ? InputLagPoints(scoped) : null;

        return new SeriesResponse(
            Time: time,
            Frametimes: kinds.Contains(SeriesKinds.Frametimes) ? frametimes : null,
            Fps: kinds.Contains(SeriesKinds.Fps) ? Fps(frametimes) : null,
            DisplayChange: kinds.Contains(SeriesKinds.DisplayChange)
                ? Aligned(scoped.GetDisplayChangeTimePointsTimeWindow(start, end, _settings), time)
                : null,
            PcLatency: kinds.Contains(SeriesKinds.PcLatency) ? Aligned(LatencyPoints(scoped, start, end), time) : null,
            Window: new AnalysisWindowDto(start, end, time.Length, request.Run),
            MovingAverage: kinds.Contains(SeriesKinds.MovingAverage) ? MovingAverage(frametimes) : null,
            InputLag: inputLag is null ? null : Aligned(inputLag.Value.Expected, time),
            InputLagLowerBound: inputLag is null ? null : Aligned(inputLag.Value.Lower, time),
            InputLagUpperBound: inputLag is null ? null : Aligned(inputLag.Value.Upper, time));
    }

    /// <summary>
    /// Restricts the capture to one run.
    /// </summary>
    /// <remarks>
    /// A view onto the same run rather than a copy of its data, so the extensions below see exactly
    /// what they see for a whole capture and there is no second selection path to keep in step.
    /// </remarks>
    private static ISession Scope(ISession session, int? run)
    {
        var runs = session.Runs ?? new List<ISessionRun>();

        if (run is null)
        {
            return session;
        }

        if (run.Value < 0 || run.Value >= runs.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(run),
                run,
                $"The capture has {runs.Count} run(s).");
        }

        return new Session
        {
            Hash = session.Hash,
            Info = session.Info,
            Runs = new List<ISessionRun> { runs[run.Value] },
        };
    }

    private static (double Start, double End) Window(ISession session, double? start, double? end)
    {
        var last = 0d;

        foreach (var run in session.Runs ?? new List<ISessionRun>())
        {
            if (run?.CaptureData?.TimeInSeconds is { Length: > 0 } times)
            {
                last = Math.Max(last, times[^1]);
            }
        }

        var first = Math.Max(start ?? 0d, 0d);

        // An end before the start is a window with nothing in it, not a reversed one: a caller that
        // typed the numbers means what it typed.
        return (first, Math.Max(end ?? last, first));
    }

    /// <summary>The frame times the display showed; nothing where a run has none, whose frames would be missing without a word.</summary>
    private IList<Point> DisplayChangePoints(ISession session, double start, double end, ERemoveOutlierMethod outliers) =>
        DisplayTimes.In(session) ? session.GetDisplayChangeTimePointsTimeWindow(start, end, _settings, outliers) : [];

    private IList<Point> Distribution(ISession session, AnalysisRequest request, double start, double end) =>
        !request.DisplayChanges ? session.GetFrametimeDistributionPoints(start, end, _settings, request.OutlierMethod)
        : DisplayTimes.In(session) ? session.GetDisplayTimeDistributionPoints(start, end, _settings, request.OutlierMethod)
        : [];

    private IReadOnlyList<MetricDto> Metrics(
        ISession session,
        AnalysisRequest request,
        double start,
        double end,
        IList<double> frametimes,
        IList<double> presented)
    {
        var wanted = request.Metrics ?? MetricCatalog.Default;
        var metrics = new List<MetricDto>(wanted.Count);
        IList<double>? gpuActive = null;

        foreach (var metric in wanted)
        {
            IList<double> sequence;

            if (MetricCatalog.Source(metric) == MetricSource.GpuActive)
            {
                // Read once, and only when something asks for it: another pass over every frame.
                gpuActive ??= GpuActive(session, start, end, request.OutlierMethod);
                sequence = gpuActive;
            }
            else
            {
                // How many frames the game made in a second is a question of its presents, whatever the display showed: 1.x's rule.
                sequence = metric == EMetric.Average ? presented : frametimes;
            }

            metrics.Add(Describe(metric, sequence));
        }

        return metrics;
    }

    /// <summary>One metric over frame rate and, beneath it, over frame times.</summary>
    private MetricDto Describe(EMetric metric, IList<double> sequence) =>
        sequence.Count == 0
            ? MetricCatalog.Describe(metric, null)
            : MetricCatalog.Describe(
                metric,
                _provider.GetFpsMetricValue(sequence, metric),
                FrametimeValue(sequence, MetricCatalog.FrametimeCounterpart(metric)));

    /// <summary>
    /// A frame time statistic, or nothing where the provider cannot compute one.
    /// </summary>
    /// <remarks>
    /// Unlike its frame rate twin, the provider's frame time path has no guard of its own: the
    /// adaptive standard deviation of a single frame divides by zero, and that is a missing number,
    /// not a failed analysis.
    /// </remarks>
    private double? FrametimeValue(IList<double> sequence, EMetric metric)
    {
        try
        {
            return _provider.GetFrametimeMetricValue(sequence, metric);
        }
        catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    private IReadOnlyList<MetricDto> Percentiles(IList<double> frametimes)
    {
        var bars = new List<MetricDto>(MetricCatalog.Percentiles.Count);

        foreach (var metric in MetricCatalog.Percentiles)
        {
            bars.Add(Describe(metric, frametimes));
        }

        return bars;
    }

    /// <summary>
    /// The GPU-busy and the animation error averages, as 1.x's statistics list computes them.
    /// </summary>
    /// <remarks>
    /// GPU-busy is read the way the GPU metrics read it, outlier method included; the animation
    /// error is averaged as magnitudes, because an error of -2 ms and one of +2 ms are both 2 ms
    /// off, not nothing.
    /// </remarks>
    private FrameTimingsDto Timings(ISession session, double start, double end, ERemoveOutlierMethod outliers)
    {
        var gpuActive = GpuActive(session, start, end, outliers);
        double? gpuBusy = gpuActive.Count == 0 ? null : FrametimeValue(gpuActive, EMetric.GpuActiveAverage);

        double? animationError = null;

        if (session.Runs is { Count: > 0 } runs && runs.All(run => run?.CaptureData?.AnimationError is { Length: > 0 }))
        {
            var magnitudes = session.GetAnimationErrorTimeWindow(start, end).Select(Math.Abs).ToList();

            animationError = magnitudes.Count == 0 ? null : FrametimeValue(magnitudes, EMetric.Average);
        }

        return new FrameTimingsDto(Clean(gpuBusy), Clean(animationError));
    }

    private static double? Clean(double? value) =>
        value is { } number && double.IsFinite(number) ? number : null;

    /// <summary>The input lag estimate averaged over the window, or nothing the capture cannot give.</summary>
    private static InputLagDto? InputLag(ISession session, double start, double end)
    {
        if (InputLagPoints(session) is not { } points)
        {
            return null;
        }

        static double[] Inside(IList<Point> values, double start, double end) =>
            [.. values.Where(point => point.X >= start && point.X <= end).Select(point => point.Y)];

        var expected = Inside(points.Expected, start, end);
        var lower = Inside(points.Lower, start, end);
        var upper = Inside(points.Upper, start, end);

        return expected.Length == 0 || lower.Length == 0 || upper.Length == 0
            ? null
            : new InputLagDto(expected.Average(), lower.Average(), upper.Average());
    }

    /// <summary>
    /// 1.x's input lag estimate, each value at the time of the frame it belongs to.
    /// </summary>
    /// <remarks>
    /// <c>SessionExtensions.CalculateInputLagTimes</c> returns one value per displayed frame, run
    /// after run, and skips the dropped ones; walking the frames in the same order puts each value
    /// back on its frame. The first displayed frame of a run has no frame before it to measure
    /// from, and its estimate is <c>NaN</c>: it is left out, which a chart draws as a gap.
    /// </remarks>
    private static (IList<Point> Expected, IList<Point> Lower, IList<Point> Upper)? InputLagPoints(ISession session)
    {
        if (!HasInputLagColumns(session))
        {
            return null;
        }

        var values = new[]
        {
            session.CalculateInputLagTimes(EInputLagType.Expected),
            session.CalculateInputLagTimes(EInputLagType.LowerBound),
            session.CalculateInputLagTimes(EInputLagType.UpperBound),
        };
        var points = new[] { new List<Point>(), new List<Point>(), new List<Point>() };
        var next = 0;

        foreach (var run in session.Runs)
        {
            var data = run.CaptureData;

            for (var i = 0; i < data.MsBetweenPresents.Length && next < values[0].Count; i++)
            {
                if (data.Dropped[i])
                {
                    continue;
                }

                for (var kind = 0; kind < values.Length; kind++)
                {
                    var value = values[kind][next];

                    if (double.IsFinite(value))
                    {
                        points[kind].Add(new Point(data.TimeInSeconds[i], value));
                    }
                }

                next++;
            }
        }

        return (points[0], points[1], points[2]);
    }

    /// <summary>
    /// Whether every run carries the columns the estimate is made of, and one of them a display time.
    /// </summary>
    /// <remarks>
    /// 1.x's calculation indexes them by frame and would throw on a capture whose columns are
    /// shorter than its frame times; a capture that never recorded a display time would give an
    /// estimate made of zeros.
    /// </remarks>
    private static bool HasInputLagColumns(ISession session) =>
        session.Runs is { Count: > 0 } runs &&
        runs.All(run => run?.CaptureData is { MsBetweenPresents: { Length: > 0 } presents } data &&
            data.TimeInSeconds?.Length >= presents.Length &&
            data.Dropped?.Length >= presents.Length &&
            data.MsUntilDisplayed?.Length >= presents.Length &&
            data.MsInPresentAPI?.Length >= presents.Length) &&
        runs.Any(run => run.CaptureData.MsUntilDisplayed.Any(value => value > 0));

    /// <summary>
    /// The groups <see cref="FrametimeStatisticProvider.GetVariancePercentages(IEnumerable{IList{double}})"/>
    /// sorts the differences into, in its order. It returns shares without saying of what.
    /// </summary>
    private static readonly (double From, double? To)[] VarianceGroups =
        [(0, 2), (2, 4), (4, 8), (8, 12), (12, null)];

    /// <summary>
    /// How far each frame time lies from the one before it, as 1.x's comparison groups them.
    /// </summary>
    /// <remarks>
    /// The runs are handed over one by one, so the step from the last frame of a run to the first of
    /// the next is no difference. Outliers are not removed, whatever the request says: taking a frame
    /// out would put its neighbours side by side and invent a difference nobody recorded.
    /// </remarks>
    private IReadOnlyList<VarianceShareDto>? Variances(ISession session, double start, double end, bool displayChanges)
    {
        var runs = (session.Runs ?? new List<ISessionRun>())
            .Select(run => FrametimesInside(run?.CaptureData, start, end, displayChanges))
            .ToList();

        if (runs.All(run => run.Count < 2))
        {
            return null;
        }

        var shares = _provider.GetVariancePercentages(runs);

        // Rounded again after the change of unit, which would write 0.0714 as 7.140000000000001.
        return [.. VarianceGroups.Select((group, at) =>
            new VarianceShareDto(group.From, group.To, Math.Round(shares[at] * 100, 2)))];
    }

    /// <summary>A run's frame times inside the window, without the ones 1.x leaves out as no frame time.</summary>
    private static IList<double> FrametimesInside(ISessionCaptureData? data, double start, double end, bool displayChanges)
    {
        var times = data?.TimeInSeconds ?? [];
        var values = (displayChanges ? data?.MsBetweenDisplayChange : data?.MsBetweenPresents) ?? [];
        var inside = new List<double>(Math.Min(times.Length, values.Length));

        for (var i = 0; i < times.Length && i < values.Length; i++)
        {
            if (times[i] >= start && times[i] <= end && values[i] > 0 && double.IsFinite(values[i]))
            {
                inside.Add(values[i]);
            }
        }

        return inside;
    }

    private IList<double> GpuActive(ISession session, double start, double end, ERemoveOutlierMethod outliers)
    {
        // A capture without these times is not an error; the metric simply has no value.
        if (session.Runs is null || session.Runs.Any(run => !FrameColumns.HasValues(run?.CaptureData?.GpuActive)))
        {
            return new List<double>();
        }

        return session.GetGpuActiveTimeTimeWindow(start, end, _settings, outliers);
    }

    private FramePacingDto Pacing(IList<Point> points, IList<double> frametimes)
    {
        if (frametimes.Count == 0)
        {
            return new FramePacingDto(0, 0, 0, 0, null);
        }

        // The shares as time: the provider returns percentages of the summed frame times, so the
        // same sum turns them back into the seconds it added up.
        var seconds = frametimes.Sum() / 1000d;

        var stutter = _provider.GetStutteringTimePercentage(frametimes, _settings.StutteringFactor);
        var lowFps = _provider.GetLowFPSTimePercentage(
            frametimes,
            _settings.StutteringFactor,
            _settings.StutteringThreshold);

        // The spikes are the very frames the stutter percentage is made of - same rule, same moving
        // average - so the count and the share can never tell different stories.
        var average = _provider.GetMovingAverage(frametimes);
        var count = 0;
        var worst = -1;

        for (var i = 0; i < average.Count && i < points.Count; i++)
        {
            if (frametimes[i] <= _settings.StutteringFactor * average[i])
            {
                continue;
            }

            count++;

            if (worst < 0 || points[i].Y > points[worst].Y)
            {
                worst = i;
            }
        }

        var smooth = 100d - (stutter + lowFps);

        return new FramePacingDto(
            SmoothPercent: smooth,
            StutterPercent: stutter,
            LowFpsPercent: lowFps,
            SpikeCount: count,
            WorstSpike: worst < 0 ? null : new SpikeDto(points[worst].X, points[worst].Y),
            SmoothSeconds: seconds * smooth / 100d,
            StutterSeconds: seconds * stutter / 100d,
            LowFpsSeconds: seconds * lowFps / 100d);
    }

    private PcLatencyDto? Latency(ISession session, double start, double end)
    {
        var points = LatencyPoints(session, start, end);

        if (points.Count == 0)
        {
            return null;
        }

        var values = Values(points);

        return new PcLatencyDto(
            AverageMs: values.Average(),
            P99Ms: _provider.GetPQuantileSequence(values, 0.99));
    }

    /// <summary>
    /// Latency for the frames inside the window.
    /// </summary>
    /// <remarks>
    /// Read from the capture data rather than through
    /// <c>SessionExtensions.GetPcLatencyPointTimeWindow</c>, which returns nothing unless every run
    /// also carries sensor data. Latency comes from PresentMon and sensor readings do not, so that
    /// guard would hide the latency of every capture recorded without hardware monitoring - and the
    /// record list, which reads the column directly, would promise a value this never delivers.
    /// </remarks>
    private static IList<Point> LatencyPoints(ISession session, double start, double end)
    {
        var points = new List<Point>();

        foreach (var run in session.Runs ?? new List<ISessionRun>())
        {
            var data = run?.CaptureData;

            if (data?.PcLatency is not { Length: > 0 } latency || data.TimeInSeconds is not { } times)
            {
                continue;
            }

            for (var i = 0; i < latency.Length && i < times.Length; i++)
            {
                if (times[i] >= start && times[i] <= end && latency[i] > 0 && !double.IsNaN(latency[i]))
                {
                    points.Add(new Point(times[i], latency[i]));
                }
            }
        }

        return points;
    }

    private IReadOnlyList<PointDto> LShape(IList<double> frametimes, ELShapeMetrics metric)
    {
        if (frametimes.Count == 0)
        {
            return [];
        }

        var sequence = metric == ELShapeMetrics.Frametimes ? frametimes : Fps(frametimes);
        var quantiles = _analyzer.GetLShapeQuantiles(metric);
        var curve = new List<PointDto>(quantiles.Length);

        foreach (var quantile in quantiles)
        {
            curve.Add(new PointDto(quantile, _provider.GetPQuantileSequence(sequence, quantile / 100)));
        }

        return curve;
    }

    /// <summary>
    /// The moving average 1.x's frame time chart draws, over the frames this series holds.
    /// </summary>
    /// <remarks>
    /// The same filter the stutter share is computed with. Over the series' frames - the whole run,
    /// as the chart asks - rather than the analysis window, so near the start of a narrower analysis
    /// range the line can differ from the average the analysis judged by, for as many frames as the
    /// filter is wide (about 26 at 7 ms).
    /// </remarks>
    private double[] MovingAverage(double[] frametimes) =>
        frametimes.Length == 0 ? [] : [.. _provider.GetMovingAverage(frametimes)];

    private static double[] Fps(IList<double> frametimes)
    {
        var fps = new double[frametimes.Count];

        for (var i = 0; i < frametimes.Count; i++)
        {
            fps[i] = 1000d / frametimes[i];
        }

        return fps;
    }

    private static double[] Values(IList<Point> points)
    {
        var values = new double[points.Count];

        for (var i = 0; i < points.Count; i++)
        {
            values[i] = points[i].Y;
        }

        return values;
    }

    private static IReadOnlyList<PointDto> Points(IList<Point> points)
    {
        var converted = new List<PointDto>(points.Count);

        foreach (var point in points)
        {
            converted.Add(new PointDto(point.X, point.Y));
        }

        return converted;
    }

    /// <summary>
    /// Puts a second curve on the frame index the time column already defines.
    /// </summary>
    /// <remarks>
    /// A column can be shorter than the frame times - a frame with no display change, a capture
    /// that started recording latency late - and it is the chart's x axis that decides where a
    /// value belongs. Missing entries are null rather than zero, which a chart draws as a gap
    /// instead of a drop to the floor.
    /// </remarks>
    private static double?[] Aligned(IList<Point> points, double[] time)
    {
        var byTime = new Dictionary<double, double>(points.Count);

        foreach (var point in points)
        {
            byTime[point.X] = point.Y;
        }

        var aligned = new double?[time.Length];

        for (var i = 0; i < time.Length; i++)
        {
            aligned[i] = byTime.TryGetValue(time[i], out var value) ? value : null;
        }

        return aligned;
    }
}
