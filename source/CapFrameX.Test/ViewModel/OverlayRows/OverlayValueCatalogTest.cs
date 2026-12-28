using System.Collections.Generic;
using System.Linq;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Overlay;
using CapFrameX.Sensor;
using CapFrameX.ViewModel.OverlayRows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.ViewModel.OverlayRows
{
    [TestClass]
    [DoNotParallelize]
    public class OverlayValueCatalogTest
    {
        private string _uiLanguage;
        private string _overlayLanguage;

        [TestInitialize]
        public void Initialize()
        {
            _uiLanguage = CxLang.Instance.UiLanguage;
            _overlayLanguage = CxLang.Instance.OverlayLanguage;
            SetLanguages("en", "en");
        }

        [TestCleanup]
        public void Cleanup() => SetLanguages(_uiLanguage, _overlayLanguage);

        [TestMethod]
        [DataRow("cpu temp", "/amdcpu/0/temperature/2")]
        [DataRow("TEMP  cpu ", "/amdcpu/0/temperature/2")]
        [DataRow("temp", "/amdcpu/0/temperature/2 /gpu-nvidia/0/temperature/0 /nvme/0/temperature/0")]
        [DataRow("gpu clock", "/gpu-nvidia/0/clock/0")]
        [DataRow("ram used", "/ram/data/0")]
        [DataRow("storage temp", "/nvme/0/temperature/0")]
        [DataRow("fps", "Framerate")]
        [DataRow("cpu bicycle", "")]
        public void Search_FindsValuesWithAllWords(string text, string expected) => Assert.AreEqual(expected, Search(text));

        [TestMethod]
        [DataRow("de", "de", "cpu temperatur", "/amdcpu/0/temperature/2")]
        [DataRow("de", "de", "takt gpu", "/gpu-nvidia/0/clock/0")]
        [DataRow("de", "de", "datenträger temp", "/nvme/0/temperature/0")]
        [DataRow("de", "en", "cpu temperatur", "/amdcpu/0/temperature/2", DisplayName = "names of the overlay in English")]
        [DataRow("en", "de", "cpu temperatur", "/amdcpu/0/temperature/2", DisplayName = "names of the overlay in German")]
        [DataRow("ru", "ru", "цп температура", "/amdcpu/0/temperature/2")]
        [DataRow("ko", "ko", "gpu 온도", "/gpu-nvidia/0/temperature/0")]
        [DataRow("es", "es", "gpu reloj", "/gpu-nvidia/0/clock/0")]
        [DataRow("pt", "pt", "cpu temperatura", "/amdcpu/0/temperature/2")]
        [DataRow("ru", "ru", "гп частота", "/gpu-nvidia/0/clock/0")]
        [DataRow("ko", "ko", "gpu 클럭", "/gpu-nvidia/0/clock/0")]
        [DataRow("zh", "zh", "gpu 频率", "/gpu-nvidia/0/clock/0")]
        [DataRow("de", "de", "cpu temperature", "/amdcpu/0/temperature/2", DisplayName = "English still works")]
        public void Search_KnowsTheLanguageOfThePage(string uiLanguage, string overlayLanguage, string text, string expected)
        {
            SetLanguages(uiLanguage, overlayLanguage);
            Assert.AreEqual(expected, Search(text));
        }

        private static string Search(string text)
        {
            var catalog = new OverlayValueCatalog();
            catalog.SetEntries(CreateEntries());
            catalog.SearchText = text;
            return string.Join(" ", Values(catalog).Order());
        }

        private static IEnumerable<string> Values(OverlayValueCatalog catalog)
            => catalog.Items.Where(item => item.IsValue).Select(item => item.Entries[0].Identifier);

        private static List<IOverlayEntry> CreateEntries() => new()
        {
            CreateSensor("/amdcpu/0/temperature/2", "CCD1 (Tdie)", "AMD Ryzen 7 8840HS w/ Radeon 780M Graphics", "Cpu", "Temperature"),
            CreateSensor("/amdcpu/0/clock/5", "Core #1", "AMD Ryzen 7 8840HS w/ Radeon 780M Graphics", "Cpu", "Clock"),
            CreateSensor("/gpu-nvidia/0/temperature/0", "GPU Core", "NVIDIA GeForce RTX 5090", "GpuNvidia", "Temperature"),
            CreateSensor("/gpu-nvidia/0/clock/0", "GPU Core", "NVIDIA GeForce RTX 5090", "GpuNvidia", "Clock"),
            // A sensor without a hardware name has no stable identifier.
            CreateSensor("/ram/data/0", "RAM Used", null, "Memory", "Data"),
            CreateSensor("/ram/data/1", "RAM Available", null, "Memory", "Data"),
            CreateSensor("/nvme/0/temperature/0", "Drive", "Samsung SSD 990 PRO", "Storage", "Temperature"),
            new OverlayEntryWrapper("Framerate")
            {
                Description = "Framerate", GroupName = "<APP>", OverlayEntryType = EOverlayEntryType.CX, ValueUnitFormat = "FPS"
            }
        };

        private static IOverlayEntry CreateSensor(string identifier, string name, string hardwareName, string hardwareType, string sensorType)
            => SensorOverlayEntryFactory.Create(new SensorEntry
            {
                Identifier = identifier, SortKey = "0_0", Name = name, HardwareName = hardwareName, HardwareType = hardwareType,
                SensorType = sensorType
            });

        private static void SetLanguages(string uiLanguage, string overlayLanguage)
        {
            CxLang.Instance.SetUiLanguage(uiLanguage);
            CxLang.Instance.SetOverlayLanguage(overlayLanguage);
        }
    }
}
