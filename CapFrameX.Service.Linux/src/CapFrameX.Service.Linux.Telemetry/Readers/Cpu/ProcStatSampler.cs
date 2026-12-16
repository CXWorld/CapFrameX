using System.Globalization;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Cpu;

/// <summary>
/// The load of every logical CPU, from the times <c>/proc/stat</c> counts.
/// </summary>
/// <remarks>
/// <para>
/// Each <c>cpuN</c> line holds the time the CPU spent as user, nice, system, idle, iowait, irq,
/// softirq and steal since boot, in ticks of 1/100 s (Documentation/filesystems/proc.rst, 1.7).
/// A load is the share of the time between two reads that was neither idle nor iowait, so the
/// first read has none. The guest columns are part of user and nice and are not added again.
/// </para>
/// <para>
/// The file is read once per pass for every CPU, and the previous times are those of the previous
/// read whatever it asked for, so the loads of a read all cover the same interval. Two reads within
/// one tick have nothing to tell apart; the second repeats the first's loads.
/// </para>
/// </remarks>
internal sealed class ProcStatSampler
{
    /// <summary>The file.</summary>
    public const string Path = "/proc/stat";

    private Dictionary<int, CpuTimes>? _previous;
    private CpuLoads? _loads;

    /// <summary>The loads since the previous read, or <c>null</c> when this is the first or the file cannot be read.</summary>
    public CpuLoads? Sample(ReadPass pass) => pass.Once(this, Compute);

    /// <summary>The logical CPUs the file lists; for a machine whose topology sysfs does not describe.</summary>
    public static IReadOnlyList<int> ListCpus(string? text) => text is null ? [] : [.. Parse(text).Keys.Order()];

    private CpuLoads? Compute(ReadPass pass)
    {
        if (pass.Text(Path) is not { } text)
        {
            return null;
        }

        var current = Parse(text);

        if (current.Count == 0)
        {
            return null;
        }

        if (_previous is not { } previous)
        {
            _previous = current;

            return null;
        }

        var shares = new Dictionary<int, CpuShare>(current.Count);
        var advanced = false;

        foreach (var (cpu, now) in current)
        {
            if (!previous.TryGetValue(cpu, out var before))
            {
                continue;
            }

            var total = now.Total - before.Total;

            if (total > 0)
            {
                var idle = Math.Clamp(now.Idle - before.Idle, 0, total);
                shares[cpu] = new CpuShare(total - idle, total);
                advanced = true;
            }
            else if (_loads?.Share(cpu) is { } standing)
            {
                // This CPU counted no tick while others did; what it read last still stands.
                shares[cpu] = standing;
            }
        }

        if (!advanced)
        {
            return _loads;
        }

        _previous = current;
        _loads = new CpuLoads(shares);

        return _loads;
    }

    private static Dictionary<int, CpuTimes> Parse(string text)
    {
        var times = new Dictionary<int, CpuTimes>();

        foreach (var line in text.Split('\n'))
        {
            if (!line.StartsWith("cpu", StringComparison.Ordinal))
            {
                // The CPU lines come first; the interrupt counters after them are long.
                if (times.Count > 0)
                {
                    break;
                }

                continue;
            }

            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            // "cpu" alone is the sum over all CPUs; a package's total is summed from its own CPUs.
            if (fields.Length < 5
                || !int.TryParse(fields[0].AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var cpu))
            {
                continue;
            }

            long total = 0;
            long idle = 0;
            var valid = true;

            // user nice system idle iowait irq softirq steal - and no further: guest time is in user.
            for (var index = 1; index < fields.Length && index <= 8; index++)
            {
                if (!long.TryParse(fields[index], NumberStyles.None, CultureInfo.InvariantCulture, out var value))
                {
                    valid = false;

                    break;
                }

                total += value;

                if (index is 4 or 5)
                {
                    idle += value;
                }
            }

            if (valid)
            {
                times[cpu] = new CpuTimes(idle, total);
            }
        }

        return times;
    }

    private readonly record struct CpuTimes(long Idle, long Total);
}

/// <summary>The busy and the whole time of one CPU between two reads, in ticks.</summary>
internal readonly record struct CpuShare(long Busy, long Total);

/// <summary>The loads of the logical CPUs over one interval.</summary>
internal sealed class CpuLoads(IReadOnlyDictionary<int, CpuShare> shares)
{
    /// <summary>What one CPU did in the interval, if it was counted.</summary>
    public CpuShare? Share(int cpu) => shares.TryGetValue(cpu, out var share) ? share : null;

    /// <summary>The load of one logical CPU in percent.</summary>
    public double? Load(int cpu) => shares.TryGetValue(cpu, out var share) ? Percent(share.Busy, share.Total) : null;

    /// <summary>The load of several CPUs together: their busy time over their whole time.</summary>
    public double? Total(IReadOnlyList<int> cpus)
    {
        long busy = 0;
        long total = 0;

        foreach (var cpu in cpus)
        {
            if (shares.TryGetValue(cpu, out var share))
            {
                busy += share.Busy;
                total += share.Total;
            }
        }

        return total > 0 ? Percent(busy, total) : null;
    }

    /// <summary>The load of the busiest of several CPUs.</summary>
    public double? Max(IReadOnlyList<int> cpus) => Numbers.Max(cpus.Select(Load));

    private static double? Percent(long busy, long total) => Numbers.Round(100d * busy / total, 2);
}
