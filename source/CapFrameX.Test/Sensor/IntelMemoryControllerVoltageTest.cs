using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Subjects;
using System.Threading.Tasks;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Monitoring.Contracts;
using CapFrameX.OSD.Integration;
using CapFrameX.Overlay;
using CapFrameX.Sensor;
using CapFrameX.ViewModel.OverlayRows;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Cpu;
using LibreHardwareMonitor.PawnIo;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.Sensor
{
    /// <summary>
    /// The voltages of the System Agent and of VDDQ TX on Alder and Raptor Lake, with the registers of a real
    /// Core i5-12600HX (ThinkPad P16 Gen 1, DDR5-4000 at 1.1 V), read on 2027-01-01.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class IntelMemoryControllerVoltageTest
    {
        private const int SaPerfStatus = 0x5918;
        private const int SaPerfStatusHigh = 0x591C;
        private const int McBiosData = 0x5E04;
        private const uint AlderLake = 0x97;

        private readonly List<int> _reads = new();
        private Dictionary<int, uint> _registers;
        private ISettings _settings;
        private TestHardware _hardware;
        private string _overlayLanguage;
        private string _uiLanguage;

        [TestInitialize]
        public void Initialize()
        {
            _registers = new Dictionary<int, uint> { [SaPerfStatus] = 0x1B000452, [SaPerfStatusHigh] = 0x001BA040, [McBiosData] = 0x79B81114 };
            var settings = new Mock<ISettings>();
            settings.Setup(item => item.GetValue(It.IsAny<string>(), It.IsAny<string>()))
                .Returns((string name, string defaultValue) => defaultValue);
            _settings = settings.Object;
            _hardware = new TestHardware(_settings);
            _overlayLanguage = CxLang.Instance.OverlayLanguage;
            _uiLanguage = CxLang.Instance.UiLanguage;
        }

        [TestCleanup]
        public void Cleanup()
        {
            CxLang.Instance.SetOverlayLanguage(_overlayLanguage);
            CxLang.Instance.SetUiLanguage(_uiLanguage);
        }

        [TestMethod]
        public void TheRegistersOfARealProcessorGiveItsVoltagesAndItsMemoryClock()
        {
            IntelImc imc = CreateImc();

            Assert.IsTrue(imc.ReadSystemAgentVoltage(out float systemAgent));
            Assert.AreEqual(0.8633f, systemAgent, 0.0001f);
            Assert.IsTrue(imc.ReadVddqTxVoltage(out float vddqTx));
            Assert.AreEqual(1.1f, vddqTx, 0.0001f, "The memory runs at 1.1 V.");

            // The same registers hold the clock: 20 x 100 MHz in gear 2 is the DDR5-4000 the firmware reports.
            Assert.IsTrue(imc.ReadClock(out IntelImc.ImcClock clock));
            Assert.AreEqual(4000, clock.Ratio * IntelImc.GetReferenceMHz(clock.ReferenceClock, 100) * (int)clock.Gear, 0.001);
        }

        [TestMethod]
        [DataRow(0x97u, true, DisplayName = "Alder Lake-S")]
        [DataRow(0x9Au, true, DisplayName = "Alder Lake-P")]
        [DataRow(0xB7u, true, DisplayName = "Raptor Lake-S")]
        [DataRow(0xBAu, true, DisplayName = "Raptor Lake-P")]
        [DataRow(0xBFu, true, DisplayName = "Raptor Lake-S with the Alder Lake die")]
        [DataRow(0xC6u, false, DisplayName = "Arrow Lake-S")]
        [DataRow(0xCCu, false, DisplayName = "Panther Lake")]
        [DataRow(0xA7u, false, DisplayName = "Rocket Lake")]
        public void OnlyTheGenerationsWithThisLayoutAreRead(uint model, bool isSupported)
        {
            IntelImc imc = CreateImc(model);

            Assert.AreEqual(isSupported, imc.ReadSystemAgentVoltage(out _));
            Assert.AreEqual(isSupported, imc.ReadVddqTxVoltage(out _));
            Assert.AreEqual(isSupported ? 2 : 0, _reads.Count);
        }

        [TestMethod]
        public void TheOtherFieldsOfTheRegistersDoNotChangeTheVoltages()
        {
            // 1.25 V each, once with every other bit cleared and once with every other bit set.
            const uint systemAgent = 10240u << 8;
            const uint vddqTx = 250u << 17;

            foreach ((uint high, uint data) in new[] { (systemAgent, vddqTx), (systemAgent | 0xFF0000FF, vddqTx | 0xF801FFFF) })
            {
                _registers[SaPerfStatusHigh] = high;
                _registers[McBiosData] = data;

                Assert.IsTrue(CreateImc().ReadSystemAgentVoltage(out float volts));
                Assert.AreEqual(1.25f, volts, 0.0001f);
                Assert.IsTrue(CreateImc().ReadVddqTxVoltage(out volts));
                Assert.AreEqual(1.25f, volts, 0.0001f);
            }
        }

        [TestMethod]
        public void ARegisterWithoutAVoltageIsNoSensor()
        {
            // Intel: the voltage of the System Agent is valid only with a regulator controlled by SVID.
            _registers[SaPerfStatusHigh] = 0;
            MemoryControllerVoltageSensor sensor = CreateSensors().Single();
            Assert.AreEqual("CPU VDDQ TX", sensor.Sensor.Name);
            Assert.AreEqual(8, sensor.Sensor.Index, "The index does not depend on the other voltage.");

            _registers[SaPerfStatusHigh] = _registers[McBiosData] = 0xFFFFFFFF;
            Assert.AreEqual(0, CreateSensors().Length, "A register that does not answer reads all ones.");

            _registers.Clear();
            Assert.AreEqual(0, CreateSensors().Length, "No driver, no sensors.");
        }

        [TestMethod]
        public void TheVoltagesStandBehindThoseOfTheCores()
        {
            global::LibreHardwareMonitor.Hardware.Sensor[] sensors = CreateSensors().Select(voltage => voltage.Sensor).ToArray();

            CollectionAssert.AreEqual(new[] { "CPU System Agent", "CPU VDDQ TX" }, sensors.Select(sensor => sensor.Name).ToArray());
            // Six cores hold 1 to 6, the processor 0.
            CollectionAssert.AreEqual(new[] { 7, 8 }, sensors.Select(sensor => sensor.Index).ToArray());
            CollectionAssert.AreEqual(new[] { "4_2_0", "4_2_1" }, sensors.Select(sensor => sensor.PresentationSortKey).ToArray());
            Assert.IsTrue(sensors.All(sensor => sensor.SensorType == SensorType.Voltage && !sensor.IsPresentationDefault));
        }

        [TestMethod]
        public void AVoltageIsReadOnlyWhileItIsWanted()
        {
            MemoryControllerVoltageSensor[] sensors = CreateSensors();
            _reads.Clear();
            string wanted = null;
            var config = new Mock<ISensorConfig>();
            config.Setup(item => item.GetSensorEvaluate(It.IsAny<string>())).Returns((string id) => id == wanted);

            void Update()
            {
                foreach (MemoryControllerVoltageSensor sensor in sensors)
                    sensor.Update(config.Object);
            }

            Update();
            Assert.AreEqual(0, _reads.Count);

            wanted = sensors[0].Sensor.Identifier.ToString();
            Update();
            CollectionAssert.AreEqual(new[] { SaPerfStatusHigh }, _reads);
            Assert.AreEqual(0.8633f, sensors[0].Sensor.Value.Value, 0.0001f);
            Assert.IsNull(sensors[1].Sensor.Value);

            _registers.Clear();
            Update();
            Assert.IsNull(sensors[0].Sensor.Value, "A failed read leaves no old value behind.");
        }

        [TestMethod]
        public void TheOverlayShowsTheWholeNameInVolts()
        {
            foreach (string name in new[] { "CPU System Agent", "CPU VDDQ TX" })
            {
                var entry = new SensorEntry { Identifier = "/intelcpu/0/voltage/7", Name = name, SensorType = "Voltage", HardwareType = "Cpu" };

                Assert.AreEqual(name, SensorOverlayEntryFactory.GetGroupName(entry));
                Assert.AreEqual(name + " (V)", SensorOverlayEntryFactory.GetDescription(entry));
                Assert.AreEqual(" 1.100", string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    " " + SensorOverlayEntryFactory.GetValueAlignmentAndDigitsString("Voltage"), 1.1f));
            }
        }

        [TestMethod]
        [DataRow("en", "system agent", "CPU System Agent")]
        [DataRow("en", "vddq", "CPU VDDQ TX")]
        [DataRow("de", "system agent", "CPU System Agent")]
        [DataRow("de", "vddq", "CPU VDDQ TX")]
        public void TheOverlayCatalogFindsThemAmongTheValuesOfTheProcessor(string language, string search, string name)
        {
            CxLang.Instance.SetOverlayLanguage(language);
            CxLang.Instance.SetUiLanguage(language);
            var catalog = new OverlayValueCatalog();
            catalog.SetEntries(CreateEntries().Select(SensorOverlayEntryFactory.Create));

            catalog.SearchText = search;

            OverlayCatalogItem item = catalog.Items.Single(candidate => candidate.IsValue);
            Assert.AreEqual(1, item.Entries.Count, "It is a value of its own and not one of the cores.");
            Assert.AreEqual(name + " (V)", item.Entries[0].Description);
            Assert.AreEqual(EOverlayEntryType.CPU, item.Entries[0].OverlayEntryType);
            Assert.IsFalse(item.Entries[0].ShowOnOverlay, "Nobody gets it without choosing it.");
        }

        [TestMethod]
        public async Task TheTileDesignerHasThemUnderPowerAndVoltage()
        {
            var sensorService = new Mock<ISensorService>();
            sensorService.Setup(x => x.GetSensorEntries()).ReturnsAsync(CreateEntries());
            sensorService.SetupGet(x => x.SensorSnapshotStream).Returns(new Subject<(DateTime, Dictionary<ISensorEntry, float>)>());
            using var service = new OverlayTelemetryService(sensorService.Object, Mock.Of<ISensorConfig>(), null, null, null);

            var sources = (await service.GetSourcesAsync()).Where(source => source.Name is "CPU System Agent" or "CPU VDDQ TX").ToArray();

            Assert.AreEqual(2, sources.Length);
            Assert.IsTrue(sources.All(source => source.Category == "Processor" && source.Subcategory == "Power & voltage" && source.Unit == "V"
                && string.IsNullOrEmpty(source.GroupName)), string.Join(", ", sources.Select(source => $"{source.Category}/{source.Subcategory}/{source.GroupName}")));
        }

        // Technical terms: BIOS and HWiNFO name them in English in every language. Russian writes the processor as ЦП.
        [TestMethod]
        [DataRow("en")]
        [DataRow("de")]
        [DataRow("es")]
        [DataRow("pt")]
        [DataRow("ko")]
        [DataRow("ru")]
        [DataRow("zh")]
        public void TheNamesStayRecognizableInEveryLanguage(string language)
        {
            CxLang.Instance.SetOverlayLanguage(language);

            StringAssert.Contains(CxLang.Instance.TranslateOverlay("CPU System Agent"), "System Agent");
            StringAssert.Contains(CxLang.Instance.TranslateOverlay("CPU VDDQ TX"), "VDDQ TX");
        }

        private IntelImc CreateImc(uint model = AlderLake)
            => new(0x6, model, offset =>
            {
                _reads.Add(offset);
                return _registers.TryGetValue(offset, out uint value) ? value : null;
            });

        // What a processor with six cores lists: its own voltage, those of the cores and the two of the memory controller.
        private SensorEntry[] CreateEntries()
            => Enumerable.Range(0, 7)
                .Select(index => new global::LibreHardwareMonitor.Hardware.Sensor(index == 0 ? "CPU Core" : $"Core #{index} P", index, SensorType.Voltage, _hardware, _settings)
                { PresentationSortKey = index == 0 ? "4_0" : $"4_1_{index - 1}" })
                .Concat(CreateSensors().Select(voltage => voltage.Sensor))
                .Select(SensorEntry.FromSensor)
                .ToArray();

        private MemoryControllerVoltageSensor[] CreateSensors()
            => MemoryControllerVoltageSensor.Create(CreateImc(), 7, _hardware, _settings);

        private sealed class TestHardware : global::LibreHardwareMonitor.Hardware.Hardware
        {
            public TestHardware(ISettings settings)
                : base("Intel Memory Controller Test", new Identifier("intel-memory-controller-test"), settings)
            { }

            public override HardwareType HardwareType => HardwareType.Cpu;

            public override void Update()
            { }
        }
    }
}
