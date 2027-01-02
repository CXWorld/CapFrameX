using System.Collections.Generic;
using LibreHardwareMonitor.Hardware.Motherboard.Lpc;

namespace CapFrameX.Test.Sensor.Mainboard
{
    /// <summary>
    /// A chip with fixed readings and the number of inputs the real one has.
    /// </summary>
    internal sealed class FakeSuperIO : ISuperIO
    {
        private readonly Dictionary<int, SuperIoSource> _sources = new();

        public FakeSuperIO(Chip chip, float temperature = 40)
        {
            Chip = chip;
            string name = chip.ToString();
            bool isNct668X = name.StartsWith("NCT668");
            int temperatures = chip == Chip.NCT6687DR ? 7 : isNct668X ? 11 : name.StartsWith("NCT") ? 28 : chip is Chip.IT8792E or Chip.IT87952E ? 3 : 6;
            int fans = chip == Chip.NCT6687DR ? 16 : isNct668X ? 17 : name.StartsWith("NCT") ? 7 : chip is Chip.IT8792E or Chip.IT87952E ? 3 : 6;
            Temperatures = Filled(temperatures, temperature);
            Fans = Filled(fans, 900);
            Voltages = Filled(chip is Chip.NCT6683D or Chip.NCT6686D ? 30 : isNct668X ? 14 : name.StartsWith("NCT") ? 16 : 10, 1);
        }

        public Chip Chip { get; }

        public float?[] Voltages { get; }

        public float?[] Temperatures { get; }

        public float?[] Fans { get; }

        public List<SuperIoReadings> Reads { get; } = new();

        public FakeSuperIO With(int temperatureInput, string source, SuperIoSourceKind kind, float? value = 40)
        {
            _sources[temperatureInput] = new SuperIoSource(source, kind);
            Temperatures[temperatureInput] = value;
            return this;
        }

        public HashSet<int> VoltagesNotMeasured { get; } = new();

        public bool IsVoltageMeasured(int index) => !VoltagesNotMeasured.Contains(index);

        public SuperIoSource GetTemperatureSource(int index) => _sources.GetValueOrDefault(index);

        /// <summary>Another program holds the bus: nothing is read.</summary>
        public bool IsBusy { get; set; }

        public bool Update(SuperIoReadings readings)
        {
            if (IsBusy)
                return false;

            Reads.Add(readings);
            return true;
        }

        public string GetReport() => string.Empty;

        public void Close() { }

        private static float?[] Filled(int length, float value)
        {
            var values = new float?[length];
            System.Array.Fill(values, value);
            return values;
        }
    }
}
