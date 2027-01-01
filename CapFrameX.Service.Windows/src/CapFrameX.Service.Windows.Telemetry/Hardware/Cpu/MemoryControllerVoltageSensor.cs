using System.Collections.Generic;
using CapFrameX.Service.Monitoring.Contracts;
using CapFrameX.Service.Monitoring.PawnIo;

namespace CapFrameX.Service.Monitoring.Hardware.Cpu;

/// <summary>
/// A supply voltage of the memory controller in an Intel processor: "CPU System Agent" or "CPU VDDQ TX".
/// </summary>
/// <remarks>
/// Both come from registers of the processor (see <see cref="IntelImc"/>), so they need no table of the mainboard.
/// They are the voltages the processor asks for. What the board measures is a sensor of the mainboard. VDD2, the third
/// voltage of memory overclocking, has no such register: the board supplies it.
/// </remarks>
internal sealed class MemoryControllerVoltageSensor
{
    private delegate bool ReadVoltage(out float volts);

    private readonly ReadVoltage _read;

    private MemoryControllerVoltageSensor(Sensor sensor, ReadVoltage read)
    {
        Sensor = sensor;
        _read = read;
    }

    public Sensor Sensor { get; }

    /// <summary>
    /// The voltages this processor reports now. One it does not report is no sensor.
    /// </summary>
    /// <param name="imc">The registers of the memory controller.</param>
    /// <param name="firstIndex">The first free index among the voltages of the processor.</param>
    /// <param name="hardware">The processor.</param>
    /// <param name="settings">The settings of the sensors.</param>
    public static MemoryControllerVoltageSensor[] Create(IntelImc imc, int firstIndex, Hardware hardware, ISettings settings)
    {
        var sensors = new List<MemoryControllerVoltageSensor>();

        // The names are part of the stable identifiers: never rename. Each keeps its index without the other one.
        Add("CPU System Agent", 0, imc.ReadSystemAgentVoltage);
        Add("CPU VDDQ TX", 1, imc.ReadVddqTxVoltage);
        return sensors.ToArray();

        void Add(string name, int position, ReadVoltage read)
        {
            if (!read(out _))
                return;

            var sensor = new Sensor(name, firstIndex + position, SensorType.Voltage, hardware, settings)
            { PresentationSortKey = $"4_2_{position}" };
            sensors.Add(new MemoryControllerVoltageSensor(sensor, read));
        }
    }

    public void Update(ISensorConfig sensorConfig)
    {
        if (SensorPolling.ShouldEvaluate(sensorConfig, Sensor))
            Sensor.Value = _read(out float volts) ? volts : null;
    }
}
