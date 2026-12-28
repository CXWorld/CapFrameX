using CapFrameX.Contracts.Configuration;
using CapFrameX.Sensor;
using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace CapFrameX.Test.Sensor
{
    /// <summary>The readings of the sensor service while one device fails, without real hardware.</summary>
    [TestClass]
    public class SensorServiceReadingTest
    {
        private readonly TestGroup _hardware = new();
        private readonly Mock<IAppConfiguration> _configuration = new();
        private SensorService _service;

        [TestInitialize]
        public void Initialize()
        {
            _configuration.SetupGet(configuration => configuration.GraphicsAdapter).Returns("Auto");
            var computer = new Computer();
            ((List<IGroup>)Field(computer, "_groups").GetValue(computer)).Add(_hardware);
            _service = (SensorService)RuntimeHelpers.GetUninitializedObject(typeof(SensorService));
            Set("_computer", computer);
            Set("_appConfiguration", _configuration.Object);
            Set("_lockComputer", new object());
            Set("_lockSensorUpdate", new object());
            Set("_hardwareReader", new HardwareReader(NullLogger.Instance));
        }

        [TestMethod]
        public void OneFailingDevice_LeavesTheOthersTheirValues()
        {
            _hardware.Add("CPU", HardwareType.Cpu);
            _hardware.Add("GPU", HardwareType.GpuNvidia).Setup(gpu => gpu.Update()).Throws<InvalidOperationException>();
            _hardware.Add("Memory", HardwareType.Memory);

            CollectionAssert.AreEqual(new[] { "CPU", "Memory" }, Read());
        }

        // The list of a named adapter was kept from the failed reading, so the sensors that came later stayed out.
        [TestMethod]
        public void NamedAdapterThatFailedOnce_GetsTheSensorsItAddsLater()
        {
            _configuration.SetupGet(configuration => configuration.GraphicsAdapter).Returns("GPU");
            var gpu = _hardware.Add("GPU", HardwareType.GpuAmd);
            gpu.SetupGet(hardware => hardware.Sensors).Returns([]);
            gpu.Setup(hardware => hardware.Update()).Throws<InvalidOperationException>();
            Assert.IsEmpty(Read());

            gpu.Setup(hardware => hardware.Update());
            gpu.SetupGet(hardware => hardware.Sensors).Returns([TestGroup.Sensor("GPU", gpu.Object)]);

            CollectionAssert.AreEqual(new[] { "GPU" }, Read());
        }

        private string[] Read()
        {
            var method = typeof(SensorService).GetMethod("GetSensors", BindingFlags.Instance | BindingFlags.NonPublic);
            var arguments = method.GetParameters().Select(parameter => parameter.DefaultValue).ToArray();
            return ((IEnumerable<ISensor>)method.Invoke(_service, arguments)).Select(sensor => sensor.Name).ToArray();
        }

        private void Set(string name, object value) => Field(_service, name).SetValue(_service, value);

        private static FieldInfo Field(object target, string name)
            => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException(name);

        private sealed class TestGroup : IGroup
        {
            private readonly List<IHardware> _devices = [];

            public IReadOnlyList<IHardware> Hardware => _devices;

            public string GetReport() => null;

            public void Close()
            {
            }

            public Mock<IHardware> Add(string name, HardwareType type)
            {
                var hardware = new Mock<IHardware>();
                hardware.SetupGet(device => device.Name).Returns(name);
                hardware.SetupGet(device => device.HardwareType).Returns(type);
                hardware.SetupGet(device => device.Identifier).Returns(new Identifier("test", name.ToLowerInvariant()));
                hardware.SetupGet(device => device.SubHardware).Returns([]);
                hardware.SetupGet(device => device.Sensors).Returns([Sensor(name, hardware.Object)]);
                _devices.Add(hardware.Object);
                return hardware;
            }

            public static ISensor Sensor(string name, IHardware hardware)
                => Mock.Of<ISensor>(sensor => sensor.Name == name && sensor.Hardware == hardware
                    && sensor.Identifier == new Identifier("test", name.ToLowerInvariant(), "0"));
        }
    }
}
