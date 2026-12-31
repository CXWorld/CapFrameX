using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading.Tasks;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Data;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.Hardware.Controller;
using CapFrameX.Monitoring.Contracts;
using CapFrameX.OSD.Integration;
using CapFrameX.Overlay;
using CapFrameX.PresentMonInterface;
using CapFrameX.Sensor;
using CapFrameX.Test.Mocks;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Newtonsoft.Json;
using Prism.Events;

namespace CapFrameX.Test.Sensor.Mainboard
{
    /// <summary>
    /// The sensors of the mainboard in the lists of CapFrameX: nothing is chosen by default or by a template, they have a
    /// place of their own, and what the user chose survives a new name.
    /// </summary>
    [TestClass]
    public class MainboardOverlayTest
    {
        private string _configFolder;
        private MockSensorService _sensorService;

        [TestInitialize]
        public void Setup()
        {
            _configFolder = Path.Combine(Path.GetTempPath(), "CxMainboardProfile_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_configFolder);
            _sensorService = new MockSensorService(seed: 42);
        }

        [TestCleanup]
        public void Cleanup()
        {
            _sensorService.Dispose();
            Directory.Delete(_configFolder, recursive: true);
        }

        [TestMethod]
        [DataRow("SuperIO", "Mainboard VRM", "Temperature")]
        [DataRow("EmbeddedController", "CPU Package", "Temperature")]
        [DataRow("EmbeddedController", "CPU Package", "Power")]
        [DataRow("SuperIO", "GPU Core", "Temperature")]
        [DataRow("Motherboard", "CPU Max Clock", "Clock")]
        public void NoMainboardSensorIsADefault(string hardwareType, string name, string sensorType)
        {
            var provider = new SensorEntryProvider(Mock.Of<ISensorService>(), Mock.Of<ISensorConfig>());
            var sensor = CreateSensor("/lpc/ec/temperature/0", name, "0_0_0_0_0", sensorType, hardwareType);

            Assert.IsFalse(provider.GetIsDefaultActiveSensor(sensor));
            Assert.IsFalse(SensorOverlayEntryFactory.Create(sensor).ShowOnOverlay);
            Assert.AreEqual(EOverlayEntryType.Mainboard, SensorOverlayEntryFactory.Create(sensor).OverlayEntryType);
        }

        [TestMethod]
        public void ASensorWithoutAReadingIsNotDrawnAsZero()
        {
            var fan = SensorOverlayEntryFactory.Create(CreateSensor("/lpc/nct6798d/0/fan/1", "Mainboard CPU Fan", "1_0_0_0_1", "Fan", "SuperIO"));
            fan.IsNumeric = true;
            fan.ShowOnOverlay = true;

            fan.Value = 0f;
            Assert.IsTrue(OverlayEntryAdapter.ToOsdEntries(new[] { fan }).Single().IsNumeric, "A fan at rest.");

            fan.Value = null;
            var drawn = OverlayEntryAdapter.ToOsdEntries(new[] { fan }).Single();
            Assert.AreEqual((false, "-"), (drawn.IsNumeric, drawn.ValueText));
        }

        [TestMethod]
        public void EverySensorOfABoardStartsHidden()
        {
            var board = MainboardSensorDemandTest.CreateBoard(MainboardSensorDemandTest.CreateChip(), null);
            var entries = board.SubHardware.SelectMany(hardware => hardware.Sensors).Select(SensorEntry.FromSensor).ToArray();

            Assert.IsGreaterThanOrEqualTo(10, entries.Length);
            Assert.IsTrue(entries.All(entry => !entry.IsPresentationDefault && !SensorOverlayEntryFactory.Create(entry).ShowOnOverlay));
            Assert.IsTrue(entries.All(entry => entry.SortKey != "999_999"), "Every sensor has its place.");
        }

        [TestMethod]
        [DataRow(EOverlayTemplate.Basic)]
        [DataRow(EOverlayTemplate.Detailed)]
        [DataRow(EOverlayTemplate.Enthusiast)]
        public void NoTemplateShowsAMainboardSensor(EOverlayTemplate template)
        {
            // Names that answer the searches of the templates, with nothing else in the profile to answer them.
            var entries = new[] { "CPU Package", "CPU Total", "CPU Max", "GPU Core", "GPU Power", "GPU Memory Dedicated", "Core #1", "RAM Used", "RAM Game Used" }
                .SelectMany(name => new[] { "Temperature", "Power", "Load", "Clock", "Data" }.Select(type => (Name: name, Type: type)))
                .Select((sensor, index) => SensorOverlayEntryFactory.Create(CreateSensor($"/lpc/ec/{sensor.Type.ToLowerInvariant()}/{index}", sensor.Name, "0_0_0_0_0", sensor.Type)))
                .ToArray();
            entries[0].ShowOnOverlay = true;

            new OverlayTemplateService(Mock.Of<ISensorService>()).ApplyTemplate(template, entries);

            Assert.IsFalse(entries.Any(entry => entry.ShowOnOverlay));
        }

        [TestMethod]
        [DataRow("Mainboard VRM", "VRM")]
        [DataRow("Mainboard VRM (est.)", "VRM")]
        [DataRow("Mainboard CPU Fan (est.)", "CPU Fan")]
        [DataRow("Mainboard System Fan #5 / Pump", "System Fan #5 / Pump")]
        [DataRow("Mainboard +12V", "+12V")]
        [DataRow("Mainboard CPU", "MB CPU")]
        [DataRow("Mainboard System #1", "MB System #1")]
        [DataRow("Mainboard CPU VDDIO Memory", "MB CPU VDDIO Memory")]
        public void LabelsAreShortAndDoNotJoinTheRowsOfTheProcessor(string name, string label)
            => Assert.AreEqual(label, SensorOverlayEntryFactory.GetGroupName(CreateSensor("/lpc/nct6798d/0/temperature/0", name, "0_0_0_0_0")));

        /// <summary>
        /// The first start after the update: the saved profile knows nothing of the mainboard.
        /// </summary>
        [TestMethod]
        public async Task ASavedProfileGetsTheMainboardInOrderBehindTheDrives()
        {
            var drive = CreateSensor("/nvme/0/temperature/0", "Drive Temperature", "0_1_0", "Temperature", "Storage");
            var cpu = CreateSensor("/amdcpu/0/power/0", "CPU Package", "2_1_0", "Power", "Cpu");
            // The user has put a metric first and the drive before the processor.
            WriteProfile(CreateMetric("OnlineP1"), Create(drive), Create(cpu), CreateMetric("OnlineAverage"));
            var board = MainboardSensorDemandTest.CreateBoard(MainboardSensorDemandTest.CreateChip(), null)
                .SubHardware.SelectMany(hardware => hardware.Sensors).Select(SensorEntry.FromSensor).ToArray();

            var entries = (await CreateProvider(board.Append(drive).Append(cpu).ToArray()).GetOverlayEntries(false)).ToList();
            var mainboard = entries.Where(entry => entry.OverlayEntryType == EOverlayEntryType.Mainboard).ToArray();

            CollectionAssert.AreEqual(board.OrderBy(sensor => sensor.SortKey, new SortKeyComparer()).Select(sensor => sensor.Identifier).ToArray(),
                mainboard.Select(entry => entry.Identifier).ToArray(), "Sorted without the user's help.");
            Assert.IsFalse(mainboard.Any(entry => entry.ShowOnOverlay));
            Assert.AreEqual(drive.Identifier, entries[entries.IndexOf(mainboard[0]) - 1].Identifier);
            Assert.IsTrue(entries.IndexOf(mainboard[^1]) < entries.FindIndex(entry => entry.Identifier == "OnlineAverage"));

            var saved = new[] { "OnlineP1", drive.Identifier, cpu.Identifier, "OnlineAverage" };
            CollectionAssert.AreEqual(saved, entries.Select(entry => entry.Identifier).Where(saved.Contains).ToArray(), "The order of the user stays.");
        }

        /// <summary>
        /// The Overlay tab applies a format to all entries of a type. Asked of the service itself, without its hardware.
        /// </summary>
        [TestMethod]
        [DataRow("temperature/Mainboard VRM", "Mainboard Temperature")]
        [DataRow("fan/Mainboard CPU Fan", "Mainboard Fan")]
        [DataRow("voltage/Mainboard +12V", "Mainboard Voltage")]
        public void AFormatAppliesToTheMainboardAlone(string sensor, string expected)
        {
            var service = (SensorService)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SensorService));
            Assert.AreEqual(expected, service.GetSensorTypeString(EOverlayEntryType.Mainboard, "Nuvoton NCT6798D/" + sensor));
            Assert.AreNotEqual(expected, service.GetSensorTypeString(EOverlayEntryType.GPU, "NVIDIA GeForce RTX 5090/" + sensor));
        }

