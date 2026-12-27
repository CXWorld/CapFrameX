using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Data;
using CapFrameX.Sensor;
using CapFrameX.Test.Localization;
using CapFrameX.ViewModel;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Prism.Events;
using System.Linq;
using System.Threading.Tasks;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>
    /// "CPU thread loads" and "CPU core clocks" looked for "CPU Core" in the name, but the sensors are
    /// called "Core #1 P Thread #1", so the buttons did nothing.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class SensorGroupControlTest
    {
        private static readonly (string Name, string Type)[] Sensors =
        {
            ("CPU Total", "Load"), ("Core #1 P Thread #1", "Load"), ("Core #1 P Thread #2", "Load"), ("Core #2 E", "Load"),
            ("CPU Max Clock", "Clock"), ("Core #1 P", "Clock"), ("Core #2 E", "Clock"), ("Core #1 P Thread #1 (Effective)", "Clock"),
            ("Core #1 P", "Temperature"), ("CPU Package", "Power"), ("CPU Package (Tctl/Tdie)", "Temperature"), ("CPU (Tctl)", "Temperature"), ("CPU (Tdie)", "Temperature"), ("GPU Core", "Load"), ("GPU Core", "Clock")
        };

        [TestMethod]
        public void ThreadLoads_AreSwitchedTogether()
        {
            using var subscriptions = new CxLangSubscriptions();
            var model = CreateModel();

            model.SensorSubModelGroupControl.CheckCpuThreadLoads.Execute(null);
            AssertLogged(model, "Load Core #1 P Thread #1", "Load Core #1 P Thread #2", "Load Core #2 E");

            model.SensorSubModelGroupControl.UncheckCpuThreadLoads.Execute(null);
            AssertLogged(model);
        }

        [TestMethod]
        public void CoreClocks_AreSwitchedTogether()
        {
            using var subscriptions = new CxLangSubscriptions();
            var model = CreateModel();

            model.SensorSubModelGroupControl.CheckCpuCoreClocks.Execute(null);
            AssertLogged(model, "Clock Core #1 P", "Clock Core #2 E");

            model.SensorSubModelGroupControl.UncheckCpuCoreClocks.Execute(null);
            AssertLogged(model);
        }

        // Ryzen processors name their temperature "CPU Package (Tctl/Tdie)"; those whose Tctl has an offset,
        // such as the 1700X and 2700X, have "CPU (Tdie)" instead.
        [TestMethod]
        public void CpuBasics_ContainTheTemperatureOfRyzenProcessors()
        {
            using var subscriptions = new CxLangSubscriptions();
            var model = CreateModel();

            model.SensorSubModelGroupControl.CheckCpuBasics.Execute(null);
            AssertLogged(model, "Load CPU Total", "Clock CPU Max Clock", "Power CPU Package", "Temperature CPU Package (Tctl/Tdie)", "Temperature CPU (Tdie)");

            model.SensorSubModelGroupControl.UncheckCpuBasics.Execute(null);
            AssertLogged(model);
        }

        private static void AssertLogged(SensorViewModel model, params string[] expected)
            => CollectionAssert.AreEqual(expected, model.SensorEntries.Where(entry => entry.UseForLogging)
                .Select(entry => $"{entry.SensorType} {entry.Name}").ToArray());

        private static SensorViewModel CreateModel()
        {
            var service = new Mock<ISensorService>();
            service.SetupGet(sensors => sensors.SensorServiceCompletionSource).Returns(new TaskCompletionSource<bool>());
            var model = new SensorViewModel(Mock.Of<IAppConfiguration>(), new EventAggregator(), service.Object,
                Mock.Of<IPathService>(), Mock.Of<ISensorEntryProvider>(), NullLogger<SensorViewModel>.Instance,
                null, null, new ApplicationState());
            foreach (var (name, type) in Sensors)
                model.SensorEntries.Add(new SensorEntryWrapper { Name = name, SensorType = type, HardwareType = "Cpu", Identifier = $"/{type}/{name}" });
            return model;
        }
    }
}
