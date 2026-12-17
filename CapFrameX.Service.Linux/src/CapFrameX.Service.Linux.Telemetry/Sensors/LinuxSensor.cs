using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Linux.Telemetry.Sensors;

/// <summary>
/// One sensor the source offers: what the catalogue says about it, and how it is read.
/// </summary>
/// <remarks>
/// The reading is a function of a <see cref="ReadPass"/> and nothing else, so a sensor touches
/// exactly the files its function asks the pass for. That is also the seam for a reader that has no
/// files: one over NVML would hand in a function that asks the library instead.
/// </remarks>
internal sealed class LinuxSensor
{
    private readonly Func<ReadPass, double?> _read;

    private LinuxSensor(SensorDescriptor descriptor, Func<ReadPass, double?> read)
    {
        Descriptor = descriptor;
        _read = read;
    }

    /// <summary>The sensor as the catalogue lists it.</summary>
    public SensorDescriptor Descriptor { get; }

    /// <summary>
    /// The value now, or <c>null</c> when there is none: the file is gone, the driver answered with
    /// an error, the text is not a number, or a difference has nothing to be the difference to yet.
    /// Never throws.
    /// </summary>
    public double? Read(ReadPass pass)
    {
        try
        {
            return _read(pass) is { } value && double.IsFinite(value) ? value : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Describes a sensor.</summary>
    /// <param name="hardware">The hardware it belongs to.</param>
    /// <param name="kind">What it measures.</param>
    /// <param name="index">Its number among the hardware's sensors of that kind; the last part of its id.</param>
    /// <param name="name">Its name; where Windows has a counterpart, that one's name.</param>
    /// <param name="read">Reads it.</param>
    /// <param name="topology">Where a per-core or per-thread CPU reading sits.</param>
    /// <param name="wellKnown">
    /// Whether the name is one this source chose, so the rules by name apply. A name that is a
    /// driver's label is not: a mainboard chip that calls a channel "CPU Package" does not make it
    /// the processor's package temperature.
    /// </param>
    /// <param name="interval">
    /// How long one read of it stands, for a sensor that is read at most that often whatever it is
    /// asked at (<see cref="ReadIntervals"/>); the read function has to keep to it itself.
    /// </param>
    public static LinuxSensor Create(
        HardwareInfo hardware,
        SensorKind kind,
        int index,
        string name,
        Func<ReadPass, double?> read,
        CpuTopology? topology = null,
        bool wellKnown = true,
        TimeSpan? interval = null)
    {
        var type = LinuxSensorRules.TypeName(kind);

        var descriptor = new SensorDescriptor(
            $"{hardware.Id}/{type}/{index}",
            name,
            hardware.Name,
            LinuxSensorRules.Unit(kind),
            wellKnown ? LinuxSensorRules.MetricKey(hardware, kind, name, topology) : null,
            interval)
        {
            HardwareId = hardware.Id,
            HardwareKind = hardware.Kind,
            Type = type,
            LoggedByDefault = wellKnown && LinuxSensorRules.IsLoggedByDefault(hardware, kind, name),
            Topology = topology,
        };

        return new LinuxSensor(descriptor, read);
    }
}
