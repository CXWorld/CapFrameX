using System.Collections.Generic;
using System.Linq;
using CapFrameX.Contracts.Localization;
using CapFrameX.Overlay;
using CapFrameX.Sensor;
using LibreHardwareMonitor.Hardware.Cpu;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Sensor
{
    [TestClass]
    [DoNotParallelize]
    public class IntelPerfLimitReasonsTest
    {
        private string _overlayLanguage;

        [TestInitialize]
        public void Initialize()
        {
            _overlayLanguage = CxLang.Instance.OverlayLanguage;
        }

        [TestCleanup]
        public void Cleanup()
        {
            CxLang.Instance.SetOverlayLanguage(_overlayLanguage);
        }

        [TestMethod]
        public void EveryDocumentedStatusBitHasOneSensorAndNoLogBitHasOne()
        {
            // Intel SDM Vol. 4, 6th generation Core: MSR_CORE_PERF_LIMIT_REASONS status bits.
            CollectionAssert.AreEqual(new[] { 0, 1, 4, 5, 6, 7, 8, 10, 11, 12, 13 },
                IntelPerfLimitReasons.Reasons.Select(reason => reason.Bit).ToArray());

            var names = IntelPerfLimitReasons.Reasons.Select(reason => reason.SensorName).ToList();
            Assert.AreEqual(names.Count, names.Distinct().Count());
            foreach (string name in names)
            {
                Assert.IsTrue(name.StartsWith("CPU ") && name.EndsWith(" Limit"), name);
            }
        }

        [TestMethod]
        public void OnlyTheStatusBitsDecideWhatIsActive()
        {
            // PL1 (bit 10) and PL2 (bit 11) active; every log bit (16-31) set, as they stay
            // set from earlier events because the module does not let CapFrameX clear them.
            const ulong registerValue = 0xFFFF_0C00;

            var active = IntelPerfLimitReasons.Reasons
                .Where(reason => reason.IsActive(registerValue))
                .Select(reason => reason.SensorName)
                .ToArray();

            CollectionAssert.AreEqual(new[] { "CPU PL1 Limit", "CPU PL2 Limit" }, active);
        }

        [TestMethod]
        public void EachStatusBitSwitchesItsOwnSensor()
        {
            foreach (IntelPerfLimitReasons.Reason reason in IntelPerfLimitReasons.Reasons)
            {
                ulong registerValue = 1UL << reason.Bit;
                var active = IntelPerfLimitReasons.Reasons.Where(other => other.IsActive(registerValue)).ToList();

                Assert.AreEqual(1, active.Count, reason.SensorName);
                Assert.AreEqual(reason.SensorName, active[0].SensorName);
            }
        }

        [TestMethod]
        [DataRow(0x06u, 0x4Eu, DisplayName = "Skylake-U")]
        [DataRow(0x06u, 0x9Eu, DisplayName = "Coffee Lake-S")]
        [DataRow(0x06u, 0xA7u, DisplayName = "Rocket Lake")]
        [DataRow(0x06u, 0x97u, DisplayName = "Alder Lake-S")]
        [DataRow(0x06u, 0xB7u, DisplayName = "Raptor Lake-S")]
        [DataRow(0x06u, 0xAAu, DisplayName = "Meteor Lake-H")]
        [DataRow(0x06u, 0xC6u, DisplayName = "Arrow Lake-S")]
        [DataRow(0x06u, 0xBDu, DisplayName = "Lunar Lake")]
        [DataRow(0x06u, 0xCCu, DisplayName = "Panther Lake")]
        [DataRow(0x12u, 0x01u, DisplayName = "Nova Lake")]
        public void ClientCoreProcessorsFromSkylakeOnUseTheLayout(uint family, uint model)
        {
            Assert.IsTrue(IntelPerfLimitReasons.IsSupported(family, model));
        }

        [TestMethod]
        [DataRow(0x06u, 0x3Cu, DisplayName = "Haswell: bits 4, 5, 8 and 9 mean something else")]
        [DataRow(0x06u, 0x3Du, DisplayName = "Broadwell")]
        [DataRow(0x06u, 0x55u, DisplayName = "Skylake-X")]
        [DataRow(0x06u, 0x6Au, DisplayName = "Ice Lake server")]
        [DataRow(0x06u, 0x8Fu, DisplayName = "Sapphire Rapids")]
        [DataRow(0x06u, 0xCFu, DisplayName = "Emerald Rapids")]
        [DataRow(0x06u, 0x5Cu, DisplayName = "Goldmont: Max Turbo at bit 11")]
        [DataRow(0x06u, 0xBEu, DisplayName = "Alder Lake-N (Atom cores only)")]
        [DataRow(0x06u, 0xC7u, DisplayName = "Arrow Lake reserved model")]
        [DataRow(0x0Fu, 0x04u, DisplayName = "NetBurst")]
        [DataRow(0x19u, 0x61u, DisplayName = "AMD family number")]
        public void OtherProcessorsCreateNoSensors(uint family, uint model)
        {
            Assert.IsFalse(IntelPerfLimitReasons.IsSupported(family, model));
        }

        [TestMethod]
        public void TheSensorsTakeTheFirstFactorIndicesUnlessTheMemoryGearHoldsOne()
        {
            Assert.AreEqual(0, IntelPerfLimitReasons.FirstSensorIndex(null));
            // Memory Gear of a 24-core Arrow Lake: far behind the limit sensors.
            Assert.AreEqual(0, IntelPerfLimitReasons.FirstSensorIndex(56));
            Assert.AreEqual(0, IntelPerfLimitReasons.FirstSensorIndex(IntelPerfLimitReasons.Reasons.Count));
            Assert.AreEqual(4, IntelPerfLimitReasons.FirstSensorIndex(3));
        }

        [TestMethod]
        public void TheOverlayKeepsTheNameOfACpuLimitAndShortensTheGpuLimits()
        {
            Assert.AreEqual("CPU Thermal Limit", SensorOverlayEntryFactory.GetGroupName(Entry("CPU Thermal Limit", "Cpu")));
            Assert.AreEqual("CPU PL1 Limit", SensorOverlayEntryFactory.GetGroupName(Entry("CPU PL1 Limit", "Cpu")));
            Assert.AreEqual("CPU VR Thermal Limit", SensorOverlayEntryFactory.GetGroupName(Entry("CPU VR Thermal Limit", "Cpu")));
            Assert.AreEqual("GPU TL", SensorOverlayEntryFactory.GetGroupName(Entry("GPU Thermal Limit", "GpuNvidia")));
            Assert.AreEqual("GPU PL", SensorOverlayEntryFactory.GetGroupName(Entry("GPU Power Limit", "GpuNvidia")));
        }

        // Each name has a rule of its own, and no other rule of the catalog changes its result.
        [TestMethod]
        [DataRow("de", new[]
        {
            "CPU-PROCHOT-Limit", "CPU-Temperaturlimit", "CPU-Residency-Limit", "CPU-Temperaturmittel-Limit",
            "CPU-VR-Temperaturlimit", "CPU-VR-Stromlimit", "CPU-Elektriklimit", "CPU-PL1-Limit",
            "CPU-PL2-Limit", "CPU-Mehrkern-Turbolimit", "CPU-Turbo-Dämpfungslimit"
        })]
        [DataRow("es", new[]
        {
            "Límite PROCHOT CPU", "Límite térmico CPU", "Límite de residencia CPU", "Límite térmico medio CPU",
            "Límite térmico VR CPU", "Límite de corriente VR CPU", "Límite eléctrico CPU", "Límite PL1 CPU",
            "Límite PL2 CPU", "Límite turbo multinúcleo CPU", "Límite de atenuación turbo CPU"
        })]
        [DataRow("pt", new[]
        {
            "Limite PROCHOT CPU", "Limite térmico CPU", "Limite de residência CPU", "Limite térmico médio CPU",
            "Limite térmico VR CPU", "Limite de corrente VR CPU", "Limite elétrico CPU", "Limite PL1 CPU",
            "Limite PL2 CPU", "Limite turbo multinúcleo CPU", "Limite de atenuação turbo CPU"
        })]
        [DataRow("ko", new[]
        {
            "CPU PROCHOT 제한", "CPU 온도 제한", "CPU 레지던시 제한", "CPU 평균 온도 제한",
            "CPU VR 온도 제한", "CPU VR 전류 제한", "CPU 전기적 제한", "CPU PL1 제한",
            "CPU PL2 제한", "CPU 멀티코어 터보 제한", "CPU 터보 감쇠 제한"
        })]
        [DataRow("ru", new[]
        {
            "ЦП лимит PROCHOT", "ЦП лимит температуры", "ЦП лимит резидентности", "ЦП лимит средней температуры",
            "ЦП лимит температуры VR", "ЦП лимит тока VR", "ЦП электрический лимит", "ЦП лимит PL1",
            "ЦП лимит PL2", "ЦП лимит многоядерного турбо", "ЦП лимит ослабления турбо"
        })]
        [DataRow("zh", new[]
        {
            "CPU PROCHOT 限制", "CPU 温度限制", "CPU 驻留状态限制", "CPU 平均温度限制",
            "CPU VR 温度限制", "CPU VR 电流限制", "CPU 电气限制", "CPU PL1 限制",
            "CPU PL2 限制", "CPU 多核睿频限制", "CPU 睿频衰减限制"
        })]
        public void EveryLimitIsTranslatedAsAWhole(string language, string[] expected)
        {
            CxLang.Instance.SetOverlayLanguage(language);

            var translated = IntelPerfLimitReasons.Reasons
                .Select(reason => CxLang.Instance.TranslateOverlay(reason.SensorName))
                .ToArray();

            CollectionAssert.AreEqual(expected, translated, string.Join(" | ", translated));
        }

        private static SensorEntry Entry(string name, string hardwareType)
        {
            return new SensorEntry
            {
                Identifier = "/test/0/factor/0",
                Name = name,
                SensorType = "Factor",
                HardwareType = hardwareType,
                HardwareName = "Test"
            };
        }
    }
}
