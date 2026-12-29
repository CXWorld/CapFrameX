using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CapFrameX.Sensor;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Motherboard;
using LibreHardwareMonitor.Hardware.Motherboard.Lpc.EC;
using LibreHardwareMonitor.KernelDriver;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.Sensor.Mainboard
{
    /// <summary>
    /// The embedded controller of ASUS boards: read only for chosen sensors, only their registers, at most every two
    /// seconds, and left with the bank the firmware had selected.
    /// </summary>
    [TestClass]
    public class EmbeddedControllerTest
    {
        private const string Vrm = "Mainboard VRM";
        private const string TSensor = "Mainboard T Sensor";
        private const string WaterIn = "Mainboard Water In";
        private const string OptionalFan = "Mainboard CPU Optional Fan";

        private string _directory;
        private SensorConfig _config;
        private SimulatedController _chip;
        private EmbeddedController _controller;
        private long _now = 1000;

        [TestInitialize]
        public void Setup()
        {
            _directory = Path.Combine(Path.GetTempPath(), "CapFrameX-EC-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _config = new SensorConfig(_directory);
            _chip = new SimulatedController { [0x0031] = 55, [0x003D] = 28, [0x00B0] = 0x05, [0x00B1] = 0x78, [0x0100] = 31, [0x0120] = 0xE2, [0x0121] = 0x04 };
            _controller = Create(true);
            Poll();
            _chip.ClearLog();
        }

        [TestCleanup]
        public void Cleanup() => Directory.Delete(_directory, true);

        [TestMethod]
        public void WithoutAChosenSensorTheControllerIsNotTouched()
        {
            for (int i = 0; i < 10; i++)
                Poll();

            Assert.AreEqual(0, _chip.Accesses);
            Assert.HasCount(5, _controller.Sensors);
            Assert.IsTrue(_controller.Sensors.All(sensor => sensor.Value == null));
        }

        [TestMethod]
        public void OnlyTheRegistersOfChosenSensorsAreRead()
        {
            Choose(OptionalFan);
            Poll();

            Assert.AreEqual(1400f, Value(OptionalFan));
            CollectionAssert.AreEquivalent(new[] { 0x00B0, 0x00B1 }, _chip.Reads.ToArray());
            Assert.IsNull(Value(Vrm));
        }

        [TestMethod]
        public void TheControllerIsReadAtMostEveryTwoSeconds()
        {
            Choose(Vrm);
            Poll();
            _chip.ClearLog();
            _chip[0x0031] = 70;

            Poll(250);
            Poll(1700);
            Assert.AreEqual(0, _chip.Accesses);
            Assert.AreEqual(55f, Value(Vrm), "The value stays while it waits.");

            Poll(100);
            Assert.AreEqual(70f, Value(Vrm));
        }

        [TestMethod]
        public void EveryKindOfRegisterIsConverted()
        {
            _chip[0x003D] = unchecked((byte)-5);
            using (_config.AcquireAllSensors())
                Poll();

            Assert.AreEqual(55f, Value(Vrm));
            Assert.AreEqual(-5f, Value(TSensor), "A temperature has a sign.");
            Assert.AreEqual(1400f, Value(OptionalFan), "Two bytes, the high one first.");
            Assert.AreEqual(31f, Value(WaterIn), "Another bank.");
            Assert.AreEqual(1.25f, _controller.Sensors.Single(sensor => sensor.SensorType == SensorType.Voltage).Value.Value, 0.0001f, "The low byte first, in mV.");
        }

        [TestMethod]
        public void AHeaderWithoutASensorHasNoValue()
        {
            _chip[0x003D] = unchecked((byte)-40);
            Choose(TSensor);
            Poll();

            Assert.IsNull(Value(TSensor));
        }

        /// <summary>
        /// The bank is the only thing CapFrameX writes, and the firmware goes on with the one it had selected.
        /// </summary>
        [TestMethod]
        [DataRow((byte)0)]
        [DataRow((byte)2)]
        public void TheBankOfTheFirmwareIsRestored(byte bank)
        {
            _chip.Bank = bank;
            Choose(WaterIn);
            Poll();

            Assert.AreEqual(31f, Value(WaterIn));
            Assert.AreEqual(bank, _chip.Bank);
            Assert.IsEmpty(_chip.Writes);
        }

        [TestMethod]
        public void AControllerWithoutBanksIsNeverWrittenTo()
        {
            _controller = Create(false, new EmbeddedControllerSource("VRM", SensorType.Temperature, 0x0031));
            _chip.Bank = 0;
            using (_config.AcquireAllSensors())
                Poll();

            Assert.AreEqual(55f, Value(Vrm));
            Assert.AreEqual(0, _chip.BankSelects);
            Assert.IsEmpty(_chip.Writes);
        }

        [TestMethod]
        public void AControllerHeldByAnotherProgramKeepsTheLastValues()
        {
            Choose(Vrm);
            Poll();
            _chip.IsHeld = true;
            _chip[0x0031] = 70;
            Poll();
            Assert.AreEqual(55f, Value(Vrm));

            _chip.IsHeld = false;
            Poll();
            Assert.AreEqual(70f, Value(Vrm));
        }

        /// <summary>
        /// Every board of the tables with a controller, each of its sensors chosen on its own.
        /// </summary>
        [TestMethod]
        public void EverySensorOfEveryKnownBoardIsReadFromItsRegister()
        {
            int sensors = 0;
            foreach (var sources in Enum.GetValues<Model>().Select(EmbeddedController.GetSources).Where(sources => sources.Count > 0))
            {
                Assert.IsTrue(sources.All(source => source.Size is 1 or 2 && source.Register + source.Size - 1 != 0xFF), "0xFF selects the bank.");
                _controller = Create(true, sources.ToArray());
                foreach (var source in sources)
                    for (int i = 0; i < source.Size; i++)
                        _chip[source.Register + i] = 20;
                using (_config.AcquireAllSensors())
                    Poll();

                foreach (var sensor in _controller.Sensors)
                    Assert.IsNotNull(sensor.Value, sensor.Name);
                sensors += _controller.Sensors.Length;
            }

            Assert.IsGreaterThan(100, sensors);
        }

        private EmbeddedController Create(bool hasBanks, params EmbeddedControllerSource[] sources)
        {
            if (sources.Length == 0)
            {
                sources = new[]
                {
                    new EmbeddedControllerSource("Water In", SensorType.Temperature, 0x0100, blank: -40),
                    new EmbeddedControllerSource("VRM Core", SensorType.Voltage, 0x0120, 2, 0.001f, isLittleEndian: true),
                    new EmbeddedControllerSource("CPU Optional Fan", SensorType.Fan, 0x00B0, 2),
                    new EmbeddedControllerSource("T Sensor", SensorType.Temperature, 0x003D, blank: -40),
                    new EmbeddedControllerSource("VRM", SensorType.Temperature, 0x0031)
                };
            }

            return new TestController(sources, _config, _chip, hasBanks, () => _now);
        }

        private void Poll(int milliseconds = 2000)
        {
            _now += milliseconds;
            _controller.Update();
        }

        private void Choose(string name) => _config.SelectForOverlay(Find(name).Identifier.ToString(), true);

        private float? Value(string name) => Find(name).Value;

        private ISensor Find(string name) => _controller.Sensors.Single(sensor => sensor.Name == name);

        private sealed class TestController(IEnumerable<EmbeddedControllerSource> sources, SensorConfig config, SimulatedController chip, bool hasBanks, Func<long> clock)
            : EmbeddedController(sources, new MainboardSensorNames(), 0, CreateSettings(), config, clock)
        {
            protected override IEmbeddedControllerIO AcquireIOInterface()
                => chip.IsHeld ? throw new WindowsEmbeddedControllerIO.BusMutexLockingFailedException() : new WindowsEmbeddedControllerIO(chip, hasBanks);

            private static ISettings CreateSettings()
            {
                var settings = new Mock<ISettings>();
                settings.Setup(item => item.GetValue(It.IsAny<string>(), It.IsAny<string>())).Returns((string _, string value) => value);
                return settings.Object;
            }
        }

        /// <summary>
        /// A controller behind the ports 0x62 and 0x66 with the protocol of the ACPI specification, chapter 12.
        /// </summary>
        private sealed class SimulatedController : ILpcAcpiEc
        {
            private readonly Dictionary<int, byte> _registers = new();
            private byte _command;
            private int _register = -1;
            private byte? _output;

            public int Accesses { get; private set; }
            public byte Bank { get; set; }
            public int BankSelects { get; private set; }
            public bool IsHeld { get; set; }
            public HashSet<int> Reads { get; } = new();
            /// <summary>The registers written, bank selects excluded.</summary>
            public List<int> Writes { get; } = new();

            public byte this[int register] { set => _registers[register] = value; }

            public void ClearLog()
            {
                Accesses = BankSelects = 0;
                Reads.Clear();
            }

            public byte ReadPort(byte port)
            {
                Accesses++;
                if (port == 0x66)
                    return (byte)(_output.HasValue ? 0x01 : 0x00);

                byte value = _output ?? 0;
                _output = null;
                return value;
            }

            public void WritePort(byte port, byte value)
            {
                Accesses++;
                if (port == 0x66)
                {
                    _command = value;
                    _register = -1;
                }
                else if (_command == 0x80)
                {
                    if (value == 0xFF)
                        _output = Bank;
                    else
                    {
                        Reads.Add((Bank << 8) | value);
                        _output = _registers.GetValueOrDefault((Bank << 8) | value);
                    }
                }
                else if (_command == 0x81 && _register < 0)
                    _register = value;
                else if (_command == 0x81 && _register == 0xFF)
                {
                    Bank = value;
                    BankSelects++;
                }
                else if (_command == 0x81)
                    Writes.Add((Bank << 8) | _register);
            }

            public void Close() { }

            public void Dispose() { }
        }
    }
}
