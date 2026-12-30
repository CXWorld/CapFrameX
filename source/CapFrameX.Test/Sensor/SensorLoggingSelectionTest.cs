using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Sensor;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.Sensor
{
    /// <summary>
    /// The sensors a capture records, when an update or other hardware brings sensors the saved selection does not know.
    /// </summary>
    [TestClass]
    public class SensorLoggingSelectionTest
    {
        private static readonly SensorEntry Load = Sensor("/intelcpu/0/load/0", "Load", "CPU Total");
        private static readonly SensorEntry Temperature = Sensor("/intelcpu/0/temperature/6", "Temperature", "CPU Package");
        private static readonly SensorEntry Clock = Sensor("/intelcpu/0/clock/1", "Clock", "Core #1");

        private string _directory;
        private List<ISensorEntry> _sensors;

        [TestInitialize]
        public void Setup()
        {
            _directory = Path.Combine(Path.GetTempPath(), "CapFrameX-Logging-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _sensors = new List<ISensorEntry> { Load, Temperature, Clock };
        }

        [TestCleanup]
        public void Cleanup() => Directory.Delete(_directory, true);

        /// <summary>
        /// The mainboard sensors of 1.9.4 are new on nearly every PC, and "CPU Total" and "CPU Package" came back.
        /// </summary>
        [TestMethod]
        public async Task ADeselectedDefaultStaysDeselectedWhenSensorsAreAdded()
        {
            await Choose((Load, false), (Temperature, false), (Clock, true));
            _sensors.Add(Sensor("/lpc/nct6798d/0/temperature/1", "Temperature", "Mainboard VRM", "SuperIO"));

            CollectionAssert.AreEqual(new[] { false, false, true, false }, await Restart());
            CollectionAssert.AreEqual(new[] { false, false, true, false }, await Restart(), "It is saved that way.");
        }

        [TestMethod]
        public async Task ANewSensorThatIsADefaultIsSelected()
        {
            _sensors.Remove(Temperature);
            await Choose((Load, false));
            _sensors.Add(Temperature);

            CollectionAssert.AreEqual(new[] { false, false, true }, await Restart());
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task ASensorWithAnotherIndexKeepsItsSelection(bool isSelected)
        {
            await Choose((Temperature, isSelected), (Clock, isSelected));
            _sensors.Clear();
            _sensors.AddRange(new[] { Load, Sensor("/intelcpu/0/temperature/9", "Temperature", "CPU Package"), Sensor("/intelcpu/0/clock/7", "Clock", "Core #1") });

            CollectionAssert.AreEqual(new[] { true, isSelected, isSelected }, await Restart());
        }

        [TestMethod]
        public async Task TheFirstStartSelectsTheDefaults()
            => CollectionAssert.AreEqual(new[] { true, true, false }, await Restart());

        // As the check boxes of the Sensor tab do it.
        private async Task Choose(params (SensorEntry Sensor, bool IsSelected)[] choices)
        {
            var provider = CreateProvider(new SensorConfig(_directory));
            var entries = (await provider.GetWrappedSensorEntries()).ToArray();
            foreach (var choice in choices)
            {
                var entry = (SensorEntryWrapper)entries.Single(candidate => candidate.Identifier == choice.Sensor.Identifier);
                entry.UpdateLogState(entry.Identifier, SensorIdentifierHelper.BuildStableIdentifier(entry), choice.IsSelected);
            }
            await provider.SaveSensorConfig();
        }

        private async Task<bool[]> Restart()
        {
            var config = new SensorConfig(_directory);
            await CreateProvider(config).GetWrappedSensorEntries();
            return _sensors.Select(sensor => config.IsSelectedForLogging(sensor.Identifier)).ToArray();
        }

        private SensorEntryProvider CreateProvider(SensorConfig config)
        {
            var service = new Mock<ISensorService>();
            service.Setup(item => item.GetSensorEntries()).ReturnsAsync(() => _sensors.ToList());
            return new SensorEntryProvider(service.Object, config);
        }

        private static SensorEntry Sensor(string identifier, string type, string name, string hardwareType = "Cpu") => new()
        {
            Identifier = identifier, SensorType = type, Name = name, HardwareType = hardwareType, HardwareName = "Test " + hardwareType
        };
    }
}
