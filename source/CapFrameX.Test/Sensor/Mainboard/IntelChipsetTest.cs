using System;
using System.IO;
using System.Linq;
using CapFrameX.Overlay;
using CapFrameX.Sensor;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Motherboard;
using LibreHardwareMonitor.PawnIo;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.Sensor.Mainboard
{
    /// <summary>
    /// The temperature of an Intel chipset, with the raw register of the PawnIO module IntelPCHThermal simulated.
    /// </summary>
    [TestClass]
    public class IntelChipsetTest
    {
        // Read on an HM870 at 49 °C (PawnIO.Modules pull request 79).
        private const uint At49Degrees = 0x8000_0231;

        private string _directory;
        private SensorConfig _config;
        private long _now = 1000;
        private (uint Raw, int Route)? _sample = (At49Degrees, IntelPchThermal.PowerManagementRoute);
        private int _reads;
        private bool _isClosed;

        [TestInitialize]
        public void Setup()
        {
            _directory = Path.Combine(Path.GetTempPath(), "CapFrameX-Chipset-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _config = new SensorConfig(_directory);
        }

        [TestCleanup]
        public void Cleanup() => Directory.Delete(_directory, true);

        [TestMethod]
        [DataRow(At49Degrees, IntelPchThermal.PowerManagementRoute, 49f)]
        [DataRow(0x0000_00B9u, IntelPchThermal.ThermalDeviceRoute, 42.5f)]
        [DataRow(0x0000_0064u, IntelPchThermal.ThermalDeviceRoute, 0f)]
        public void AReadingIsDecodedForItsRoute(uint raw, int route, float expected)
        {
            Assert.IsTrue(IntelPchThermal.TryDecode(raw, route, out float celsius));
            Assert.AreEqual(expected, celsius);
        }

        [TestMethod]
        [DataRow(0x0000_0031u, IntelPchThermal.PowerManagementRoute, DisplayName = "The valid bit is not set")]
        [DataRow(0x0000_0200u, IntelPchThermal.PowerManagementRoute, DisplayName = "Valid, but no reading")]
        [DataRow(0xFFFF_FFFFu, IntelPchThermal.PowerManagementRoute, DisplayName = "Bus error, newer chipset")]
        [DataRow(0x0000_0000u, IntelPchThermal.ThermalDeviceRoute, DisplayName = "Sensor switched off")]
        [DataRow(0xFFFF_FFFFu, IntelPchThermal.ThermalDeviceRoute, DisplayName = "Bus error, older chipset")]
        [DataRow(At49Degrees, 3, DisplayName = "A route this code does not know")]
        public void AnInvalidReadingIsRejected(uint raw, int route)
        {
            Assert.IsFalse(IntelPchThermal.TryDecode(raw, route, out _));
        }

        [TestMethod]
        public void ItIsReadOnlyWhileItIsChosenAndOncePerSecond()
        {
            Motherboard board = CreateBoard();
            ISensor sensor = Chipset(board);

            // As every sensor, it is read once after the start.
            Update(board);
            _reads = 0;
            for (int i = 0; i < 20; i++)
                Update(board);

            Assert.AreEqual(0, _reads);
            Assert.IsNull(sensor.Value, "a value nobody reads any more must not look current");

            _config.SelectForOverlay(sensor.Identifier.ToString(), true);
            Update(board);
            Assert.AreEqual(49f, sensor.Value);
            Assert.AreEqual(1, _reads);

            // Four polls within the second, as during a capture.
            for (int i = 0; i < 3; i++)
                Update(board, 250);
            Assert.AreEqual(1, _reads);
            Update(board, 250);
            Assert.AreEqual(2, _reads);
        }

        [TestMethod]
        public void AnInvalidReadingKeepsTheValueForAMomentOnly()
        {
            Motherboard board = CreateBoard();
            ISensor sensor = Chipset(board);
            _config.SelectForOverlay(sensor.Identifier.ToString(), true);
            Update(board);

            _sample = null;
            Update(board);
            Assert.AreEqual(49f, sensor.Value);

            Update(board, (long)MainboardSensorDemand.StaleAfter.TotalMilliseconds);
            Assert.IsNull(sensor.Value);

            _sample = (At49Degrees, IntelPchThermal.PowerManagementRoute);
            Update(board);
            Assert.AreEqual(49f, sensor.Value);
        }

        [TestMethod]
        public void ItIsListedWithTheMainboard()
        {
            ISensor sensor = Chipset(CreateBoard());

            Assert.AreEqual("Mainboard Chipset", sensor.Name);
            Assert.AreEqual(CapFrameX.Contracts.Overlay.EOverlayEntryType.Mainboard, SensorOverlayEntryFactory.MapType(sensor.Hardware.HardwareType.ToString()));
            Assert.AreEqual("Chipset", SensorOverlayEntryFactory.GetMainboardGroupName(sensor.Name));
        }

        [TestMethod]
        public void ASensorTheBoardHasAnywayKeepsItsName()
        {
            var names = new MainboardSensorNames();
            Assert.AreEqual("Mainboard Chipset (est.)", names.Claim(SensorType.Temperature, "Chipset", true));

            var hardware = new IntelChipsetHardware(null, CreateThermal(), names, 1, CreateSettings(), _config);

            Assert.AreEqual("Mainboard Chipset #2", hardware.Sensors.Single().Name);
        }

        [TestMethod]
        public void WithoutAChipsetSensorNothingIsListed()
        {
            Assert.IsNull(FindChipset(CreateBoard(() => null)), "the module does not know the chipset");

            foreach (uint raw in new[] { 0u, uint.MaxValue })
            {
                _isClosed = false;
                _sample = (raw, IntelPchThermal.PowerManagementRoute);
                Assert.IsNull(FindChipset(CreateBoard()), $"0x{raw:X8}");
                Assert.IsTrue(_isClosed);
            }
        }

        [TestMethod]
        public void AReadingThatIsOnlyInvalidAtTheStartDoesNotCostTheSensor()
        {
            // A sensor that is missing once would drop out of the profile of the user.
            _sample = (0x0000_0031, IntelPchThermal.PowerManagementRoute);

            Assert.IsNotNull(FindChipset(CreateBoard()));
        }

        [TestMethod]
        public void ClosingTheBoardClosesTheModule()
        {
            CreateBoard().Close();

            Assert.IsTrue(_isClosed);
        }

        private Motherboard CreateBoard() => CreateBoard(CreateThermal);

        private Motherboard CreateBoard(Func<IntelPchThermal> openChipset)
            => new(null, MainboardIdentity.Create("Micro-Star International Co., Ltd.", "MS-TEST"), CreateSettings(), _config, new SimulatedNct6798D().Open, false, () => _now, openChipset);

        private IntelPchThermal CreateThermal() => new(() =>
        {
            _reads++;
            return _sample;
        }, () => _isClosed = true);

        private static ISettings CreateSettings()
        {
            var settings = new Mock<ISettings>();
            settings.Setup(item => item.GetValue(It.IsAny<string>(), It.IsAny<string>())).Returns((string _, string value) => value);
            return settings.Object;
        }

        private void Update(Motherboard board, long milliseconds = 1000)
        {
            _now += milliseconds;
            foreach (IHardware hardware in board.SubHardware)
                hardware.Update();
        }

        private static ISensor Chipset(Motherboard board) => FindChipset(board) ?? throw new AssertFailedException("no chipset sensor");

        private static ISensor FindChipset(Motherboard board) => board.SubHardware.OfType<IntelChipsetHardware>().SingleOrDefault()?.Sensors.Single();
    }
}
