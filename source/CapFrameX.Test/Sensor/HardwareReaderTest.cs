using CapFrameX.Sensor;
using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CapFrameX.Test.Sensor
{
    /// <summary>One device that fails must not take the values of all others along, nor fail unseen.</summary>
    [TestClass]
    public class HardwareReaderTest
    {
        private readonly Mock<ILogger> _logger = new();

        [TestMethod]
        public void FailingPartOfADevice_LeavesTheWholeDeviceOut()
        {
            var part = Device("Part", new InvalidOperationException("driver"));
            var gpu = Device("GPU", null, part.Object);

            CollectionAssert.AreEqual(new[] { "CPU" }, Read(new HardwareReader(_logger.Object), gpu, Device("CPU")));
        }

        [TestMethod]
        public void FailingDevice_IsLoggedOnceAndReadAgainWhenItRecovers()
        {
            var gpu = Device("GPU", new InvalidOperationException("driver"));
            var cpu = Device("CPU", new InvalidOperationException("driver"));
            var reader = new HardwareReader(_logger.Object);

            for (int i = 0; i < 3; i++)
                Assert.IsEmpty(Read(reader, gpu, cpu));
            gpu.Setup(hardware => hardware.Update());

            CollectionAssert.AreEqual(new[] { "GPU" }, Read(reader, gpu, cpu));
            foreach (var name in new[] { "GPU", "CPU" })
                _logger.Verify(log => log.Log(LogLevel.Warning, It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((state, _) => state.ToString().Contains(name)),
                    It.IsAny<InvalidOperationException>(), It.IsAny<Func<It.IsAnyType, Exception, string>>()), Times.Once);
        }

        [TestMethod]
        public void DeviceThatIsNotUpdated_KeepsItsSensors()
        {
            var gpu = Device("GPU", new InvalidOperationException("driver"));
            var sensors = new List<ISensor>();

            new HardwareReader(_logger.Object).Read(gpu.Object, update: false, sensors);

            Assert.HasCount(1, sensors);
        }

        // The lists of the Sensor and Overlay pages are built once, from the sensors, not from their values.
        [TestMethod]
        public void FailingDevice_KeepsItsSensorsInAList()
        {
            var part = Device("Part");
            var gpu = Device("GPU", new InvalidOperationException("driver"), part.Object);
            var sensors = new List<ISensor>();

            bool succeeded = new HardwareReader(_logger.Object).Read(gpu.Object, update: true, sensors, keepFailed: true);

            Assert.IsFalse(succeeded);
            CollectionAssert.AreEqual(new[] { "GPU", "Part" }, sensors.Select(sensor => sensor.Name).ToArray());
        }

        private static string[] Read(HardwareReader reader, params Mock<IHardware>[] devices)
        {
            var sensors = new List<ISensor>();
            foreach (var device in devices)
                reader.Read(device.Object, update: true, sensors);

            return sensors.Select(sensor => sensor.Name).ToArray();
        }

        private static Mock<IHardware> Device(string name, Exception error = null, params IHardware[] parts)
        {
            var hardware = new Mock<IHardware>();
            hardware.SetupGet(device => device.Name).Returns(name);
            hardware.SetupGet(device => device.Identifier).Returns(new Identifier("test", name.ToLowerInvariant()));
            hardware.SetupGet(device => device.Sensors).Returns([Mock.Of<ISensor>(sensor => sensor.Name == name)]);
            hardware.SetupGet(device => device.SubHardware).Returns(parts);
            if (error != null)
                hardware.Setup(device => device.Update()).Throws(error);
            return hardware;
        }
    }
}
