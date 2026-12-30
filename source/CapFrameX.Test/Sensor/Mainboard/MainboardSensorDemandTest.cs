using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CapFrameX.Sensor;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Motherboard;
using LibreHardwareMonitor.Hardware.Motherboard.Lpc;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.Sensor.Mainboard
{
    /// <summary>
    /// The mainboard costs nothing while none of its sensors is evaluated: shown on the overlay, recorded by a running
    /// capture or read by a tile design. As every sensor, they are read once after the start.
    /// </summary>
    [TestClass]
    public class MainboardSensorDemandTest
    {
        private string _directory;
        private SensorConfig _config;
        private SimulatedNct6798D _chip;
        private Motherboard _board;
        private long _now = 1000;

        [TestInitialize]
        public void Setup()
        {
            _directory = Path.Combine(Path.GetTempPath(), "CapFrameX-Mainboard-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _config = new SensorConfig(_directory);
            _chip = CreateChip();
            _board = CreateBoard(_chip, _config, clock: () => _now);
            Update();
            _chip.ClearLog();
        }

        [TestCleanup]
        public void Cleanup() => Directory.Delete(_directory, true);

        [TestMethod]
        public void WithoutAChosenSensorNoPortIsTouched()
        {
            for (int i = 0; i < 20; i++)
                Update();

            Assert.AreEqual(0, _chip.Accesses);
            Assert.IsTrue(Sensors().Any());
            Assert.IsTrue(Sensors().All(sensor => sensor.Value == null), "A value nobody reads any more must not look current.");
        }

        [TestMethod]
        public void OtherSensorsDoNotWakeTheMainboard()
        {
            // The Info tab and most designs lease sensors of the processor, the graphics card and the memory.
            IReadOnlySet<string> others = new HashSet<string> { "/amdcpu/0/load/0", "/gpu-nvidia/0/load/0" };
            _config.SelectForOverlay("/ram/data/0", true);
            using (_config.AcquireSensors(() => others))
                Update();

            Assert.AreEqual(0, _chip.Accesses);
        }

        [TestMethod]
        public void TheWebsocketOfAllSensorsHasTheMainboardToo()
        {
            _config.WsSensorsEnabled = true;
            Update();
            Assert.AreEqual(36f, Value("Mainboard System (est.)"));

            _config.WsSensorsEnabled = false;
            _chip.ClearLog();
            Update();
            Assert.AreEqual(0, _chip.Accesses);
        }

        [TestMethod]
        public void ASensorForCapturesIsReadOnlyWhileACaptureRecords()
        {
            string temperature = Id("Mainboard VRM (est.)");
            _config.SelectForLogging(temperature, true);
            Update();
            Assert.AreEqual(0, _chip.Accesses);

            _config.IsSensorLoggingActive = true;
            Update();
            Assert.AreEqual(48f, Value("Mainboard VRM (est.)"));

            _config.IsSensorLoggingActive = false;
            _chip.ClearLog();
            Update();
            Assert.AreEqual(0, _chip.Accesses);
            Assert.IsNull(Value("Mainboard VRM (est.)"));
        }

        [TestMethod]
        public void AnOverlaySensorReadsOnlyItsKindOfReading()
        {
            _config.SelectForOverlay(Id("Mainboard CPU Fan (est.)"), true);
            Update();

            Assert.AreEqual(1350f, Value("Mainboard CPU Fan (est.)").Value, 1f);
            Assert.IsFalse(_chip.Reads.Any(register => register is >= 0x480 and <= 0x48F), "No voltage was asked for.");
            Assert.IsFalse(_chip.Reads.Any(register => register is 0x073 or 0x075 or 0x077), "No temperature was asked for.");
            Assert.IsNull(Value("Mainboard System (est.)"));
        }

        [TestMethod]
        public void ADesignWakesTheSensorsItReads()
        {
            IReadOnlySet<string> design = new HashSet<string> { Id("Mainboard System (est.)") };
            using (_config.AcquireSensors(() => design))
            {
                Update();
                Assert.AreEqual(36f, Value("Mainboard System (est.)"));
            }

            _chip.ClearLog();
            Update();
            Assert.AreEqual(0, _chip.Accesses);
        }

        [TestMethod]
        public void TheOpenTileDesignerShowsAllValues()
        {
            using (_config.AcquireAllSensors())
                Update();

            Assert.AreEqual(36f, Value("Mainboard System (est.)"));
        }

        [TestMethod]
        public void TheChipIsNeverConfigured()
        {
            foreach (var sensor in Sensors())
                _config.SelectForOverlay(sensor.Identifier.ToString(), true);
            Update();

            Assert.AreEqual(0, _chip.Writes.Count, string.Join(", ", _chip.Writes));
            Assert.IsFalse(Sensors().Any(sensor => sensor.SensorType == SensorType.Control || sensor.Control != null), "CapFrameX has no fan control.");
        }

        [TestMethod]
        public void VoltagesFollowThePollWhileTemperaturesAndFansWait()
        {
            // A capture polls every 250 ms.
            var chip = new FakeSuperIO(Chip.IT8689E);
            var hardware = CreateHardware(chip, out var poll, SensorType.Temperature, SensorType.Fan, SensorType.Voltage);
            var temperature = hardware.Sensors.Single(sensor => sensor.SensorType == SensorType.Temperature);
            var voltage = hardware.Sensors.Single(sensor => sensor.SensorType == SensorType.Voltage);

            poll();
            chip.Voltages[0] = 0.9f;
            chip.Temperatures[0] = 70;
            poll();
            Assert.AreEqual(0.9f, voltage.Value, "A drop under load shows at the next poll.");
            Assert.AreEqual(40f, temperature.Value, "A sensor that waits keeps its value.");

            poll();
            poll();
            poll();
            Assert.AreEqual(70f, temperature.Value);
            CollectionAssert.AreEqual(new[]
            {
                SuperIoReadings.All, SuperIoReadings.Voltages, SuperIoReadings.Voltages, SuperIoReadings.Voltages, SuperIoReadings.All
            }, chip.Reads);
        }

        [TestMethod]
        public void WithoutAVoltageTheChipRestsBetweenTheIntervals()
        {
            var chip = new FakeSuperIO(Chip.IT8689E);
            CreateHardware(chip, out var poll, SensorType.Temperature);

            for (int i = 0; i < 5; i++)
                poll();

            CollectionAssert.AreEqual(new[] { SuperIoReadings.Temperatures, SuperIoReadings.Temperatures }, chip.Reads);
        }

        [TestMethod]
        public void AManagementControllerIsNotAskedOnEveryPoll()
        {
            // It always reads all of its sensors, whatever is asked for.
            var chip = new FakeSuperIO(Chip.IPMI);
            CreateHardware(chip, out var poll, SensorType.Voltage);

            for (int i = 0; i < 20; i++)
                poll();

            Assert.AreEqual(1, chip.Reads.Count);
        }

        /// <summary>
        /// HWiNFO and others hold the bus for a moment, which must not leave gaps. A program that keeps it must not make an
        /// old value look current: with the bus held for 10 s, the overlay showed the same six numbers all the time.
        /// </summary>
        [TestMethod]
        public void AValueStaysForAShortWaitAndEndsWithALongOne()
        {
            var chip = new FakeSuperIO(Chip.IT8689E);
            var hardware = CreateHardware(chip, out var poll, SensorType.Temperature, SensorType.Voltage);
            poll();

            chip.IsBusy = true;
            for (int i = 0; i < 8; i++)
                poll();
            Assert.IsTrue(hardware.Sensors.All(sensor => sensor.Value != null), "Two seconds are a short wait.");

            for (int i = 0; i < 20; i++)
                poll();
            Assert.IsTrue(hardware.Sensors.All(sensor => sensor.Value == null), "Seven seconds are not.");

            chip.IsBusy = false;
            for (int i = 0; i < 5; i++)
                poll();
            Assert.IsTrue(hardware.Sensors.All(sensor => sensor.Value != null));
        }

        [TestMethod]
        public void ASensorChosenWhileTheBusIsHeldDoesNotShowTheValueOfTheStart()
        {
            var chip = new FakeSuperIO(Chip.IT8689E);
            var definition = new MainboardSensorDefinition(SensorType.Voltage, 0, "Mainboard Vcore", "0_0_0_0_0", MainboardSensorOrigin.Board, "table");
            var hardware = new SuperIOHardware(null, chip, new[] { definition }, Model.Unknown, Mock.Of<ISettings>(), _config, 0, () => _now);
            hardware.Update();
            hardware.Update();
            Assert.IsNull(hardware.Sensors[0].Value);

            chip.IsBusy = true;
            _config.SelectForOverlay(hardware.Sensors[0].Identifier.ToString(), true);
            hardware.Update();
            Assert.IsNull(hardware.Sensors[0].Value);
        }

        [TestMethod]
        public void ANewlyChosenSensorDoesNotWaitForTheIntervalOfTheOthers()
        {
            _config.SelectForOverlay(Id("Mainboard CPU Fan (est.)"), true);
            Update();
            _config.SelectForOverlay(Id("Mainboard System (est.)"), true);
            _now += 100;
            foreach (var hardware in _board.SubHardware)
                hardware.Update();

            Assert.AreEqual(36f, Value("Mainboard System (est.)"));
        }

        // Every sensor is evaluated; each poll comes 250 ms after the one before.
        private static SuperIOHardware CreateHardware(FakeSuperIO chip, out Action poll, params SensorType[] types)
        {
            long now = 1000;
            var definitions = types.Select(type => new MainboardSensorDefinition(type, 0, "Mainboard " + type, "0_0_0_0_0", MainboardSensorOrigin.Board, "table"));
            var hardware = new SuperIOHardware(null, chip, definitions, Model.Unknown, Mock.Of<ISettings>(), null, 0, () => now);
            poll = () =>
            {
                hardware.Update();
                now += 250;
            };
            return hardware;
        }

        /// <summary>
        /// A user's log has to be enough to correct a name or to add a board.
        /// </summary>
        [TestMethod]
        public void TheLogShowsEveryInputWithItsNameAndReason()
        {
            var lines = new List<string>();
            var former = Serilog.Log.Logger;
            try
            {
                Serilog.Log.Logger = new Serilog.LoggerConfiguration().WriteTo.Sink(new ListSink(lines)).CreateLogger();
                CreateBoard(CreateChip(), _config);
            }
            finally
            {
                Serilog.Log.Logger = former;
            }

            string log = string.Join(Environment.NewLine, lines);
            TestContext.WriteLine(log);
            StringAssert.Contains(log, "TUF GAMING X670E-TEST WIFI");
            StringAssert.Contains(log, "1 CPUTIN = 48: Mainboard VRM (est.) [Estimate, ");
            StringAssert.Contains(log, "3 AUXTIN0 = 41: Mainboard AUXTIN0 [Unnamed, ");
            StringAssert.Contains(log, "8 = no value: not listed", "The monitor of the battery is off.");
            StringAssert.Contains(log, "PECI_0_CAL = 57: not listed", "It is PECI_0 again: two sensors for one temperature.");
            Assert.IsFalse(log.Contains("AUXTIN1"), "The chip class drops the reading of an open input.");
        }

        [TestMethod]
        [DataRow("PawnIO.LpcIO.bin")]
        [DataRow("PawnIo.LpcACPIEC.bin")]
        [DataRow("PawnIO.LpcCrOSEC.bin")]
        [DataRow("PawnIO.IntelPCHThermal.bin")]
        public void TheDriverModulesAreEmbeddedUnderTheNamesTheirClassesUse(string module)
        {
            // A wrong spelling loads nothing and every read returns 0, without an error.
            using var stream = typeof(Motherboard).Assembly.GetManifestResourceStream("LibreHardwareMonitor.Resources." + module);
            Assert.IsNotNull(stream);
        }

        [TestMethod]
        public void AClosedComputerDoesNotBlockTheBuses()
        {
            // The closed mutexes stayed in place, and every later access took the bus for busy.
            Mutexes.Open();
            Mutexes.Close();

            Assert.IsTrue(Mutexes.WaitIsaBus(0));
            Assert.IsTrue(Mutexes.WaitEc(0));
        }

        public TestContext TestContext { get; set; }

        private sealed class ListSink(List<string> lines) : Serilog.Core.ILogEventSink
        {
            public void Emit(Serilog.Events.LogEvent logEvent) => lines.Add(logEvent.RenderMessage());
        }

        internal static SimulatedNct6798D CreateChip() => new SimulatedNct6798D()
            .Temperature(0x073, 0x100, 16, 55)   // PECI_0
            .Temperature(0x075, 0x200, 2, 48)    // CPUTIN
            .Temperature(0x077, 0x300, 1, 36)    // SYSTIN
            .Temperature(0x079, 0x800, 3, 41)    // AUXTIN0
            .Temperature(0x07B, 0x900, 4, 127)   // AUXTIN1, open
            .Calibrated(57)
            .Fan(0, 800).Fan(1, 1350).Fan(2, 0)
            .Voltage(0, 1.2).Voltage(2, 1.7).Voltage(3, 1.65).Voltage(7, 1.7).Voltage(8, 1.6);

        // An ASUS board for AM5 that no table knows.
        internal static Motherboard CreateBoard(SimulatedNct6798D chip, CapFrameX.Monitoring.Contracts.ISensorConfig config, string manufacturer = "ASUSTeK COMPUTER INC.", string product = "TUF GAMING X670E-TEST WIFI", Func<long> clock = null)
        {
            var settings = new Mock<ISettings>();
            settings.Setup(item => item.GetValue(It.IsAny<string>(), It.IsAny<string>())).Returns((string _, string value) => value);
            return new Motherboard(null, MainboardIdentity.Create(manufacturer, product), settings.Object, config, chip.Open, false, clock);
        }

        private void Update()
        {
            _now += (long)SuperIOHardware.RefreshInterval.TotalMilliseconds;
            foreach (var hardware in _board.SubHardware)
                hardware.Update();
        }

        private IEnumerable<ISensor> Sensors() => _board.SubHardware.SelectMany(hardware => hardware.Sensors);

        private string Id(string name) => Find(name).Identifier.ToString();

        private float? Value(string name) => Find(name).Value;

        private ISensor Find(string name) => Sensors().FirstOrDefault(sensor => sensor.Name == name)
            ?? throw new AssertFailedException($"No sensor '{name}', only: {string.Join(", ", Sensors().Select(sensor => sensor.Name))}");
    }
}
