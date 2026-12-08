using CapFrameX.Statistics.NetStandard.Contracts;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// The FPS metrics of one live window, computed from one sorted copy of its valid frame times.
/// </summary>
/// <remarks>
/// A port of CapFrameX 1.x's <c>OnlineFpsWindow</c>: the values equal
/// <c>FrametimeStatisticProvider.GetFpsMetricValue</c> on the same frames to the bit, because the
/// quantile is MathNet's R-8 on the same order statistics and the averages run over the frame times
/// in window order, as the provider sums them. One copy and one sort serve every metric.
/// </remarks>
public sealed class OnlineFpsWindow
{
    private readonly List<double> _ordered = [];
    private double[] _sortedFrametimes = [];
    private double[] _sortedFps = [];

    /// <summary>How many valid frame times are loaded.</summary>
    public int Count => _ordered.Count;

    /// <summary>The metrics this window answers.</summary>
    /// <param name="metric">A metric.</param>
    public static bool Supports(EMetric metric) => metric is EMetric.Average or EMetric.P1 or EMetric.P0dot1
        or EMetric.P0dot2 or EMetric.OnePercentLowAverage or EMetric.ZerodotOnePercentLowAverage
        or EMetric.ZerodotTwoPercentLowAverage;

    /// <summary>Takes the valid frame times (positive and finite) of the window, in order.</summary>
    /// <param name="timings">The frame times.</param>
    public void Load(IEnumerable<double> timings)
    {
        _ordered.Clear();

        foreach (var timing in timings)
        {
            if (timing > 0 && double.IsFinite(timing))
            {
                _ordered.Add(timing);
            }
        }

        var count = _ordered.Count;

        if (_sortedFrametimes.Length < count)
        {
            var capacity = Math.Max(count, _sortedFrametimes.Length * 2);
            _sortedFrametimes = new double[capacity];
            _sortedFps = new double[capacity];
        }

        _ordered.CopyTo(_sortedFrametimes, 0);
        Array.Sort(_sortedFrametimes, 0, count);

        // 1000 / frame time falls as the frame time rises: the frame rates in ascending order are
        // the frame times in descending order, each divided as the provider divides them.
        for (var i = 0; i < count; i++)
        {
            _sortedFps[i] = 1000.0 / _sortedFrametimes[count - 1 - i];
        }
    }

    /// <summary>The metric for the loaded frame times, rounded as the provider rounds; NaN without any.</summary>
    /// <param name="metric">The metric.</param>
    /// <param name="roundingDigits">Decimal places, the analysis setting.</param>
    public double Get(EMetric metric, int roundingDigits)
    {
        if (Count == 0)
        {
            return double.NaN;
        }

        try
        {
            var value = metric switch
            {
                EMetric.Average => Count * 1000 / _ordered.Sum(),
                EMetric.P1 => Quantile(_sortedFps, Count, 0.01),
                EMetric.P0dot2 => Quantile(_sortedFps, Count, 0.002),
                EMetric.P0dot1 => Quantile(_sortedFps, Count, 0.001),
                EMetric.OnePercentLowAverage => 1000 / HighAverage(1 - 0.01),
                EMetric.ZerodotTwoPercentLowAverage => 1000 / HighAverage(1 - 0.002),
                EMetric.ZerodotOnePercentLowAverage => 1000 / HighAverage(1 - 0.001),
                _ => double.NaN,
            };

            return Math.Round(value, roundingDigits, MidpointRounding.AwayFromZero);
        }
        catch (ArgumentOutOfRangeException)
        {
            // As the provider: an invalid rounding setting reads as no value.
            return double.NaN;
        }
    }

    // The average of the frame times at or above their tau-quantile, in window order, as
    // FrametimeStatisticProvider.GetPercentageHighAverageSequence computes it.
    private double HighAverage(double tau)
    {
        var quantile = Quantile(_sortedFrametimes, Count, tau);

        return _ordered.Where(element => element >= quantile).Average();
    }

    /// <summary>MathNet's R-8 quantile on data sorted in ascending order.</summary>
    internal static double Quantile(double[] sorted, int count, double tau)
    {
        if (tau < 0d || tau > 1d || count == 0)
        {
            return double.NaN;
        }

        var h = ((count + (1d / 3d)) * tau) + (1d / 3d);
        var hf = (int)h;

        if (hf <= 0 || tau == 0d)
        {
            return sorted[0];
        }

        if (hf >= count || tau == 1d)
        {
            return sorted[count - 1];
        }

        var a = sorted[hf - 1];
        var b = sorted[hf];

        return a + ((h - hf) * (b - a));
    }
}
