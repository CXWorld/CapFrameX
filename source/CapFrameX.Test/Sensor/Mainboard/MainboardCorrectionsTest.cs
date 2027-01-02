using System.Collections.Generic;
using System.Linq;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Motherboard;
using LibreHardwareMonitor.Hardware.Motherboard.Lpc;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Sensor.Mainboard
{
    /// <summary>
    /// The voltages the tables of LibreHardwareMonitor have wrong.
    /// </summary>
    [TestClass]
    public class MainboardCorrectionsTest
    {
        private const string Asus = "ASUSTeK COMPUTER INC.";
        private const string StrixE = "ROG STRIX X670E-E GAMING WIFI";
        private const string StrixF = "ROG STRIX X670E-F GAMING WIFI";

        [TestMethod]
        public void EveryCorrectionIsStillNeeded()
        {
            foreach (var correction in MainboardCorrections.All)
            {
                MainboardSensorTables.GetBoardSpecificConfiguration(new FakeSuperIO(correction.Chip), Manufacturer.ASUS, correction.Model, 0,
                    out IList<Voltage> voltages, out _, out _, out _);

                var table = voltages.FirstOrDefault(voltage => voltage.Index == correction.Index);
                Assert.IsNotNull(table, $"The tables do not list input {correction.Index} of {correction.Model}: the correction does nothing.");
                Assert.AreNotEqual(1 + (correction.Ri / correction.Rf), 1 + (table.Ri / table.Rf), 0.005f,
                    $"The tables have input {correction.Index} of {correction.Model} right now: remove it from MainboardCorrections.");
                Assert.HasCount(1, MainboardCorrections.All.Where(other => (other.Model, other.Chip, other.Index) == (correction.Model, correction.Chip, correction.Index)));
            }
        }

        /// <summary>
        /// The input beside what the processor asked for at the same moment (Ryzen 7 9800X3D, 2027-01-02). The board supplies what
        /// is lost on the way to the cores on top: nothing at idle, about 0.9 mV per ampere under load (the currents are those of
        /// a second run with the same loads). With the factor 2 of the tables 1.144 V read 2.29 V, without any the board would
        /// be a tenth below what is asked for at idle, where no current flows.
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

        // The ROG Crosshair needs no correction: its table had the divider already.
        [TestMethod]
        [DataRow("ROG STRIX X670E-A GAMING WIFI")]
        [DataRow(StrixE)]
        [DataRow(StrixF)]
        [DataRow("ProArt X670E-CREATOR WIFI")]
        [DataRow("ROG CROSSHAIR X670E HERO")]
        public void TheCoreVoltageHasTheDividerOfTheBios(string product)
            => Assert.AreEqual(1.11f, Voltage(product, 0).ToVoltage(1), 0.001f);

        // A correction is for the chip it was found on. The same number is another pin on others.
        [TestMethod]
        public void AnotherChipKeepsItsTable()
        {
            Assert.IsNull(MainboardCorrections.Find(Model.ROG_STRIX_X670E_E_GAMING_WIFI, Chip.NCT6798D, 0));
            Assert.IsNull(MainboardCorrections.Find(Model.ROG_CROSSHAIR_X670E_HERO, Chip.NCT6799D, 0));
            Assert.IsNull(MainboardCorrections.Find(Model.Unknown, Chip.NCT6799D, 0));
        }

        private static MainboardSensorDefinition Voltage(string product, int index)
        {
            var sensors = MainboardSensorCatalog.Create(new FakeSuperIO(Chip.NCT6799D), MainboardIdentity.Create(Asus, product), 0, 0, new MainboardSensorNames(), out bool isKnown);

            Assert.IsTrue(isKnown, product);
            return sensors.Single(sensor => sensor.Type == SensorType.Voltage && sensor.Index == index);
        }
    }
}
