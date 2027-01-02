using System;
using System.Collections.Generic;
using System.Linq;
using CapFrameX.Data;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Motherboard;
using LibreHardwareMonitor.Hardware.Motherboard.Lpc;
using LibreHardwareMonitor.Hardware.Motherboard.Lpc.EC;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Sensor.Mainboard
{
    [TestClass]
    public class MainboardSensorCatalogTest
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public void AKnownGigabyteBoardHasTheNamesOfItsTable()
        {
            var sensors = Create(new FakeSuperIO(Chip.IT8689E), "Gigabyte Technology Co., Ltd.", "B650E AORUS MASTER", out bool isKnown);

            Assert.IsTrue(isKnown);
            Assert.IsTrue(sensors.All(sensor => sensor.Origin == MainboardSensorOrigin.Board));
            AssertHas(sensors, SensorType.Temperature, "Mainboard VRM");
            AssertHas(sensors, SensorType.Fan, "Mainboard CPU Fan");
            var rail = AssertHas(sensors, SensorType.Voltage, "Mainboard +12V");
            Assert.AreEqual(12f, rail.ToVoltage(2f), 0.1f, "The table has the divider.");
        }

        [TestMethod]
        public void AnUnknownBoardGetsEstimatesFromItsPlatform()
        {
            var chip = new FakeSuperIO(Chip.NCT6799D, 0)
                .With(0, "PECI_0", SuperIoSourceKind.Processor)
                .With(1, "CPUTIN", SuperIoSourceKind.ProcessorSocket)
                .With(2, "SYSTIN", SuperIoSourceKind.Board)
                .With(3, "AUXTIN0", SuperIoSourceKind.Thermistor)
                .With(5, "AUXTIN2", SuperIoSourceKind.Thermistor, 118)
                .With(23, "VIRTUAL_TEMP", SuperIoSourceKind.Internal);

            var asus = Create(chip, "ASUSTeK COMPUTER INC.", "PRIME B850-TEST WIFI", out bool isKnown);

            Assert.IsFalse(isKnown);
            Assert.AreEqual(MainboardSensorOrigin.Chip, AssertHas(asus, SensorType.Temperature, "Mainboard CPU").Origin);
            Assert.AreEqual(1, AssertHas(asus, SensorType.Temperature, "Mainboard VRM (est.)").Index, "ASUS has the VRM on CPUTIN on AM5.");
            AssertHas(asus, SensorType.Temperature, "Mainboard System (est.)");
            Assert.AreEqual(MainboardSensorOrigin.Unnamed, AssertHas(asus, SensorType.Temperature, "Mainboard AUXTIN0").Origin);
            Assert.AreEqual(4, asus.Count(sensor => sensor.Type == SensorType.Temperature), "An open input and a virtual value are no sensors.");
            AssertHas(asus, SensorType.Fan, "Mainboard CPU Fan (est.)");

            var asrock = Create(chip, "ASRock", "B450 Test Pro", out _);
            Assert.IsFalse(asrock.Any(sensor => sensor.Name.StartsWith("Mainboard VRM") && sensor.Index == 1), "Another maker, another wiring.");
        }

        [TestMethod]
        public void AnUnknownBoardShowsOnlyVoltagesTheChipKnows()
        {
            var sensors = Create(new FakeSuperIO(Chip.NCT6799D), "ASRock", "B850 Test WiFi", out _)
                .Where(sensor => sensor.Type == SensorType.Voltage).ToArray();

            AssertHas(sensors, SensorType.Voltage, "Mainboard +3.3V");
            AssertHas(sensors, SensorType.Voltage, "Mainboard CMOS Battery");
            Assert.IsFalse(sensors.Any(sensor => sensor.Name.Contains("12V") || sensor.Name.Contains("Voltage")));
        }

        [TestMethod]
        public void TheLayoutOfMsiIsNotTakenForOtherMakers()
        {
            // The tables' default for the NCT668X is MSI's firmware. On other boards the chip tells the sources.
            FakeSuperIO CreateChip() => new FakeSuperIO(Chip.NCT6686D, 0)
                .With(0, "AMD TSI", SuperIoSourceKind.Processor)
                .With(2, "Thermistor 3", SuperIoSourceKind.Thermistor);

            var asrock = Create(CreateChip(), "ASRock", "B650E Test WiFi", out _);
            AssertHas(asrock, SensorType.Temperature, "Mainboard CPU");
            AssertHas(asrock, SensorType.Temperature, "Mainboard Thermistor 3");
            Assert.IsFalse(asrock.Any(sensor => sensor.Name.Contains("VRM")));
            Assert.IsFalse(asrock.Any(sensor => sensor.Type == SensorType.Voltage), "The dividers are unknown.");

            var msi = Create(CreateChip(), "Micro-Star International Co., Ltd.", "MAG TEST (MS-0000)", out _);
            AssertHas(msi, SensorType.Temperature, "Mainboard VRM");
            AssertHas(msi, SensorType.Voltage, "Mainboard +12V");
        }

        /// <summary>
        /// The tables send the NCT6683D to the layout of the NCT67xx, while the chip is read as an NCT668X: its first input is
        /// +12 V, and boards of MSI showed "Mainboard Vcore" with 12.1 V.
        /// </summary>
        [TestMethod]
        public void AnNct6683DHasNoVoltagesWithNamesOfAnotherLayout()
        {
            var sensors = Create(new FakeSuperIO(Chip.NCT6683D), "Micro-Star International Co., Ltd.", "B550 TEST (MS-0000)", out _);

            Assert.IsFalse(sensors.Any(sensor => sensor.Type == SensorType.Voltage), string.Join(", ", sensors.Select(sensor => sensor.Name)));
        }

        /// <summary>
        /// Boards put a divider in front of these inputs or not. An ASUS Z790-A showed 0.52 V for the termination, half of
        /// what it is, and a Z790 Apex Encore 1.248 V for the core instead of 1.385 V.
        /// </summary>
        [TestMethod]
        public void AnUnknownBoardDoesNotShowTheTerminationAndTheCoreVoltage()
        {
            foreach (var chip in new[] { Chip.NCT6798D, Chip.NCT6799D, Chip.NCT6701D })
            {
                var sensors = Create(new FakeSuperIO(chip), "ASUSTeK COMPUTER INC.", "ROG STRIX Z790-TEST", out bool isKnown);
                Assert.IsFalse(isKnown);
                Assert.IsFalse(sensors.Any(sensor => sensor.Name.Contains("Termination") || sensor.Name.Contains("Vcore")), chip.ToString());
                AssertHas(sensors, SensorType.Voltage, "Mainboard +3.3V");
            }
        }

        /// <summary>
        /// All ASUS boards of the tables have the same dividers in front of these two, on every platform.
        /// </summary>
        [TestMethod]
        [DataRow("ROG STRIX Z790-TEST", Chip.NCT6798D)]
        [DataRow("PRIME B850-TEST WIFI", Chip.NCT6799D)]
        [DataRow("PRIME Z890-TEST", Chip.NCT6701D)]
        [DataRow("SOMETHING NEW", Chip.NCT6799D)]
        public void AnUnknownAsusBoardHasTheVoltagesOfThePowerSupply(string product, object chipType)
        {
            var chip = new FakeSuperIO((Chip)chipType);
            chip.Voltages[1] = 1.008f;
            chip.Voltages[4] = 1.008f;

            var sensors = Create(chip, "ASUSTeK COMPUTER INC.", product, out bool isKnown);

            Assert.IsFalse(isKnown);
            var rail = AssertHas(sensors, SensorType.Voltage, "Mainboard +12V (est.)");
            Assert.AreEqual(4, rail.Index);
            Assert.AreEqual(12.096f, rail.ToVoltage(1.008f), 0.001f);
            Assert.AreEqual(MainboardSensorOrigin.Estimate, rail.Origin);
            StringAssert.EndsWith(rail.Evidence, "all boards");
            rail = AssertHas(sensors, SensorType.Voltage, "Mainboard +5V (est.)");
            Assert.AreEqual(1, rail.Index);
            Assert.AreEqual(5.04f, rail.ToVoltage(1.008f), 0.001f);
        }

        // With another divider the value is off at once. The ROG Zenith II Extreme has a factor of 7 for +12 V: 1.71 V.
        [TestMethod]
        [DataRow(1.71f, 1f)]
        [DataRow(1f, 1.67f)]
        [DataRow(0.85f, 0f)]
        [DataRow(null, null)]
        public void AVoltageFarFromThatOfThePowerSupplyIsNotListed(float? twelve, float? five)
        {
            var chip = new FakeSuperIO(Chip.NCT6798D);
            chip.Voltages[4] = twelve;
            chip.Voltages[1] = five;

            var sensors = Create(chip, "ASUSTeK COMPUTER INC.", "ROG STRIX Z790-TEST", out _);

            Assert.AreEqual(twelve == 1f, sensors.Any(sensor => sensor.Name.Contains("+12V")));
            Assert.AreEqual(five == 1f, sensors.Any(sensor => sensor.Name.Contains("+5V")));
        }

        // The tables have the divider of the board, or that there is none.
        [TestMethod]
        [DataRow("TUF GAMING B760M-PLUS WIFI D4", 1.11f)]
        [DataRow("ROG MAXIMUS Z790 DARK HERO", 1f)]
        public void AKnownBoardShowsItsCoreVoltage(string product, float factor)
        {
            var sensors = Create(new FakeSuperIO(Chip.NCT6798D), "ASUSTeK COMPUTER INC.", product, out bool isKnown);

            Assert.IsTrue(isKnown);
            Assert.AreEqual(factor, AssertHas(sensors, SensorType.Voltage, "Mainboard Vcore").ToVoltage(1), 0.001f);
        }

        /// <summary>
        /// The tables name the inputs 21 and 22 "CPU" on some boards: the version of the BIOS decides which one has the processor.
        /// </summary>
        [TestMethod]
        [DataRow(21, 22)]
        [DataRow(22, 21)]
        public void OnlyTheInputTheBiosUsesIsTheProcessor(int used, int unused)
        {
            var chip = new FakeSuperIO(Chip.NCT6701D);
            chip.Temperatures[unused] = null;

            var sensors = Create(chip, "ASUSTeK COMPUTER INC.", "PRIME X870-P", out bool isKnown);

            Assert.IsTrue(isKnown);
            Assert.AreEqual(used, AssertHas(sensors, SensorType.Temperature, "Mainboard CPU").Index);
            Assert.IsFalse(sensors.Any(sensor => sensor.Name == "Mainboard CPU #2"));
        }

        // These chips measure behind dividers of their own firmware.
        [TestMethod]
        public void AnUnknownBoardWithTheFirmwareOfMsiKeepsItsCoreVoltage()
            => AssertHas(Create(new FakeSuperIO(Chip.NCT6687D), "Micro-Star International Co., Ltd.", "MAG TEST (MS-0000)", out _), SensorType.Voltage, "Mainboard Vcore");

        [TestMethod]
        [DataRow("ASUSTeK COMPUTER INC.", "ROG STRIX Z790-TEST", Chip.NCT6798D, 8)]
        [DataRow("Micro-Star International Co., Ltd.", "MAG TEST (MS-0000)", Chip.NCT6687D, 13)]
        [DataRow("Gigabyte Technology Co., Ltd.", "B650E AORUS MASTER", Chip.IT8689E, 1)]
        public void AVoltageTheChipDoesNotMeasureIsNoSensor(string maker, string product, object chipType, int input)
        {
            var chip = new FakeSuperIO((Chip)chipType);
            string name = Create(chip, maker, product, out _).Single(sensor => sensor.Type == SensorType.Voltage && sensor.Index == input).Name;
            chip.Voltages[input] = null;
            Assert.IsTrue(Create(chip, maker, product, out _).Any(sensor => sensor.Type == SensorType.Voltage && sensor.Index == input),
                "0 V has no value either, as that of a graphics unit at rest. The choice of the user must not depend on it.");

            chip.VoltagesNotMeasured.Add(input);
            var sensors = Create(chip, maker, product, out _);
            Assert.IsFalse(sensors.Any(sensor => sensor.Type == SensorType.Voltage && sensor.Index == input), $"'{name}' would never have a value.");
            Assert.IsTrue(sensors.Any(sensor => sensor.Type == SensorType.Voltage));
        }

        /// <summary>
        /// A fan can stand still at the start, and boards of ASRock have no names for the headers of this chip.
        /// </summary>
        [TestMethod]
        public void AFanAtRestStaysInTheList()
        {
            var chip = new FakeSuperIO(Chip.NCT6686D);
            chip.Fans[2] = 0;
            AssertHas(Create(chip, "ASRock", "B650E Test WiFi", out _), SensorType.Fan, "Mainboard Fan #3");
        }

        /// <summary>
        /// Every board of the tables on every chip: the rules CapFrameX relies on hold for each sensor.
        /// </summary>
        [TestMethod]
        [DataRow(Chip.IT8689E)]
        [DataRow(Chip.IT87952E)]
        [DataRow(Chip.NCT6798D)]
        [DataRow(Chip.NCT6701D)]
        [DataRow(Chip.NCT6686D)]
        [DataRow(Chip.NCT6687D)]
        [DataRow(Chip.NCT6687DR)]
        [DataRow(Chip.IT8720F)]
        [DataRow(Chip.F71889ED)]
        [DataRow(Chip.NCT6776F)]
        [DataRow(Chip.W83667HGB)]
        public void EveryBoardHasUniqueNumberedNames(object chipType)
        {
            var chip = new FakeSuperIO((Chip)chipType);
            var makers = new[] { Manufacturer.ASRock, Manufacturer.ASUS, Manufacturer.Gigabyte, Manufacturer.MSI, Manufacturer.Biostar, Manufacturer.EVGA };
            var comparer = new SortKeyComparer();
            int boards = 0;
            var names = new Dictionary<string, int>();

            foreach (var maker in makers)
            {
                var standard = MainboardSensorCatalog.GetInputs(chip, maker, Model.Unknown, 0);
                foreach (var model in Enum.GetValues<Model>())
                {
                    if (MainboardSensorCatalog.GetInputs(chip, maker, model, 0).SequenceEqual(standard))
                        continue;

                    boards++;
                    var sensors = MainboardSensorCatalog.Create(chip, new MainboardIdentity(maker, model, model.ToString()), 0, 0, new MainboardSensorNames(), out _);
                    foreach (var sensor in sensors)
                        names[$"{sensor.Type}: {sensor.Name}"] = names.GetValueOrDefault($"{sensor.Type}: {sensor.Name}") + 1;
                    CheckRules(sensors.Select(sensor => (sensor.Type, sensor.Name, sensor.SortKey)).ToArray(), $"{maker} {model}");
                    Assert.IsTrue(sensors.Zip(sensors.Skip(1)).All(pair => comparer.Compare(pair.First.SortKey, pair.Second.SortKey) < 0), $"{maker} {model}: not in order");
                }
            }

            // To look through after an import of new tables.
            TestContext.WriteLine($"{chip.Chip}, {boards} boards: " + string.Join(" | ", names.OrderBy(name => name.Key).Select(name => $"{name.Key} ({name.Value})")));
            Assert.IsTrue(boards > 0 || chip.Chip == Chip.W83667HGB, "The tables have boards with this chip.");
        }

        [TestMethod]
        public void EveryEmbeddedControllerFollowsTheRules()
        {
            int boards = 0;
            foreach (var model in Enum.GetValues<Model>())
            {
                var names = new MainboardSensorNames();
                var sensors = EmbeddedController.GetSources(model)
                    .Select((source, index) => (source.Type, Unified: MainboardSensorNames.Unify(source.Type, source.Name), Index: index))
                    .Select(source => (source.Type, names.Claim(source.Type, source.Unified, false), MainboardSensorNames.SortKey(source.Type, source.Unified, 1, source.Index)))
                    .ToArray();
                if (sensors.Length == 0)
                    continue;

                boards++;
                CheckRules(sensors, model.ToString());
            }

            Assert.IsTrue(boards >= 50, $"Only {boards} boards.");
        }

        [TestMethod]
        [DataRow(SensorType.Temperature, "VRM MOS", "VRM")]
        [DataRow(SensorType.Temperature, "MOS", "VRM")]
        [DataRow(SensorType.Temperature, "VSoC MOS", "VRM SoC")]
        [DataRow(SensorType.Temperature, "Motherboard", "System")]
        [DataRow(SensorType.Temperature, "System #2", "System #2")]
        [DataRow(SensorType.Temperature, "System1", "System #1")]
        [DataRow(SensorType.Temperature, "PCH", "Chipset")]
        [DataRow(SensorType.Temperature, "CPU Core", "CPU")]
        [DataRow(SensorType.Temperature, "CPU Package", "CPU Package")]
        [DataRow(SensorType.Temperature, "T_Sensor", "T Sensor")]
        [DataRow(SensorType.Temperature, "M2 #1", "M.2 #1")]
        [DataRow(SensorType.Temperature, "PCIe x16 #1", "PCIe x16 #1")]
        [DataRow(SensorType.Fan, "Chassis #1", "Chassis Fan #1")]
        [DataRow(SensorType.Fan, "CPU1", "CPU Fan #1")]
        [DataRow(SensorType.Fan, "MOS", "MOS Fan")]
        [DataRow(SensorType.Fan, "Chassis Fan 2", "Chassis Fan #2")]
        [DataRow(SensorType.Fan, "CPU_OPT", "CPU Optional Fan")]
        [DataRow(SensorType.Fan, "CPU Optional fan", "CPU Optional Fan")]
        [DataRow(SensorType.Fan, "Waterpump", "Water Pump")]
        [DataRow(SensorType.Fan, "System Fan #5 / Pump", "System Fan #5 / Pump")]
        [DataRow(SensorType.Voltage, "VCore", "Vcore")]
        [DataRow(SensorType.Voltage, "+3.3V", "+3.3V")]
        public void NamesOfTheTablesAreUnified(object type, string name, string unified)
            => Assert.AreEqual(unified, MainboardSensorNames.Unify((SensorType)type, name));

        [TestMethod]
        public void WhatMattersMostComesFirst()
        {
            var order = new[]
            {
                (SensorType.Temperature, "System #1"), (SensorType.Temperature, "System #2"), (SensorType.Temperature, "VRM"), (SensorType.Temperature, "Chipset"),
                (SensorType.Temperature, "CPU"), (SensorType.Temperature, "PCIe x16 #1"), (SensorType.Temperature, "T Sensor"), (SensorType.Temperature, "Water In"),
                (SensorType.Temperature, "AUXTIN1"), (SensorType.Temperature, "Temperature #4"),
                (SensorType.Fan, "CPU Fan"), (SensorType.Fan, "CPU Optional Fan"), (SensorType.Fan, "AIO Pump"), (SensorType.Fan, "System Fan #1"),
                (SensorType.Fan, "System Fan #5 / Pump"), (SensorType.Fan, "Fan #7"),
                (SensorType.Flow, "Water Flow"),
                (SensorType.Voltage, "+12V"), (SensorType.Voltage, "+5V"), (SensorType.Voltage, "+3.3V"), (SensorType.Voltage, "Vcore"), (SensorType.Voltage, "DIMM"),
                (SensorType.Voltage, "CMOS Battery")
            };
            var keys = order.Select(entry => MainboardSensorNames.SortKey(entry.Item1, entry.Item2, 0, 5)).ToArray();

            CollectionAssert.AreEqual(keys, keys.OrderBy(key => key, new SortKeyComparer()).ToArray(), string.Join(" ", keys));
        }

        [TestMethod]
        public void AnEstimateThatBecomesATableEntryKeepsItsPlace()
        {
            var names = new MainboardSensorNames();
            Assert.AreEqual("Mainboard VRM (est.)", names.Claim(SensorType.Temperature, "VRM", true));
            Assert.AreEqual("Mainboard VRM #2", names.Claim(SensorType.Temperature, "VRM", false), "Names stay unique without the note.");
            Assert.AreEqual("Mainboard VRM", names.Claim(SensorType.Voltage, "VRM", false), "Another type has its own names.");
        }

        private static void CheckRules(IReadOnlyCollection<(SensorType Type, string Name, string SortKey)> sensors, string board)
        {
            foreach (var sensor in sensors)
            {
                Assert.IsTrue(sensor.Name.StartsWith("Mainboard ") && sensor.Name.Trim() == sensor.Name && !sensor.Name.Contains("  "), $"{board}: '{sensor.Name}'");
                Assert.IsTrue(sensor.SortKey.Split('_').Length == 5 && sensor.SortKey.Split('_').All(part => int.TryParse(part, out _)), $"{board}: {sensor.SortKey}");
                Assert.AreNotEqual(SensorType.Control, sensor.Type, board);
            }

            var twice = sensors.GroupBy(sensor => (sensor.Type, sensor.Name)).FirstOrDefault(group => group.Count() > 1);
            Assert.IsNull(twice, $"{board}: {twice?.Key} twice");
            Assert.AreEqual(sensors.Count, sensors.Select(sensor => sensor.SortKey).Distinct().Count(), $"{board}: sort keys");
        }

        private static IReadOnlyList<MainboardSensorDefinition> Create(ISuperIO chip, string manufacturer, string product, out bool isKnown)
            => MainboardSensorCatalog.Create(chip, MainboardIdentity.Create(manufacturer, product), 0, 0, new MainboardSensorNames(), out isKnown);

        private static MainboardSensorDefinition AssertHas(IEnumerable<MainboardSensorDefinition> sensors, SensorType type, string name)
            => sensors.FirstOrDefault(sensor => sensor.Type == type && sensor.Name == name)
                ?? throw new AssertFailedException($"No {type} '{name}', only: {string.Join(", ", sensors.Select(sensor => sensor.Name))}");
    }
}
