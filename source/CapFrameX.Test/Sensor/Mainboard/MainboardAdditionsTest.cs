using System.Collections.Generic;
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
        private const string StrixD4 = "ROG STRIX Z790-A GAMING WIFI D4";
        private const string Maxsun = "MS Terminator B760M GKD5";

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
                foreach (string sensor in addition.ControllerEstimates)
                    Assert.Contains(sensor, addition.ControllerSensors);
                Assert.HasCount(addition.Inputs.Count, addition.Inputs.Select(input => (input.Type, input.Index)).Distinct());
            }
        }

        // Issue 541: he misses the VRM temperature, and T_Sensor is in his water loop. The board has headers for the others,
        // with nothing connected yet.
        [TestMethod]
        public void TheApexEncoreHasTheSensorsOfItsController()
        {
            var identity = MainboardIdentity.Create(Asus, ApexEncore);
            var sources = EmbeddedController.GetSources(identity);

            CollectionAssert.AreEqual(new[] { ("VRM", 0x0033), ("T Sensor", 0x0109), ("Water In", 0x0100), ("Water Out", 0x0101), ("Water Flow", 0x00BC), ("CPU Optional Fan", 0x00B0) },
                sources.Select(source => (source.Name, (int)source.Register)).ToArray());
            CollectionAssert.AreEqual(new[] { "VRM", "T Sensor" }, sources.Select(source => source.Name).Where(name => !MainboardAdditions.Find(identity).IsEstimate(name)).ToArray());
        }

        // Looking for a controller writes to it. Other boards have names that begin like a reported one.
        [TestMethod]
        [DataRow("ROG STRIX Z790-A GAMING WIFI")]
        [DataRow("ROG STRIX Z790-A GAMING WIFI II")]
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
        [DataRow(ApexEncore, "Mainboard Water Pump")]
        [DataRow("rog maximus z790 apex encore ", "Mainboard Water Pump")]
        [DataRow("ROG STRIX Z790-TEST", "Mainboard Fan #6")]
        [DataRow(StrixD4, "Mainboard Fan #6")]
        public void ThePumpHeaderHasItsNameOnTheReportedBoardOnly(string product, string name)
        {
            var sensors = MainboardSensorCatalog.Create(new FakeSuperIO(Chip.NCT6798D), MainboardIdentity.Create(Asus, product), 0, 0, new MainboardSensorNames(), out bool isKnown);

            Assert.IsFalse(isKnown);
            Assert.AreEqual(name, sensors.Single(sensor => sensor.Type == SensorType.Fan && sensor.Index == 5).Name);
            Assert.AreEqual("Mainboard AIO Pump (est.)", sensors.Single(sensor => sensor.Type == SensorType.Fan && sensor.Index == 6).Name);
        }

        /// <summary>
        /// The inputs of his log of 2026-12-29 and what HWiNFO showed on the board: Vcore 1.350 to 1.385 V, Chassis1 2441 to
        /// 2542 RPM, Chassis2 2323 to 2364, Extra Flow Fan 4153 to 4340, W_PUMP+ 4873 to 4945. The expected voltages are
        /// values HWiNFO showed as current, minimum or maximum.
        /// </summary>
        [TestMethod]
        public void TheApexEncoreShowsWhatHwinfoShows()
        {
            var chip = new SimulatedNct6798D()
                .Temperature(0x073, 0x100, 16, 45).Temperature(0x075, 0x200, 2, 34).Temperature(0x077, 0x300, 1, 28)
                .Fan(0, 2528).Fan(1, 0).Fan(2, 2347).Fan(3, 4313).Fan(4, 0).Fan(5, 4873).Fan(6, 0)
                .Voltage(0, 1.2321).Voltage(1, 1.0081).Voltage(2, 1.7041).Voltage(3, 1.6481).Voltage(4, 1.0081).Voltage(5, 1.1041)
                .Voltage(6, 0.0561).Voltage(7, 1.6961).Voltage(9, 0.5201).Voltage(10, 0.6481).Voltage(11, 0.5441).Voltage(12, 1.0481)
                .Voltage(13, 0.6241).Voltage(14, 0.9121).Voltage(15, 0.9681);
            var board = MainboardSensorDemandTest.CreateBoard(chip, null, Asus, ApexEncore);
            foreach (var hardware in board.SubHardware)
                hardware.Update();

            var sensors = board.SubHardware.SelectMany(hardware => hardware.Sensors).ToDictionary(sensor => (sensor.SensorType, sensor.Name), sensor => sensor.Value);

            foreach (var (name, volts) in new[]
            {
                ("Vcore", 1.368f), ("+5V", 5.040f), ("AVCC", 3.408f), ("+3.3V", 3.296f), ("+12V", 12.096f), ("IVR Atom L2 Cluster #1", 1.104f),
                ("+3V Standby", 3.392f), ("CPU Termination", 1.040f), ("IMC VDD", 1.439f), ("CPU L2", 1.088f), ("PCH", 1.048f),
                ("CPU System Agent", 1.248f), ("CPU Input Auxiliary", 1.824f)
            })
                Assert.AreEqual(volts, sensors[(SensorType.Voltage, "Mainboard " + name)].Value, 0.001f, name);
            Assert.AreEqual(13, sensors.Keys.Count(key => key.SensorType == SensorType.Voltage), "VIN4 and VIN9 have no meaning, the monitor of the battery is off.");

            Assert.AreEqual(28f, sensors[(SensorType.Temperature, "Mainboard System")]);
            Assert.AreEqual(2528f, sensors[(SensorType.Fan, "Mainboard Chassis Fan #1")].Value, 5f);
            Assert.AreEqual(2347f, sensors[(SensorType.Fan, "Mainboard Chassis Fan #2")].Value, 5f);
            Assert.AreEqual(4313f, sensors[(SensorType.Fan, "Mainboard Extra Flow Fan")].Value, 10f);
            Assert.AreEqual(4873f, sensors[(SensorType.Fan, "Mainboard Water Pump")].Value, 10f);

            // Nothing is connected to these headers, so nobody could compare them.
            Assert.IsTrue(sensors.ContainsKey((SensorType.Fan, "Mainboard CPU Fan (est.)")));
            Assert.IsTrue(sensors.ContainsKey((SensorType.Fan, "Mainboard AIO Pump (est.)")));
        }

        /// <summary>
        /// The inputs of a log of 2026-12-29. HWiNFO showed the steps of 8 mV times 1.11 as Vcore, 1.190 to 1.243 V, and the
        /// other expected values as they are, except CPU L2, which moves with the load in steps of 16 mV.
        /// </summary>
        [TestMethod]
        public void TheStrixZ790AShowsWhatHwinfoShows()
        {
            var chip = new SimulatedNct6798D()
                .Temperature(0x073, 0x100, 16, 46).Temperature(0x075, 0x200, 2, 39).Temperature(0x077, 0x300, 1, 36)
                .Fan(0, 0).Fan(1, 2360).Fan(2, 661).Fan(3, 0).Fan(4, 649).Fan(5, 0).Fan(6, 0)
                .Voltage(0, 1.1121).Voltage(1, 1.0001).Voltage(2, 1.7041).Voltage(3, 1.6481).Voltage(4, 0.9921).Voltage(5, 0.6401)
                .Voltage(6, 0.0321).Voltage(7, 1.7041).Voltage(9, 0.5201).Voltage(10, 0.5281).Voltage(11, 0.3441).Voltage(12, 1.0561)
                .Voltage(13, 0.5041).Voltage(14, 0.8961).Voltage(15, 0.8161);
            var board = MainboardSensorDemandTest.CreateBoard(chip, null, Asus, StrixD4);
            foreach (var hardware in board.SubHardware)
                hardware.Update();

            var sensors = board.SubHardware.SelectMany(hardware => hardware.Sensors).ToDictionary(sensor => (sensor.SensorType, sensor.Name), sensor => sensor.Value);

            foreach (var (name, volts) in new[]
            {
                ("Vcore", 1.234f), ("+5V", 5.000f), ("AVCC", 3.408f), ("+3.3V", 3.296f), ("+12V", 11.904f), ("+3V Standby", 3.408f),
                ("CPU Termination", 1.040f), ("DRAM", 1.172f), ("CPU L2", 0.688f), ("CPU System Agent", 1.008f), ("CPU Input Auxiliary", 1.792f)
            })
                Assert.AreEqual(volts, sensors[(SensorType.Voltage, "Mainboard " + name)].Value, 0.001f, name);
            Assert.AreEqual(11, sensors.Keys.Count(key => key.SensorType == SensorType.Voltage), "HWiNFO has no meaning for the inputs 5, 6, 12 and 15 either, and the battery is not simulated.");

            Assert.AreEqual(36f, sensors[(SensorType.Temperature, "Mainboard System")]);
            Assert.AreEqual(2360f, sensors[(SensorType.Fan, "Mainboard CPU Fan")].Value, 5f);
            Assert.AreEqual(661f, sensors[(SensorType.Fan, "Mainboard Chassis Fan #2")].Value, 2f);
            Assert.AreEqual(649f, sensors[(SensorType.Fan, "Mainboard Chassis Fan #4")].Value, 2f);

            // Nothing is connected to these headers, so nobody could compare them.
            Assert.IsTrue(sensors.ContainsKey((SensorType.Fan, "Mainboard Chassis Fan #1 (est.)")));
            Assert.IsTrue(sensors.ContainsKey((SensorType.Fan, "Mainboard AIO Pump (est.)")));
        }

        /// <summary>
        /// The inputs of his log of 2027-01-01 and what AIDA64 showed on the board: CPU auxiliary 1.800 V, +3.3 V standby
        /// 3.360 V, PCH 1.056 V, VDD2 1.408 V, processor 959 RPM, chassis 1062 RPM. Nobody has compared them in CapFrameX yet.
        /// </summary>
        [TestMethod]
        public void TheMaxsunB760MShowsVdd2AsAida64Does()
        {
            var sensors = ReadMaxsun(Maxsun);

            foreach (var (name, volts) in new[]
            {
                ("CPU VDD2 (est.)", 1.408f), ("CPU Input Auxiliary (est.)", 1.800f), ("PCH (est.)", 1.056f),
                ("AVCC", 3.376f), ("+3.3V", 3.296f), ("+3V Standby", 3.360f)
            })
                Assert.AreEqual(volts, sensors[(SensorType.Voltage, "Mainboard " + name)].Value, 0.001f, name);
            Assert.AreEqual(6, sensors.Keys.Count(key => key.SensorType == SensorType.Voltage), "The divider of the core voltage is not known, and the monitor of the battery is off.");

            Assert.AreEqual(1070f, sensors[(SensorType.Fan, "Mainboard Chassis Fan #1 (est.)")].Value, 2f);
            Assert.AreEqual(1003f, sensors[(SensorType.Fan, "Mainboard CPU Fan (est.)")].Value, 2f);

            CollectionAssert.AreEquivalent(new[] { "Mainboard CPU", "Mainboard CPU Socket (est.)", "Mainboard AUXTIN3" },
                sensors.Keys.Where(key => key.SensorType == SensorType.Temperature).Select(key => key.Name).ToArray(), "SYSTIN is open.");
        }

        // VDD2 is at another input elsewhere, as on the Apex Encore.
        [TestMethod]
        [DataRow("MS Terminator B760M D4")]
        [DataRow("MS Terminator Z790M GKD5")]
        public void AnotherBoardOfMaxsunHasNoVdd2(string product)
        {
            Assert.IsFalse(ReadMaxsun(product).Keys.Any(key => key.Name.Contains("VDD2") || key.Name.Contains("Auxiliary")));
        }

        private static Dictionary<(SensorType SensorType, string Name), float?> ReadMaxsun(string product)
        {
            var chip = new SimulatedNct6798D(0x2A)
                .Temperature(0x073, 0x100, 16, 38).Temperature(0x075, 0x200, 2, 36).Temperature(0x077, 0x300, 1, 120).Temperature(0x4A0, 0xB00, 6, 35)
                .Fan(0, 1070).Fan(1, 1003).Fan(2, 0).Fan(3, 0).Fan(4, 0).Fan(5, 0).Fan(6, 0)
                .Voltage(0, 0.6241).Voltage(1, 1.8001).Voltage(2, 1.6881).Voltage(3, 1.6481).Voltage(4, 1.4081).Voltage(5, 0.1521)
                .Voltage(6, 0.1281).Voltage(7, 1.6801).Voltage(9, 0.5281).Voltage(10, 0.0721).Voltage(11, 0.0561).Voltage(12, 1.0561)
                .Voltage(13, 0.1441).Voltage(14, 0.8241).Voltage(15, 0.1361);
            var board = MainboardSensorDemandTest.CreateBoard(chip, null, "MAXSUN", product);
            foreach (var hardware in board.SubHardware)
                hardware.Update();

            return board.SubHardware.SelectMany(hardware => hardware.Sensors).ToDictionary(sensor => (sensor.SensorType, sensor.Name), sensor => sensor.Value);
        }

        // Its registers are not known, and reading them writes to the controller.
        [TestMethod]
        public void TheControllerOfTheStrixZ790AIsNotRead()
        {
            var identity = MainboardIdentity.Create(Asus, StrixD4);

            Assert.IsNotNull(MainboardAdditions.Find(identity));
            Assert.IsEmpty(EmbeddedController.GetSources(identity));
            Assert.IsNull(EmbeddedController.Create(identity, new MainboardSensorNames(), 1, null, null));
        }

        [TestMethod]
        public void AnOpenInputOfAReportedBoardIsNoSensor()
        {
            var chip = new FakeSuperIO(Chip.NCT6798D);
            chip.Temperatures[2] = 0;
            chip.Fans[3] = null;

            var sensors = MainboardSensorCatalog.Create(chip, MainboardIdentity.Create(Asus, ApexEncore), 0, 0, new MainboardSensorNames(), out _);

            Assert.IsFalse(sensors.Any(sensor => sensor.Type == SensorType.Temperature && sensor.Index == 2));
            Assert.IsFalse(sensors.Any(sensor => sensor.Type == SensorType.Fan && sensor.Index == 3));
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
