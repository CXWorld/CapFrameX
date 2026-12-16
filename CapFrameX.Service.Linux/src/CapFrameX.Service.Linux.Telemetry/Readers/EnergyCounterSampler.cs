using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers;

/// <summary>
/// Power from an energy counter: the energy since the previous read over the time since then.
/// </summary>
/// <remarks>
/// <para>
/// The kernel publishes energy where the hardware counts energy - the RAPL domains under
/// <c>/sys/class/powercap</c> as <c>energy_uj</c>, Intel graphics cards as hwmon
/// <c>energyN_input</c>, both in microjoules - and leaves the division to the reader. So the first
/// read has no value, and a value is the mean power over the interval between two reads, which is
/// also what the Windows source reports for the same counters.
/// </para>
/// <para>
/// A RAPL counter wraps: it is a 32-bit register in units of some microjoules, and at 200 W it is
/// through its range in less than an hour. <c>max_energy_range_uj</c> beside it is the range, and
/// a counter that reads less than before is taken to have wrapped once. Without a range, and for
/// a drop no single wrap explains - the driver was reloaded, the machine slept - the sample is
/// dropped and the next one starts over.
/// </para>
/// </remarks>
internal sealed class EnergyCounterSampler
{
    /// <summary>Below this two reads are one moment; the earlier value stands.</summary>
    private static readonly TimeSpan ShortestInterval = TimeSpan.FromMilliseconds(1);

    private string _path = string.Empty;
    private long? _range;
    private bool _hasPrevious;
    private long _energy;
    private long _timestamp;
    private double? _power;

    /// <summary>Points the sampler at the counter's file as the current discovery found it.</summary>
    public void Bind(string path, long? range)
    {
        _path = path;
        _range = range is > 0 ? range : null;
    }

    /// <summary>The power in watts since the previous read, or <c>null</c> when there is none to compare with.</summary>
    public double? Sample(ReadPass pass) => pass.Once(this, Compute);

    private double? Compute(ReadPass pass)
    {
        if (pass.Integer(_path) is not { } energy)
        {
            // The baseline stays: the next read that works yields the mean over the gap.
            return null;
        }

        var now = pass.Timestamp();

        if (!_hasPrevious)
        {
            _hasPrevious = true;
            _energy = energy;
            _timestamp = now;

            return null;
        }

        var elapsed = pass.Elapsed(_timestamp, now);

        if (elapsed < ShortestInterval)
        {
            return _power;
        }

        var consumed = energy - _energy;

        if (consumed < 0)
        {
            consumed = _range is { } range && _energy <= range ? consumed + range : -1;
        }

        _energy = energy;
        _timestamp = now;
        _power = consumed < 0 ? null : Numbers.Round(consumed / 1_000_000d / elapsed.TotalSeconds, 3);

        return _power;
    }
}
