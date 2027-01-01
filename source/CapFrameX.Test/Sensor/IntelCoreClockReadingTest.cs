using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using CapFrameX.Monitoring.Contracts;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Cpu;
using LibreHardwareMonitor.PawnIo;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using HardwareSensor = LibreHardwareMonitor.Hardware.Sensor;

namespace CapFrameX.Test.Sensor
{
    /// <summary>
    /// When the clocks of the cores are read, and how long that takes. The processor is put together field by
    /// field, without a driver: every register read fails, and then a core shows the frequency of the time stamp
    /// counter. A clock that has a value was read, one without was not.
    /// </summary>
    [TestClass]
    public class IntelCoreClockReadingTest
    {
        private const double TimeStampCounterFrequency = 3000;
        private const double TimeStampCounterMultiplier = 30;

        private ISettings _settings;
        private TestHardware _hardware;
        private string _selected;
        private HardwareSensor _busClock, _maxClock, _packageTemperature, _effectiveMaximum;
        private HardwareSensor[] _coreClocks;
        private CoreTypeClockSensor[] _coreTypeClocks;

        [TestInitialize]
        public void Initialize()
        {
            var settings = new Mock<ISettings>();
            settings.Setup(item => item.GetValue(It.IsAny<string>(), It.IsAny<string>()))
                .Returns((string name, string defaultValue) => defaultValue);
            _settings = settings.Object;
            _hardware = new TestHardware(_settings);
        }

        [TestMethod]
        public void Update_WithoutAWantedClock_LeavesTheCoresAlone()
        {
            IntelCpu cpu = CreateCpu(4);
            _selected = Id(_packageTemperature);

            cpu.Update();

            Assert.IsTrue(_coreClocks.All(clock => clock.Value == null), "No core may be read for a temperature.");
            Assert.IsNull(_maxClock.Value);
            Assert.AreEqual(100f, _busClock.Value, "The bus clock needs no core.");
            CollectionAssert.Contains(cpu.Sensors, _busClock);
        }

        [TestMethod]
        [DataRow("core")]
        [DataRow("maximum")]
        [DataRow("core type")]
        [DataRow("effective")]
        public void Update_WithAWantedClock_ReadsEveryCore(string wanted)
        {
            IntelCpu cpu = CreateCpu(4);
            _selected = Id(wanted switch
            {
                "core" => _coreClocks[2],
                "maximum" => _maxClock,
                "core type" => _coreTypeClocks[1].Sensor,
                // limited to the clock of its core, so that has to be of the same moment
                _ => _effectiveMaximum
            });

            cpu.Update();

            Assert.IsTrue(_coreClocks.All(clock => clock.Value == (float)TimeStampCounterFrequency));
            Assert.AreEqual((float)TimeStampCounterFrequency, _maxClock.Value);
            Assert.IsTrue(_coreTypeClocks.All(clock => clock.Sensor.Value == (float)TimeStampCounterFrequency));
        }

        [TestMethod]
        public void Update_FirstTime_ReadsEveryClockOnce()
        {
            // What SensorConfig does: the first question for a sensor is answered with yes.
            var seen = new HashSet<string>();
            IntelCpu cpu = CreateCpu(4, id => seen.Add(id));

            cpu.Update();
            Assert.IsTrue(_coreClocks.All(clock => clock.Value != null));

            foreach (HardwareSensor clock in _coreClocks)
                clock.Value = null;
            cpu.Update();
            Assert.IsTrue(_coreClocks.All(clock => clock.Value == null), "Every clock has to be registered in the first update.");
        }

        [TestMethod]
        public void Update_WaitsOnceForAllCores()
        {
            // A wait of a millisecond takes up to 15.6 ms and never less than about one. One per core would be
            // at least 256 ms here and usually 4 s.
            IntelCpu cpu = CreateCpu(256);
            _selected = Id(_maxClock);

            double fastest = Enumerable.Range(0, 3).Min(_ =>
            {
                long start = Stopwatch.GetTimestamp();
                cpu.Update();
                return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            });

            Assert.IsTrue(fastest < 128, $"{fastest:0} ms for 256 cores");
        }

