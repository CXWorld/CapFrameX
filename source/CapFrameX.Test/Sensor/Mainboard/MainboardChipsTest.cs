using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using CapFrameX.Sensor;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Motherboard;
using LibreHardwareMonitor.Hardware.Motherboard.Lpc;
using LibreHardwareMonitor.KernelDriver;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.Sensor.Mainboard
{
    /// <summary>
    /// Boards with chips of ITE and the NCT668X of Nuvoton, from the detection to the value: found, named, converted, read
    /// only by the groups in use and otherwise left as the firmware set them. The NCT6798D is in <see cref="MainboardSensorDemandTest"/>.
    /// </summary>
    [TestClass]
    public class MainboardChipsTest
    {
        private string _directory;
        private SensorConfig _config;
        private Motherboard _board;
        private long _now = 1000;

        [TestInitialize]
        public void Setup()
        {
            _directory = Path.Combine(Path.GetTempPath(), "CapFrameX-MainboardChips-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _config = new SensorConfig(_directory);
        }

        [TestCleanup]
        public void Cleanup() => Directory.Delete(_directory, true);

        /// <summary>
        /// Gigabyte's AM5 boards hide the second chip behind a bridge. Leaving its configuration mode would close it for
        /// every program until the next boot, so the bridge is the only thing written to.
        /// </summary>
        [TestMethod]
        public void AGigabyteBoardHasBothChipsWithTheNamesOfItsTable()
        {
            var first = CreateIte(0x8689).With(0x29, 38, 45, 60, 41, 52, 25);
            var second = CreateIte(0x8733).With(0x29, 33, 34, 35).With(0x0D, 0xA3).With(0x18, 0x02);
            second.IsBehindBridge = true;
            var ports = new SimulatedSuperIoBoard(first, second);

            CreateBoard(ports, "Gigabyte Technology Co., Ltd.", "B650E AORUS MASTER");
            ReadAll();

            Assert.HasCount(2, _board.SubHardware);
            CollectionAssert.AreEqual(new[] { ((byte)0x22, (byte)0x80) }, ports.ConfigurationWrites);
            Assert.AreEqual(52f, Value(SensorType.Temperature, "Mainboard VRM"));
            Assert.AreEqual(60f, Value(SensorType.Temperature, "Mainboard CPU"));
            Assert.AreEqual(1000f, Value(SensorType.Fan, "Mainboard CPU Fan").Value, 1f);
            Assert.AreEqual(1000f, Value(SensorType.Fan, "Mainboard System Fan #5 / Pump").Value, 1f);
            // 167.75 steps of 12 mV behind a divider of 6: the quarters come from bank 2.
            Assert.AreEqual(12.078f, Value(SensorType.Voltage, "Mainboard +12V").Value, 0.001f);
        }

        [TestMethod]
        public void AnIteChipIsReadByGroupsAndStaysInItsFirstBank()
        {
            var chip = CreateIte(0x8689).With(0x29, 38, 45, 60, 41, 52, 25);
            CreateBoard(new SimulatedSuperIoBoard(chip), "Gigabyte Technology Co., Ltd.", "B650E AORUS MASTER");
            ReadAll();
            Assert.IsTrue(chip.Writes.All(write => write.Register == 0x06), "Nothing but the bank is written.");
            Assert.AreEqual(0, chip.IteBank);

            chip.Reads.Clear();
            Poll();
            Assert.IsEmpty(chip.Reads, "No sensor is chosen.");

            Choose(SensorType.Fan, "Mainboard CPU Fan");
            Poll();
            Assert.AreEqual(1000f, Value(SensorType.Fan, "Mainboard CPU Fan").Value, 1f);
            Assert.IsFalse(chip.Reads.Any(register => register is >= 0x20 and <= 0x2F or >= 0x200), "Neither temperatures nor voltages.");

            chip.Reads.Clear();
            Choose(SensorType.Temperature, "Mainboard VRM");
            Poll();
            Assert.AreEqual(52f, Value(SensorType.Temperature, "Mainboard VRM"));
            Assert.IsFalse(chip.Reads.Any(register => register is >= 0x20 and <= 0x28 or >= 0x200), "No voltages.");
        }

        /// <summary>
        /// One sensor with a formula of its own, or one that did not answer, ended the detection of the whole mainboard; one
        /// that failed later moved the values behind it to other names.
        /// </summary>
        [TestMethod]
        public void AManagementControllerKeepsEverySensorInItsPlace()
        {
            var sensors = new[] { ("CPU1 Temp", (byte)0), ("Curve Temp", (byte)7), ("Broken Temp", (byte)0), ("System Temp", (byte)0), ("PCH Temp", (byte)0) };
            var answers = new byte?[] { 40, 41, null, 43, 44 };
            var asked = new List<int>();
            var chip = new Ipmi((command, _, data) =>
            {
                switch (command)
                {
                    case 0x20: return new byte[] { 0, 0, (byte)sensors.Length, 0 };
                    case 0x23: return Record(data[2], sensors[data[2]]);
                    default:
                        asked.Add(data[0]);
                        return new byte[] { 0, answers[data[0]] ?? throw new COMException() };
                }
            });
            CollectionAssert.AreEqual(new[] { "CPU1", "System", "PCH" }, chip.GetTemperatures().Select(temperature => temperature.Name).ToArray());
            Assert.HasCount(sensors.Length, asked, "The first answer gives the name and the value.");

            answers[3] = null;
            Assert.IsTrue(chip.Update(SuperIoReadings.All));
            CollectionAssert.AreEqual(new float?[] { 40, null, 44 }, chip.Temperatures);

            Array.Clear(answers);
            Assert.IsFalse(chip.Update(SuperIoReadings.All), "Without any answer nothing was read.");
        }

        private static byte[] Record(int number, (string Name, byte Linear) sensor)
        {
            var record = new LibreHardwareMonitor.Interop.Ipmi.Sdr { rectype = 1, sens_num = (byte)number, sens_type = 1, m = 1, linear = sensor.Linear, id_string = sensor.Name };
            int size = Marshal.SizeOf(record);
            IntPtr memory = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(record, memory, false);
                var bytes = new byte[size + 3];
                Marshal.Copy(memory, bytes, 3, size);
                bytes[1] = (byte)(number + 1);
                return bytes;
            }
            finally
            {
                Marshal.FreeHGlobal(memory);
            }
        }

        [TestMethod]
        public void AnOpenInputOfAnIteChipHasNoValue()
        {
            // 0x80 is an input without a sensor, a fan at the end of its counter stands still.
            var chip = CreateIte(0x8689).With(0x29, 38, 45, 60, 41, 0x80, 0x7F).With(0x0E, 0xFF).With(0x19, 0xFF);
            CreateBoard(new SimulatedSuperIoBoard(chip), "Gigabyte Technology Co., Ltd.", "B650E AORUS MASTER");
            ReadAll();

            Assert.IsNull(Value(SensorType.Temperature, "Mainboard VRM"));
            Assert.IsNull(Value(SensorType.Temperature, "Mainboard External #1"));
            Assert.AreEqual(0f, Value(SensorType.Fan, "Mainboard System Fan #1"));
        }

        /// <summary>
        /// ASRock has the chips of MSI's boards with another layout, so the chip has to tell what its channels are.
        /// </summary>
        [TestMethod]
        public void AnAsRockBoardWithAnNct6686DAsksTheChipForItsSources()
        {
            var chip = CreateNct668X(0xD441)
                .With(0x100, 61, 0x80, 40, 0, 47, 0)
                .With(0x1A0, 0x42, 0x01, 0x0D);

            CreateBoard(new SimulatedSuperIoBoard(chip), "ASRock", "B650E Test WiFi");
            ReadAll();

            Assert.AreEqual(61.5f, Value(SensorType.Temperature, "Mainboard CPU"));
            Assert.AreEqual(47f, Value(SensorType.Temperature, "Mainboard Thermistor 2"));
            Assert.IsFalse(Sensors().Any(sensor => sensor.Name.Contains("VRM")), "That would be MSI's layout.");
            Assert.IsFalse(Sensors().Any(sensor => sensor.SensorType == SensorType.Voltage), "The dividers are unknown.");
            Assert.IsEmpty(chip.Writes, "The monitor runs already.");
        }

        /// <summary>
        /// LibreHardwareMonitor's pull request 2752: on this board the first channels are voltages, and it showed them as 73, 62 and 63 °C.
        /// HWiNFO had 1.168, 4.980 and 12.096 V. A channel the firmware set to a thermistor is none of the voltages of the table.
        /// </summary>
        [TestMethod]
        public void AnNct6686DHasVoltagesAmongItsFirstChannels()
        {
            var chip = CreateNct668X(0xD441)
                .With(0x100, 61, 0, 38, 0, 29, 0, 0, 0, 73, 0, 62, 0, 63, 0, 0, 0, 44, 0, 70, 0)
                .With(0x1A0, 0x42, 0x01, 0x0D, 0x00, 0x66, 0x67, 0x68, 0x00, 0x0E, 0x6A);

            CreateBoard(new SimulatedSuperIoBoard(chip), "ASRock", "B850I Lightning WiFi");
            ReadAll();

            Assert.AreEqual(1.168f, Value(SensorType.Voltage, "Mainboard Vcore").Value, 0.001f);
            Assert.AreEqual(4.980f, Value(SensorType.Voltage, "Mainboard +5V").Value, 0.001f);
            Assert.AreEqual(12.096f, Value(SensorType.Voltage, "Mainboard +12V").Value, 0.001f);
            Assert.AreEqual(1.120f, Value(SensorType.Voltage, "Mainboard VDD Misc").Value, 0.001f);
            Assert.IsFalse(Sensors().Any(sensor => sensor.Name.Contains("SoC")), "Its channel has a thermistor here.");
            Assert.AreEqual(38f, Value(SensorType.Temperature, "Mainboard System"));
            Assert.IsFalse(Sensors().Any(sensor => sensor.SensorType == SensorType.Temperature && sensor.Value is 62 or 63 or 73));
            Assert.IsEmpty(chip.Writes);
        }

        // Nobody knows the dividers there, but a voltage is no temperature either.
        [TestMethod]
        public void AVoltageChannelOfAnUnknownBoardIsNoTemperature()
        {
            var chip = CreateNct668X(0xD441)
                .With(0x100, 61, 0, 38, 0, 29, 0, 0, 0, 73, 0, 62, 0)
                .With(0x1A0, 0x42, 0x01, 0x0D, 0x00, 0x66, 0x67);

            CreateBoard(new SimulatedSuperIoBoard(chip), "ASRock", "B650E Test WiFi");
            ReadAll();

            CollectionAssert.AreEquivalent(new float?[] { 61, 38, 29 }, Sensors().Where(sensor => sensor.SensorType == SensorType.Temperature).Select(sensor => sensor.Value).ToArray());
            Assert.IsFalse(Sensors().Any(sensor => sensor.SensorType == SensorType.Voltage));
        }

        /// <summary>
        /// LibreHardwareMonitor's pull request 2749: these chips have entries without a register, which were read from register 0. It holds 3
        /// on real boards, so the third sensor (AUXTIN0) always showed 3 °C instead of its own value.
        /// </summary>
        [TestMethod]
        [DataRow((byte)0xC8, (byte)0x03)] // NCT6791D
        [DataRow((byte)0xC9, (byte)0x11)] // NCT6792D
        [DataRow((byte)0xD1, (byte)0x21)] // NCT6793D
        [DataRow((byte)0xD3, (byte)0x52)] // NCT6795D
        public void AnOlderNuvotonChipShowsItsOwnThirdTemperature(byte id, byte revision)
        {
            var chip = new SimulatedNct6798D(revision, id)
                .Register(0x000, 3)
                .Temperature(0x075, 0x200, 2, 48).Temperature(0x077, 0x300, 1, 36).Temperature(0x079, 0x800, 3, 42);

            CollectionAssert.AreEquivalent(new float?[] { 48, 36, 42 }, ReadTemperatures(chip));
        }

        // Bit 7 of the source says that the fan may stop. With it the temperature got lost on this chip.
        [TestMethod]
        [DataRow((byte)0x03)]
        [DataRow((byte)0x83)]
        public void AnNct6779DKeepsTheTemperatureOfAFanThatMayStop(byte source)
        {
            var chip = new SimulatedNct6798D(0x62, 0xC5)
                .Temperature(0x075, 0x200, 2, 48).Temperature(0x077, 0x300, 1, 36).Temperature(0x079, 0x800, source, 42);

            CollectionAssert.AreEquivalent(new float?[] { 48, 36, 42 }, ReadTemperatures(chip));
        }

        private static float?[] ReadTemperatures(SimulatedNct6798D chip)
        {
            var board = MainboardSensorDemandTest.CreateBoard(chip, null, "ASUSTeK COMPUTER INC.", "SOMETHING OLD");
            foreach (var hardware in board.SubHardware)
                hardware.Update();

            return board.SubHardware.SelectMany(hardware => hardware.Sensors).Where(sensor => sensor.SensorType == SensorType.Temperature && sensor.Value.HasValue).Select(sensor => sensor.Value).ToArray();
        }

        [TestMethod]
        public void AnMsiBoardWithAnNct6687DHasConvertedVoltages()
        {
            // 12 bits of 1 mV: 1.008 V behind the divider of 12, 1.250 V as it is.
            var chip = CreateNct668X(0xD592)
                .With(0x100, 58, 0, 39, 0, 66, 0x80)
                .With(0x120, 1008 >> 4, 1008 << 4 & 0xF0).With(0x124, 1250 >> 4, 1250 << 4 & 0xF0)
                .With(0x140, 1450 >> 8, 1450 & 0xFF);

            CreateBoard(new SimulatedSuperIoBoard(chip), "Micro-Star International Co., Ltd.", "MAG TEST (MS-0000)");
            ReadAll();

            Assert.AreEqual(66.5f, Value(SensorType.Temperature, "Mainboard VRM"));
            Assert.AreEqual(12.096f, Value(SensorType.Voltage, "Mainboard +12V").Value, 0.001f);
            Assert.AreEqual(1.25f, Value(SensorType.Voltage, "Mainboard Vcore").Value, 0.001f);
            Assert.AreEqual(1450f, Value(SensorType.Fan, "Mainboard CPU Fan"));

            chip.Reads.Clear();
            Poll();
            Assert.IsEmpty(chip.Reads, "No sensor is chosen.");

            Choose(SensorType.Voltage, "Mainboard +12V");
            Poll();
            Assert.IsNotEmpty(chip.Reads);
            Assert.IsTrue(chip.Reads.All(register => register is >= 0x120 and <= 0x13F), "Only voltages: " + string.Join(" ", chip.Reads.Select(register => register.ToString("X"))));
        }

        /// <summary>
        /// The last channels show the supplies of the chip only if the firmware set them so. CapFrameX does not change it.
        /// </summary>
        [TestMethod]
        [DataRow((byte)0x64, true)]
        [DataRow((byte)0x0B, false)]
        public void TheBatteryOfAnNct668XIsReadOnlyFromItsOwnChannel(byte source, bool hasValue)
        {
            var chip = CreateNct668X(0xD592).With(0x100, 58, 0).With(0x13C, 3100 >> 4, 3100 << 4 & 0xF0).With(0x1BE, source);
            CreateBoard(new SimulatedSuperIoBoard(chip), "Micro-Star International Co., Ltd.", "MAG TEST (MS-0000)");
            ReadAll();

            float? battery = Sensors().FirstOrDefault(sensor => sensor.Name == "Mainboard CMOS Battery")?.Value;
            Assert.AreEqual(hasValue, battery.HasValue);
            Assert.AreEqual(hasValue ? 3.1f : 0f, battery ?? 0f, 0.001f);
            Assert.IsFalse(chip.Writes.Any(write => write.Register is >= 0x1A0 and <= 0x1BF));
        }

        [TestMethod]
        public void AStoppedNct668XIsStartedOnce()
        {
            var chip = CreateNct668X(0xD592).With(0x100, 58, 0).With(0x180, 0x01);
            CreateBoard(new SimulatedSuperIoBoard(chip), "Micro-Star International Co., Ltd.", "MAG TEST (MS-0000)");
            ReadAll();
            Poll();

            CollectionAssert.AreEqual(new[] { (0x180, (byte)0x81) }, chip.Writes);
        }

        [TestMethod]
        public void ABoardWithoutAKnownChipHasNoSensors()
        {
            CreateBoard(new SimulatedSuperIoBoard(null), "ASRock", "B650E Test WiFi");
            Assert.IsEmpty(_board.SubHardware);

            CreateBoard(new SimulatedSuperIoBoard(new SimulatedSuperIoChip(0x8999, SuperIoConfigurationMode.IteLegacy)), "ASRock", "B650E Test WiFi");
            Assert.IsEmpty(_board.SubHardware);
        }

        // Vendor, running monitor, all fans with 16 bits, the first fan at 1000 RPM, +12V at input 2.
        private static SimulatedSuperIoChip CreateIte(ushort id) => new SimulatedSuperIoChip(id, SuperIoConfigurationMode.IteLegacy)
            .With(0x58, 0x90).With(0x00, 0x10).With(0x0C, 0x34)
            .With(0x0D, 0xA3).With(0x18, 0x02)
            .With(0x22, 167).With(0x22D, 0x30);

        private static SimulatedSuperIoChip CreateNct668X(ushort id) => new SimulatedSuperIoChip(id, SuperIoConfigurationMode.WinbondNuvotonFintek)
            .With(0x180, 0x80);

        private void CreateBoard(SimulatedSuperIoBoard ports, string manufacturer, string product)
        {
            var settings = new Mock<ISettings>();
            settings.Setup(item => item.GetValue(It.IsAny<string>(), It.IsAny<string>())).Returns((string _, string value) => value);
            _board = new Motherboard(null, MainboardIdentity.Create(manufacturer, product), settings.Object, _config, ports.Open, false, () => _now);
        }

        private void ReadAll()
        {
            using (_config.AcquireAllSensors())
                Poll();
        }

        private void Poll()
        {
            _now += 5000;
            foreach (var hardware in _board.SubHardware)
                hardware.Update();
        }

        private void Choose(SensorType type, string name) => _config.SelectForOverlay(Find(type, name).Identifier.ToString(), true);

        private ISensor[] Sensors() => _board.SubHardware.SelectMany(hardware => hardware.Sensors).ToArray();

        private float? Value(SensorType type, string name) => Find(type, name).Value;

        private ISensor Find(SensorType type, string name) => Sensors().FirstOrDefault(sensor => sensor.SensorType == type && sensor.Name == name)
            ?? throw new AssertFailedException($"No {type} '{name}', only: {string.Join(", ", Sensors().Select(sensor => $"{sensor.SensorType} {sensor.Name}"))}");
    }
}
