using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Subjects;
using System.Threading.Tasks;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Data;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Monitoring.Contracts;
using CapFrameX.OSD.Integration;
using CapFrameX.Overlay;
using CapFrameX.Sensor;
using CapFrameX.Sensor.Reporting;
using CapFrameX.View.OverlayDesignAuthoring;
using CapFrameX.ViewModel.OverlayRows;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Motherboard;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.Sensor.Mainboard
{
    /// <summary>
    /// Every page where the user can look for a sensor or choose one has all sensors of the mainboard, under the
    /// mainboard: the catalog of the Overlay tab, the Sensor tab, the tile designer and the statistics of a record.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class MainboardSensorListsTest
    {
        private static readonly SensorEntry[] Others =
        {
            Create("/amdcpu/0/temperature/2", "CPU Package (Tctl/Tdie)", "Temperature", "Cpu", "AMD Ryzen 9 9950X3D"),
            Create("/gpu-nvidia/0/fan/1", "GPU Fan 1", "Fan", "GpuNvidia", "NVIDIA GeForce RTX 5090"),
            Create("/nvme/0/temperature/0", "Drive Temperature", "Temperature", "Storage", "Samsung SSD 990 PRO")
        };

        private string _uiLanguage;
        private string _overlayLanguage;

        [TestInitialize]
        public void Initialize()
        {
            _uiLanguage = CxLang.Instance.UiLanguage;
            _overlayLanguage = CxLang.Instance.OverlayLanguage;
        }

        [TestCleanup]
        public void Cleanup() => SetLanguage(_uiLanguage, _overlayLanguage);

        [TestMethod]
        [DataRow("en", "mainboard", "fan", "voltage", "temperature")]
        [DataRow("en", "motherboard", "rpm", "volt", "temp")]
        [DataRow("de", "mainboard", "lüfter", "spannung", "temperatur")]
        [DataRow("es", "placa base", "ventilador", "voltaje", "temperatura")]
        [DataRow("pt", "placa-mãe", "ventoinha", "tensão", "temperatura")]
        [DataRow("ru", "материнская плата", "вентилятор", "напряжение", "температура")]
        [DataRow("ko", "메인보드", "팬", "전압", "온도")]
        [DataRow("zh", "主板", "风扇", "电压", "温度")]
        public void TheOverlayCatalogFindsThemInEveryLanguage(string language, string mainboard, string fan, string voltage, string temperature)
        {
            SetLanguage(language, language);
            var sensors = CreateBoard();
            var catalog = new OverlayValueCatalog();
            catalog.SetEntries(Others.Concat(sensors).Reverse().Select(SensorOverlayEntryFactory.Create));

            string[] Search(string text)
            {
                catalog.SearchText = text;
                return catalog.Items.Where(item => item.IsValue).Select(item => item.Entries[0].Identifier).ToArray();
            }

            CollectionAssert.AreEqual(Identifiers(sensors), Search(mainboard), "All of them, in the order of the sort keys.");
            Assert.AreEqual(EOverlayEntryType.Mainboard, catalog.Items.Single(item => item.Kind == EOverlayCatalogItemKind.Category).EntryType);
            CollectionAssert.AreEqual(Identifiers(sensors, "Fan"), Search($"{mainboard} {fan}"));
            CollectionAssert.AreEqual(Identifiers(sensors, "Voltage"), Search($"{mainboard} {voltage}"));
            CollectionAssert.AreEqual(Identifiers(sensors, "Temperature"), Search($"{temperature} {mainboard}"));
        }

        [TestMethod]
        public async Task TheSensorTabListsThemInOrder()
        {
            var sensors = CreateBoard();
            var service = new Mock<ISensorService>();
            service.Setup(x => x.GetSensorEntries()).ReturnsAsync(Others.Concat(sensors));
            var config = new Mock<ISensorConfig>();
            config.Setup(x => x.GetSensorConfigCopy()).Returns(new Dictionary<string, bool>());
            config.Setup(x => x.GetStableSensorConfigCopy()).Returns(new Dictionary<string, bool>());

            var listed = (await new SensorEntryProvider(service.Object, config.Object).GetWrappedSensorEntries()).Skip(Others.Length).ToArray();

            CollectionAssert.AreEqual(Identifiers(sensors), listed.Select(sensor => sensor.Identifier).ToArray());
            Assert.IsTrue(listed.All(sensor => sensor.Name.StartsWith(MainboardSensorNames.Prefix)), "The tab has no column for the device.");
        }

        [TestMethod]
        public async Task TheTileDesignerHasACategoryForThem()
        {
            var sensors = CreateBoard();
            var sources = await GetTileSources(Others.Concat(sensors));

            CollectionAssert.AreEquivalent(sensors.Select(sensor => sensor.Name).ToArray(),
                sources.Where(source => source.Category == "Mainboard").Select(source => source.Name).ToArray());
            Assert.AreEqual(Others.Length + sensors.Length, sources.Select(source => source.Id).Distinct().Count());

            var editor = OverlayDesignSources.ToEditorSources(sources).Where(source => source.Category == "Mainboard").ToArray();
            Assert.IsTrue(editor.All(source => source.IsAvailable && source.DeviceName == "Nuvoton NCT6798D" && source.Unit.Length > 0));
            CollectionAssert.AreEquivalent(new[] { "Temperatures", "Cooling", "Power & voltage" },
                editor.Select(source => source.Subcategory).Distinct().ToArray());
        }

        /// <summary>
        /// A tile stores the sensor under its name. The next tables may confirm an estimate.
        /// </summary>
        [TestMethod]
        public async Task ATileKeepsItsSensorWhenTheEstimateIsConfirmed()
        {
            async Task<string> GetKey(string name) => (await GetTileSources(new[]
            {
                Create("/lpc/nct6798d/0/temperature/1", name, "Temperature", "SuperIO", "Nuvoton NCT6798D")
            })).Single().Id;

            string estimate = new MainboardSensorNames().Claim(SensorType.Temperature, "VRM", true);
            string confirmed = new MainboardSensorNames().Claim(SensorType.Temperature, "VRM", false);

            Assert.AreNotEqual(estimate, confirmed);
            Assert.AreEqual(await GetKey(confirmed), await GetKey(estimate));
        }

        [TestMethod]
        public void TheStatisticsOfARecordKeepTheMainboardTogether()
        {
            var sensors = CreateBoard();
            var names = SensorReport.GetSensorReportEntries(new[] { CreateRecord(sensors.Concat(Others)) })
                .Where(entry => entry.Type != "Time").Select(entry => entry.Name).ToArray();

            CollectionAssert.AreEqual(new[] { "GPU Fan 1", "CPU Package (Tctl/Tdie)", "Drive Temperature" }, names.Take(Others.Length).ToArray());
            CollectionAssert.AreEquivalent(sensors.Select(sensor => sensor.Name).ToArray(), names.Skip(Others.Length).ToArray());
        }

        // Tables of ASUS boards have a "CPU Package".
        [TestMethod]
        public void AReadingOfTheMainboardIsNotTheTemperatureOfTheProcessor()
        {
            string name = new MainboardSensorNames().Claim(SensorType.Temperature, MainboardSensorNames.Unify(SensorType.Temperature, "CPU Package"), false);
            var mainboard = Create("/lpc/nct6798d/0/temperature/0", name, "Temperature", "SuperIO", "Nuvoton NCT6798D", 77);

            Assert.IsEmpty(CreateRecord(new[] { mainboard }).CpuTemp);
            CollectionAssert.AreEqual(new[] { 50 }, CreateRecord(new[] { mainboard, Others[0] }).CpuTemp);
        }

        private static SensorEntry[] CreateBoard() => MainboardSensorDemandTest.CreateBoard(MainboardSensorDemandTest.CreateChip(), null)
            .SubHardware.SelectMany(hardware => hardware.Sensors).Select(SensorEntry.FromSensor).ToArray();

        private static string[] Identifiers(IEnumerable<SensorEntry> sensors, string type = null)
        {
            var identifiers = sensors.Where(sensor => type == null || sensor.SensorType == type)
                .OrderBy(sensor => sensor.SortKey, new SortKeyComparer()).Select(sensor => sensor.Identifier).ToArray();
            Assert.IsNotEmpty(identifiers);
            return identifiers;
        }

        private static async Task<IReadOnlyList<OverlayTelemetrySource>> GetTileSources(IEnumerable<SensorEntry> sensors)
        {
            var sensorService = new Mock<ISensorService>();
            sensorService.Setup(x => x.GetSensorEntries()).ReturnsAsync(sensors);
            sensorService.SetupGet(x => x.SensorSnapshotStream).Returns(new Subject<(DateTime, Dictionary<ISensorEntry, float>)>());
            using var service = new OverlayTelemetryService(sensorService.Object, Mock.Of<ISensorConfig>(), null, null, null);
            return await service.GetSourcesAsync();
        }

        private static SessionSensorData2 CreateRecord(IEnumerable<SensorEntry> sensors)
        {
            var record = new SessionSensorData2();
            record.MeasureTime.Values.AddLast(0.25);
            record.BetweenMeasureTime.Values.AddLast(0.25);
            foreach (var sensor in sensors)
            {
                var entry = new SessionSensorEntry(sensor.Name, sensor.SensorType);
                entry.Values.AddLast(Convert.ToDouble(sensor.Value ?? 1f));
                record.Add(sensor.Identifier, entry);
            }
            return record;
        }

        private static void SetLanguage(string uiLanguage, string overlayLanguage)
        {
            CxLang.Instance.SetUiLanguage(uiLanguage);
            CxLang.Instance.SetOverlayLanguage(overlayLanguage);
        }

        private static SensorEntry Create(string identifier, string name, string sensorType, string hardwareType, string hardwareName, float value = 50) => new()
        {
            Identifier = identifier,
            Name = name,
            SensorType = sensorType,
            HardwareType = hardwareType,
            HardwareName = hardwareName,
            SortKey = "0_1",
            Value = value
        };
    }
}
