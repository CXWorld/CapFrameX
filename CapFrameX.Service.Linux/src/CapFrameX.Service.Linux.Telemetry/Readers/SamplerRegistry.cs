using CapFrameX.Service.Linux.Telemetry.Readers.Cpu;
using CapFrameX.Service.Linux.Telemetry.Readers.Gpu;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers;

/// <summary>
/// The readings that need a memory: the CPU times of the previous read, the energy of the previous
/// read. Owned by the source for its whole life, so they survive a new discovery of the hardware.
/// </summary>
internal sealed class SamplerRegistry
{
    private readonly Dictionary<string, EnergyCounterSampler> _energy = new(StringComparer.Ordinal);

    /// <summary>The CPU loads, from <c>/proc/stat</c>.</summary>
    public ProcStatSampler ProcStat { get; } = new();

    /// <summary>What the slow files held at their last read.</summary>
    public KeptTexts Kept { get; } = new();

    /// <summary>The time the processes of this user spent on the engines of the graphics cards.</summary>
    public DrmClientSampler DrmClients { get; } = new();

    /// <summary>
    /// The power of an energy counter.
    /// </summary>
    /// <param name="sensorId">
    /// The sensor it serves. The key is the sensor and not the file: a hwmon directory is numbered
    /// anew with every boot and every driver reload, and the counter of a device must not be
    /// continued with the counter of whatever took its number.
    /// </param>
    /// <param name="path">The counter's file, in microjoules.</param>
    /// <param name="range">The value the counter wraps at, when the kernel names one.</param>
    public EnergyCounterSampler Energy(string sensorId, string path, long? range)
    {
        if (!_energy.TryGetValue(sensorId, out var sampler))
        {
            sampler = new EnergyCounterSampler();
            _energy.Add(sensorId, sampler);
        }

        sampler.Bind(path, range);

        return sampler;
    }
}