        private IntelCpu CreateCpu(int cores, Func<string, bool> evaluate = null)
        {
            var config = new Mock<ISensorConfig>();
            config.Setup(item => item.GetSensorEvaluate(It.IsAny<string>()))
                .Returns(evaluate ?? (id => id == _selected));

            int index = 0;
            HardwareSensor Create(SensorType type) => new("Sensor", index++, type, _hardware, _settings);

            _busClock = Create(SensorType.Clock);
            _maxClock = Create(SensorType.Clock);
            _effectiveMaximum = Create(SensorType.Clock);
            _packageTemperature = Create(SensorType.Temperature);
            _coreClocks = Enumerable.Range(0, cores).Select(_ => Create(SensorType.Clock)).ToArray();
            _coreTypeClocks = CoreTypeClockSensor.Create(true, _hardware, _settings,
                _coreClocks.Select((clock, i) => (i < cores / 2 ? CpuCoreType.PerformanceCore : CpuCoreType.EfficiencyCore, (ISensor)clock)),
                false, ref index);

            var registers = (IntelMsr)RuntimeHelpers.GetUninitializedObject(typeof(IntelMsr));
            SetField(registers, "_inArray", new long[1]);

            var cpu = (IntelCpu)RuntimeHelpers.GetUninitializedObject(typeof(IntelCpu));
            SetField(cpu, "_active", new HashSet<ISensor>());
            SetField(cpu, "_sensorConfig", config.Object);
            SetField(cpu, "_cpuLoad", RuntimeHelpers.GetUninitializedObject(typeof(CpuLoad)));
            SetField(cpu, "_cpuId", Enumerable.Range(0, cores)
                .Select(_ => new[] { (CpuId)RuntimeHelpers.GetUninitializedObject(typeof(CpuId)) }).ToArray());
            SetField(cpu, "<HasTimeStampCounter>k__BackingField", true);
            SetField(cpu, "<TimeStampCounterFrequency>k__BackingField", TimeStampCounterFrequency);
            SetField(cpu, "_timeStampCounterMultiplier", TimeStampCounterMultiplier);
            SetField(cpu, "_msrModule", registers);
            SetField(cpu, "_perfLimitReasonSensors", Array.Empty<HardwareSensor>());
            SetField(cpu, "_memoryControllerVoltages", Array.Empty<MemoryControllerVoltageSensor>());
            SetField(cpu, "_coreTemperatures", Array.Empty<HardwareSensor>());
            SetField(cpu, "_distToTjMaxTemperatures", Array.Empty<HardwareSensor>());
            SetField(cpu, "_packageTemperature", _packageTemperature);
            SetField(cpu, "_coreVIDs", Array.Empty<HardwareSensor>());
            SetField(cpu, "_busClock", _busClock);
            SetField(cpu, "_maxClock", _maxClock);
            SetField(cpu, "_coreClocks", _coreClocks);
            SetField(cpu, "_coreTypeMaxClocks", _coreTypeClocks);
            SetField(cpu, "_hasAperfMperf", true);
            SetField(cpu, "_coreEffectiveAvg", Create(SensorType.Clock));
            SetField(cpu, "_coreEffectiveMax", _effectiveMaximum);
            SetField(cpu, "_coreTypeMaxEffectiveClocks", Array.Empty<CoreTypeClockSensor>());
            SetField(cpu, "_threadEffectiveClocks", Array.Empty<HardwareSensor[]>());
            return cpu;
        }

        private static string Id(ISensor sensor) => sensor.Identifier.ToString();

        private static void SetField(object target, string name, object value)
        {
            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    field.SetValue(target, value);
                    return;
                }
            }

            throw new InvalidOperationException("Missing field: " + name);
        }

        private sealed class TestHardware : LibreHardwareMonitor.Hardware.Hardware
        {
            public TestHardware(ISettings settings)
                : base("Intel Core Clock Test", new Identifier("intel-core-clock-test"), settings)
            { }

            public override HardwareType HardwareType => HardwareType.Cpu;

            public override void Update()
            { }
        }
    }
}
