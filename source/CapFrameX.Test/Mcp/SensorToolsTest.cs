using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Mcp.Tools;
using CapFrameX.Sensor;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.Mcp
{
    [TestClass]
    public class SensorToolsTest
    {
        private string _directory;

        [TestInitialize]
        public void Setup()
        {
            _directory = Path.Combine(Path.GetTempPath(), "CapFrameX-Mcp-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        [TestCleanup]
        public void Cleanup() => Directory.Delete(_directory, true);

        /// <summary>
        /// Only the sensors somebody needs are read, so the tool has to need them. With the Info tab open it returned the
        /// temperatures of the start as live values, and nothing for the mainboard.
        /// </summary>
        [TestMethod]
        public async Task TheLiveSnapshotIsReadWithAllSensorsEvaluated()
        {
            var config = new SensorConfig(_directory);
            bool isLive = false;
            var service = new Mock<ISensorService>();
            service.Setup(item => item.GetSensorEntries()).Returns(async () =>
            {
                await Task.Yield();
                isLive = config.EvaluateAllSensors;
                return new ISensorEntry[] { new SensorEntry { Identifier = "/lpc/0/fan/1", Name = "Mainboard CPU Fan", SensorType = "Fan", HardwareType = "SuperIO", Value = 1350f } };
            });

            var snapshot = await new SensorAnalysisTools(null, service.Object, config).GetLiveSensorSnapshot();

            Assert.IsTrue(isLive, "The sensors are read while the tool holds its lease.");
            Assert.AreEqual(1350, snapshot.Sensors.Single().Value);
            Assert.IsFalse(config.EvaluateAllSensors, "Afterwards they rest again.");
        }

        /// <summary>
        /// An update compares the identifier and the name of a sensor. With the identifier alone a default sensor came back.
        /// </summary>
        [TestMethod]
        public async Task ASelectionOfTheToolIsSavedByNameToo()
        {
            var load = new SensorEntry { Identifier = "/intelcpu/0/load/0", Name = "CPU Total", SensorType = "Load", HardwareType = "Cpu", HardwareName = "Test" };
            var service = new Mock<ISensorService>();
            service.Setup(item => item.GetSensorEntries()).ReturnsAsync(new ISensorEntry[] { load });
            var config = new SensorConfig(_directory);
            await new SensorEntryProvider(service.Object, config).GetWrappedSensorEntries();

            await new ConfigWriteTools(null, null, null, config, null, null, service.Object).SetLoggedSensors(new[] { load.Identifier }, false);

            Assert.IsFalse(config.IsSelectedForLogging(load.Identifier));
            Assert.IsFalse(new SensorConfig(_directory).IsSelectedForLoggingByStableId(SensorIdentifierHelper.BuildStableIdentifier(load)));
        }

        /// <summary>
        /// The socket is not the processor: 97 °C there was reported as thermal throttling of the CPU.
        /// </summary>
        [TestMethod]
        public void TheBottleneckAnalysisLeavesTheMainboardOut()
        {
            var data = new SessionSensorData2();
            void Add(string name, double value)
            {
                var entry = new SessionSensorEntry(name, "Temperature");
                entry.Values.AddLast(value);
                data.Add(name, entry);
            }

            Add("Mainboard CPU Socket", 97);
            Assert.IsNull(BottleneckTools.ExtractSignals(data).CpuTempMax);

            Add("CPU Package", 60);
            Assert.AreEqual(60, BottleneckTools.ExtractSignals(data).CpuTempMax);
        }
    }
}