        [TestMethod]
        public void SortingByTypePutsTheMainboardBetweenDrivesAndMetrics()
        {
            var types = new[] { EOverlayEntryType.CX, EOverlayEntryType.GPU, EOverlayEntryType.CPU, EOverlayEntryType.RAM, EOverlayEntryType.HDD,
                EOverlayEntryType.Mainboard, EOverlayEntryType.OnlineMetric, EOverlayEntryType.Undefined };
            CollectionAssert.AreEqual(types, types.Reverse().OrderBy(OverlayUtils.GetTypeSortOrder).ToArray());
        }

        private static OverlayEntryWrapper Create(SensorEntry sensor) => (OverlayEntryWrapper)SensorOverlayEntryFactory.Create(sensor);

        private static OverlayEntryWrapper CreateMetric(string identifier) => new(identifier)
        {
            OverlayEntryType = EOverlayEntryType.OnlineMetric,
            Description = identifier,
            GroupName = identifier,
            ShowOnOverlayIsEnabled = true,
            IsEntryEnabled = true
        };

        [TestMethod]
        public async Task AChosenEstimateSurvivesTheNameFromATable()
        {
            var saved = (OverlayEntryWrapper)SensorOverlayEntryFactory.Create(CreateSensor("/lpc/nct6799d/0/temperature/1", "Mainboard VRM (est.)", "0_1_0_0_1"));
            saved.ShowOnOverlay = true;
            saved.Color = "123456";
            WriteProfile(saved);

            var loaded = (await CreateProvider(CreateSensor("/lpc/nct6799d/0/temperature/1", "Mainboard VRM", "0_1_0_0_1")).GetOverlayEntries(false))
                .Single(entry => entry.OverlayEntryType == EOverlayEntryType.Mainboard);

            Assert.AreEqual("Mainboard VRM (°C)", loaded.Description);
            Assert.IsTrue(loaded.ShowOnOverlay);
            Assert.AreEqual("123456", loaded.Color);
        }

