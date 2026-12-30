using System.Linq;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Motherboard;
using LibreHardwareMonitor.Hardware.Motherboard.Lpc;
using LibreHardwareMonitor.Hardware.Motherboard.Lpc.EC;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Sensor.Mainboard
{
    /// <summary>
    /// The boards users reported beside the tables of LibreHardwareMonitor.
    /// </summary>
    [TestClass]
    public class MainboardAdditionsTest
    {
        private const string Asus = "ASUSTeK COMPUTER INC.";
        private const string ApexEncore = "ROG MAXIMUS Z790 APEX ENCORE";

        [TestMethod]
        public void EveryEntryIsNeededAndPointsToSensorsThatExist()
        {
            foreach (var addition in MainboardAdditions.All)
            {
                Assert.AreEqual(Model.Unknown, Identification.GetModel(addition.ProductName),
                    $"The tables have {addition.ProductName} now: compare them with the entry in MainboardAdditions and remove it.");
                Assert.HasCount(1, MainboardAdditions.All.Where(other => other.ProductName == addition.ProductName));

                var known = EmbeddedController.GetSources(addition.ControllerOf).Select(source => source.Name).ToArray();
                foreach (string sensor in addition.ControllerSensors)
                    Assert.Contains(sensor, known, $"{addition.ControllerOf} has no {sensor}.");
            }
        }

        // Issue 541: he misses the VRM temperature, and T_Sensor is in his water loop.
        [TestMethod]
        public void TheApexEncoreHasTheVrmAndTheTSensorOfItsController()
        {
            var sources = EmbeddedController.GetSources(MainboardIdentity.Create(Asus, ApexEncore));

            CollectionAssert.AreEquivalent(new[] { "VRM", "T Sensor" }, sources.Select(source => source.Name).ToArray(), "HWiNFO shows no water sensors on this board.");
            Assert.AreEqual(0x0033, sources.Single(source => source.Name == "VRM").Register);
            Assert.AreEqual(0x0109, sources.Single(source => source.Name == "T Sensor").Register);
        }

        // Looking for a controller writes to it.
        [TestMethod]
        [DataRow("ROG STRIX Z790-A GAMING WIFI D4")]
        [DataRow("ROG MAXIMUS Z790 APEX")]
        [DataRow("")]
        public void TheControllerOfAnyOtherUnknownBoardStaysUnknown(string product)
        {
            var identity = MainboardIdentity.Create(Asus, product);

            Assert.IsNull(MainboardAdditions.Find(identity));
            Assert.IsEmpty(EmbeddedController.GetSources(identity));
        }

        [TestMethod]
        public void ABoardOfTheTablesKeepsItsController()
        {
            var identity = MainboardIdentity.Create(Asus, "ROG MAXIMUS Z790 HERO");

            Assert.AreEqual(Model.ROG_MAXIMUS_Z790_HERO, identity.Model);
            Assert.HasCount(EmbeddedController.GetSources(Model.ROG_MAXIMUS_Z790_HERO).Count, EmbeddedController.GetSources(identity));
        }

        // The pump at W_PUMP+ was "Fan #6", and he took the empty header "AIO Pump" for it.
        [TestMethod]
        [DataRow(ApexEncore, "Mainboard Water Pump (est.)")]
        [DataRow("rog maximus z790 apex encore ", "Mainboard Water Pump (est.)")]
        [DataRow("ROG STRIX Z790-A GAMING WIFI D4", "Mainboard Fan #6")]
        public void ThePumpHeaderHasItsNameOnTheReportedBoardOnly(string product, string name)
        {
            var sensors = MainboardSensorCatalog.Create(new FakeSuperIO(Chip.NCT6798D), MainboardIdentity.Create(Asus, product), 0, 0, new MainboardSensorNames(), out bool isKnown);

            Assert.IsFalse(isKnown);
            Assert.AreEqual(name, sensors.Single(sensor => sensor.Type == SensorType.Fan && sensor.Index == 5).Name);
            Assert.AreEqual("Mainboard AIO Pump (est.)", sensors.Single(sensor => sensor.Type == SensorType.Fan && sensor.Index == 6).Name);
        }

        // "TSENSOR" looked like the header T_Sensor and showed 21 instead of 29 °C.
        [TestMethod]
        public void ThePinOfTheChipIsNotNamedLikeTheHeaderOfTheBoard()
        {
            var chip = new FakeSuperIO(Chip.NCT6798D, 0).With(8, "TSENSOR", SuperIoSourceKind.Thermistor, 21);

            var sensors = MainboardSensorCatalog.Create(chip, MainboardIdentity.Create(Asus, ApexEncore), 0, 0, new MainboardSensorNames(), out _);

            Assert.AreEqual("Mainboard Thermistor", sensors.Single(sensor => sensor.Type == SensorType.Temperature).Name);
        }
    }
}
