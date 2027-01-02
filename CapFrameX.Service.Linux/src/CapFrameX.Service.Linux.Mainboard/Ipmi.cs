using CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc;

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard;

/// <summary>
/// The management controller of a server board, which the tables ask for its own list of sensors. The hardware library asks it through WMI; on Linux
/// nothing makes one, so this is only the type the tables name.
/// </summary>
internal abstract class Ipmi : ISuperIO
{
    public Chip Chip => Chip.IPMI;

    public abstract float?[] Voltages { get; }

    public abstract float?[] Temperatures { get; }

    public abstract float?[] Fans { get; }

    public abstract IEnumerable<Temperature> GetTemperatures();

    public abstract IEnumerable<Fan> GetFans();

    public abstract IEnumerable<Voltage> GetVoltages();

    public abstract IEnumerable<Control> GetControls();

    public abstract SuperIoSource GetTemperatureSource(int index);

    public abstract bool Update(SuperIoReadings readings);

    public abstract string GetReport();

    public abstract void Close();
}