        [TestMethod]
        [DataRow("de", "Mainboard CPU Optional Fan (est.) (RPM)", "Mainboard CPU-Lüfter (optional) (geschätzt) (U/min)")]
        [DataRow("de", "Mainboard Chassis Fan #2 (RPM)", "Mainboard Gehäuselüfter #2 (U/min)")]
        [DataRow("de", "Mainboard CMOS Battery (V)", "Mainboard CMOS-Batterie (V)")]
        [DataRow("en", "Mainboard VRM (est.) (°C)", "Mainboard VRM (est.) (°C)")]
        public void NamesAreTranslated(string language, string name, string expected)
        {
            string former = CxLang.Instance.OverlayLanguage;
            try
            {
                CxLang.Instance.SetOverlayLanguage(language);
                Assert.AreEqual(expected, CxLang.Instance.TranslateOverlay(name));
            }
            finally
            {
                CxLang.Instance.SetOverlayLanguage(former);
            }
        }

        private static SensorEntry CreateSensor(string identifier, string name, string sortKey, string sensorType = "Temperature", string hardwareType = "SuperIO") => new SensorEntry
        {
            Identifier = identifier,
            SortKey = sortKey,
            Name = name,
            HardwareName = hardwareType == "Storage" ? "Samsung SSD 990 PRO" : "Nuvoton NCT6798D",
            HardwareType = hardwareType,
            SensorType = sensorType
        };

        private void WriteProfile(params OverlayEntryWrapper[] entries)
            => File.WriteAllText(Path.Combine(_configFolder, "OverlayEntryConfiguration_0.json"),
                JsonConvert.SerializeObject(new OverlayEntryPersistence { OverlayEntries = entries.ToList() }));

        private OverlayEntryProvider CreateProvider(params SensorEntry[] sensors)
        {
            var core = new OverlayEntryCore();
            foreach (var sensor in sensors)
                core.OverlayEntryDict.TryAdd(sensor.Identifier, SensorOverlayEntryFactory.Create(sensor));
            core.OverlayEntryCoreCompletionSource.SetResult(true);

            var appConfiguration = new Mock<IAppConfiguration>();
            appConfiguration.Setup(x => x.OverlayEntryConfigurationFile).Returns(0);
            appConfiguration.Setup(x => x.HardwareInfoSource).Returns("Auto");
            appConfiguration.Setup(x => x.OnValueChanged).Returns(Observable.Never<(string key, object value)>());

            var eventAggregator = new Mock<IEventAggregator>();
            eventAggregator.Setup(x => x.GetEvent<PubSubEvent<ViewMessages.OptionPopupClosed>>())
                .Returns(new PubSubEvent<ViewMessages.OptionPopupClosed>());

            var rtssService = new Mock<IRTSSService>();
            rtssService.Setup(x => x.ProcessIdStream).Returns(new BehaviorSubject<int>(0));
            rtssService.Setup(x => x.GetCurrentFramerate(It.IsAny<int>())).Returns(Tuple.Create(0.0, 0.0));

            var hookStatus = new Mock<IHookOverlayStatusService>();
            hookStatus.Setup(x => x.Current).Returns(new HookOverlayStatus(EHookOverlayStatus.Disabled));
            hookStatus.Setup(x => x.StatusStream).Returns(Observable.Never<HookOverlayStatus>());

            return new OverlayEntryProvider(_sensorService, appConfiguration.Object, eventAggregator.Object,
                Mock.Of<IOnlineMetricService>(), Mock.Of<ISystemInfo>(), rtssService.Object,
                Mock.Of<ISensorConfig>(), core, Mock.Of<IThreadAffinityController>(),
                Mock.Of<IPathService>(service => service.ConfigFolder == _configFolder),
                hookStatus.Object, Mock.Of<ILogger<OverlayEntryProvider>>(), () => Array.Empty<DetectedDisplay>());
        }
    }
}
