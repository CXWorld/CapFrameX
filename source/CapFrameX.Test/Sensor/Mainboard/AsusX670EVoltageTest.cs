using System.Linq;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Motherboard;
using LibreHardwareMonitor.Hardware.Motherboard.Lpc;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Sensor.Mainboard
{
    /// <summary>
    /// The voltages of the ASUS X670E boards against measurements. LibreHardwareMonitor's tables doubled the core voltage of the ROG STRIX
    /// until 2026-12-31 and had it without a divider on the ProArt, so an import has to get past these values.
    /// </summary>
    [TestClass]
    public class AsusX670EVoltageTest
    {
        private const string Asus = "ASUSTeK COMPUTER INC.";
        private const string StrixE = "ROG STRIX X670E-E GAMING WIFI";
        private const string StrixF = "ROG STRIX X670E-F GAMING WIFI";

        /// <summary>
        /// The input beside what the processor asked for at the same moment (Ryzen 7 9800X3D, 2027-01-02). The board supplies what
        /// is lost on the way to the cores on top: nothing at idle, about 0.9 mV per ampere under load (the currents are those of
        /// a second run with the same loads). With a factor of 2 1.144 V read 2.29 V, without any the board would be a tenth below
        /// what is asked for at idle, where no current flows.
        /// </summary>
        [TestMethod]
        [DataRow(0.360f, 0.400f, 0f)]
        [DataRow(1.144f, 1.250f, 14f)]
        [DataRow(1.104f, 1.145f, 92f)]
        [DataRow(1.072f, 1.110f, 94f)]
        public void TheStrixX670EEFollowsWhatTheProcessorAsksFor(float input, float requested, float amperes)
        {
            var vcore = Voltage(StrixE, 0);

            Assert.AreEqual("Mainboard Vcore", vcore.Name);
            Assert.AreEqual(requested + (0.0009f * amperes), vcore.ToVoltage(input), 0.012f);
        }

        /// <summary>
        /// The values of AIDA64 in LibreHardwareMonitor's issue 1720, and the inputs in its register dump. Its "+3.3 V" is input 3.
        /// </summary>
        [TestMethod]
        [DataRow(0, "Mainboard Vcore", 1.000f, 1.110f)]
        [DataRow(1, "Mainboard +5V", 1.000f, 5.000f)]
        [DataRow(3, "Mainboard +3.3V", 1.664f, 3.328f)]
        [DataRow(4, "Mainboard +12V", 1.000f, 12.000f)]
        [DataRow(9, "Mainboard Voltage Termination", 1.664f, 3.328f)]
        public void TheStrixX670EFShowsWhatAida64Shows(int index, string name, float input, float volts)
        {
            var voltage = Voltage(StrixF, index);

            Assert.AreEqual(name, voltage.Name);
            Assert.AreEqual(volts, voltage.ToVoltage(input), 0.001f);
        }

        [TestMethod]
        [DataRow("ROG STRIX X670E-A GAMING WIFI")]
        [DataRow(StrixE)]
        [DataRow(StrixF)]
        [DataRow("ProArt X670E-CREATOR WIFI")]
        [DataRow("ROG CROSSHAIR X670E HERO")]
        public void TheCoreVoltageHasTheDividerOfTheBios(string product)
            => Assert.AreEqual(1.11f, Voltage(product, 0).ToVoltage(1), 0.001f);

        private static MainboardSensorDefinition Voltage(string product, int index)
        {
            var sensors = MainboardSensorCatalog.Create(new FakeSuperIO(Chip.NCT6799D), MainboardIdentity.Create(Asus, product), 0, 0, new MainboardSensorNames(), out bool isKnown);

            Assert.IsTrue(isKnown, product);
            return sensors.Single(sensor => sensor.Type == SensorType.Voltage && sensor.Index == index);
        }
    }
}
