using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.Monitoring.Contracts;
using CapFrameX.Sensor;
using CapFrameX.Test.Mocks;
using CapFrameX.ViewModel;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Prism.Events;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>
    /// The info tab leases the sensors it shows (<see cref="ISensorConfig.AcquireSensors"/>) - and
    /// with them the sensor evaluation loop - only while its output can actually be seen: the tab
    /// is the active view and the shell is neither minimized nor hidden to the tray.
    /// Window focus must play no role (CapFrameX on a second monitor with a game focused
    /// on the first display keeps updating).
    /// </summary>
    [TestClass]
    public class InfoViewModelSensorGatingTest
    {
        private Mock<ISensorConfig> _sensorConfig;
        private IAppConfiguration _appConfiguration;
        private readonly List<Func<IReadOnlySet<string>>> _leases = new();
        private EventAggregator _eventAggregator;
        private InfoViewModel _viewModel;

        [TestInitialize]
        public void Setup()
        {
            _sensorConfig = new Mock<ISensorConfig>();
            _sensorConfig.Setup(config => config.AcquireSensors(It.IsAny<Func<IReadOnlySet<string>>>()))
                .Returns((Func<IReadOnlySet<string>> identifiers) =>
                {
                    _leases.Add(identifiers);
                    return Disposable.Create(() => _leases.Remove(identifiers));
                });

            var appConfiguration = new Mock<IAppConfiguration>();
            appConfiguration.Setup(config => config.OnValueChanged)
                .Returns(Observable.Never<(string key, object value)>());

            _eventAggregator = new EventAggregator();

            _appConfiguration = appConfiguration.Object;
            _viewModel = CreateViewModel(new MockSensorService(seed: 42));
        }

        private InfoViewModel CreateViewModel(ISensorService sensorService)
        {
            return new InfoViewModel(
                sensorService,
                _sensorConfig.Object,
                new Mock<ISystemInfo>().Object,
                _appConfiguration,
                new Mock<IRTSSService>().Object,
                new Mock<IAppVersionProvider>().Object,
                _eventAggregator,
                new Mock<ILogger<InfoViewModel>>().Object);
        }

        private bool IsTelemetryArmed
        {
            get
            {
                Assert.IsTrue(_leases.Count <= 1, "One lease at a time.");
                _sensorConfig.Verify(config => config.AcquireAllSensors(), Times.Never);
                return _leases.Count == 1;
            }
        }

        private void PublishShellVisibility(bool isContentVisible)
        {
            _eventAggregator.GetEvent<PubSubEvent<AppMessages.ShellVisibilityChanged>>()
                .Publish(new AppMessages.ShellVisibilityChanged(isContentVisible));
        }

        [TestMethod]
        public void Startup_ViewActiveAndShellVisible_TelemetryArmed()
        {
            // The info tab is the startup page; the initial activation raises no
            // OnNavigatedTo, so the constructor itself has to arm the telemetry.
            Assert.IsTrue(IsTelemetryArmed);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void OnlyTheSensorsOnTheTabAreLeased(bool hasMaxClock)
        {
            // The names LibreHardwareMonitor gives them. The tab shows the first group.
            var shown = new List<ISensorEntry>
            {
                Sensor("Cpu", "Load", "CPU Total"), Sensor("Cpu", "Power", "CPU Package"), Sensor("Cpu", "Temperature", "CPU Package (Tctl/Tdie)"),
                Sensor("GpuNvidia", "Load", "GPU Core"), Sensor("GpuNvidia", "Temperature", "GPU Core"), Sensor("GpuNvidia", "Clock", "GPU Core"),
                Sensor("GpuNvidia", "Power", "GPU Power"), Sensor("GpuNvidia", "Data", "GPU Memory Dedicated"), Sensor("GpuNvidia", "Data", "GPU Memory Total"),
                Sensor("Memory", "Load", "RAM Usage"), Sensor("Memory", "Data", "RAM Used"), Sensor("Memory", "Data", "RAM Available")
            };
            var coreClock = Sensor("Cpu", "Clock", "Core #1 P");
            var others = new List<ISensorEntry>
            {
                Sensor("Cpu", "Load", "CPU Max"), Sensor("Cpu", "Clock", "Core #1 P (Effective)"), Sensor("Cpu", "Voltage", "CPU Core"),
                Sensor("GpuNvidia", "Fan", "GPU Fan 1"), Sensor("GpuNvidia", "Voltage", "GPU Core"), Sensor("GpuNvidia", "Factor", "GPU Power Limit"),
                Sensor("Storage", "Temperature", "Drive Temperature"), Sensor("Memory", "Temperature", "DIMM #1"),
                Sensor("SuperIO", "Temperature", "Mainboard VRM"), Sensor("EmbeddedController", "Temperature", "Mainboard CPU Package")
            };
            if (hasMaxClock)
            {
                shown.Add(Sensor("Cpu", "Clock", "CPU Max"));
                others.Add(coreClock);
            }
            else
            {
                // The clocks of the cores only stand in for a missing maximum.
                shown.Add(coreClock);
            }

            var service = new Mock<ISensorService>();
            var detected = new TaskCompletionSource<bool>();
            service.Setup(x => x.SensorSnapshotStream).Returns(Observable.Never<(DateTime, Dictionary<ISensorEntry, float>)>());
            service.Setup(x => x.SensorServiceCompletionSource).Returns(detected);
            service.Setup(x => x.GetSensorEntries()).ReturnsAsync(shown.Concat(others).ToList());
            _leases.Clear();
            _viewModel = CreateViewModel(service.Object);
            Assert.AreEqual(0, _leases.Single()().Count, "Before the hardware is known no sensor is named - and not all of them either.");

            detected.SetResult(true);
            Assert.IsTrue(SpinWait.SpinUntil(() => _leases.Single()().Count > 0, TimeSpan.FromSeconds(10)));

            CollectionAssert.AreEquivalent(shown.Select(entry => entry.Identifier).ToArray(), _leases.Single()().ToArray());
        }

        /// <summary>
        /// The look at the sensors reads the hardware, and the setting changes on the thread of the interface.
        /// </summary>
        [TestMethod]
        public void AnotherAdapterIsLookedUpBesideTheInterface()
        {
            using var changes = new System.Reactive.Subjects.Subject<(string key, object value)>();
            var configuration = new Mock<IAppConfiguration>();
            configuration.Setup(config => config.OnValueChanged).Returns(changes);
            _appConfiguration = configuration.Object;

            var threads = new System.Collections.Concurrent.ConcurrentQueue<int>();
            var detected = new TaskCompletionSource<bool>();
            detected.SetResult(true);
            var service = new Mock<ISensorService>();
            service.Setup(x => x.SensorSnapshotStream).Returns(Observable.Never<(DateTime, Dictionary<ISensorEntry, float>)>());
            service.Setup(x => x.SensorServiceCompletionSource).Returns(detected);
            service.Setup(x => x.GetSensorEntries()).Returns(() =>
            {
                threads.Enqueue(Environment.CurrentManagedThreadId);
                return Task.FromResult<IEnumerable<ISensorEntry>>(new List<ISensorEntry>());
            });
            _viewModel = CreateViewModel(service.Object);
            Assert.IsTrue(SpinWait.SpinUntil(() => threads.Count == 1 && changes.HasObservers, TimeSpan.FromSeconds(10)));

            changes.OnNext((nameof(IAppConfiguration.GraphicsAdapter), "Auto"));

            Assert.IsTrue(SpinWait.SpinUntil(() => threads.Count == 2, TimeSpan.FromSeconds(10)));
            Assert.AreNotEqual(Environment.CurrentManagedThreadId, threads.Last());
        }

        /// <summary>
        /// Every value of the tab comes from its own sensor, whatever else is evaluated. Boards have a "CPU Package" too.
        /// </summary>
        [TestMethod]
        public void EveryLiveValueShowsItsSensor()
        {
            var values = new Dictionary<ISensorEntry, float>
            {
                [Sensor("EmbeddedController", "Temperature", "Mainboard CPU Package")] = 99, [Sensor("SuperIO", "Voltage", "Mainboard Vcore")] = 98,
                [Sensor("Cpu", "Load", "CPU Total")] = 11, [Sensor("Cpu", "Power", "CPU Package")] = 12, [Sensor("Cpu", "Temperature", "CPU Package (Tctl/Tdie)")] = 13,
                [Sensor("Cpu", "Clock", "Core #1 P")] = 5000, [Sensor("Cpu", "Clock", "Core #2 P")] = 5100, [Sensor("Cpu", "Clock", "Core #3 P (Effective)")] = 5900,
                [Sensor("GpuNvidia", "Load", "GPU Core")] = 21, [Sensor("GpuNvidia", "Power", "GPU Power")] = 22, [Sensor("GpuNvidia", "Temperature", "GPU Core")] = 23,
                [Sensor("GpuNvidia", "Clock", "GPU Core")] = 2400, [Sensor("GpuNvidia", "Data", "GPU Memory Dedicated")] = 6, [Sensor("GpuNvidia", "Data", "GPU Memory Total")] = 24,
                [Sensor("Memory", "Data", "RAM Used")] = 8, [Sensor("Memory", "Data", "RAM Available")] = 24
            };

            Show(values);
            CollectionAssert.AreEqual(new[] { "11%", "12 W", "13 °C", "5100 MHz" },
                new[] { _viewModel.CpuLoadText, _viewModel.CpuPowerText, _viewModel.CpuTempText, _viewModel.CpuClockText });
            CollectionAssert.AreEqual(new[] { "21%", "22 W", "23 °C", "2400 MHz" },
                new[] { _viewModel.GpuLoadText, _viewModel.GpuPowerText, _viewModel.GpuTempText, _viewModel.GpuClockText });
            Assert.IsTrue(_viewModel.GpuVramText.StartsWith("6.0") && _viewModel.GpuVramText.Contains("24"), _viewModel.GpuVramText);
            CollectionAssert.AreEqual(new[] { "25%", "8.0 GB", "24.0 GB" },
                new[] { _viewModel.RamLoadText, _viewModel.RamUsedText, _viewModel.RamAvailableText });

            values.Add(Sensor("Cpu", "Clock", "CPU Max"), 5300);
            Show(values);
            Assert.AreEqual("5300 MHz", _viewModel.CpuClockText, "The clocks of the cores only stand in for a missing maximum.");
        }

        // The tab takes the values over on the dispatcher of its thread, at most once per sample.
        private void Show(Dictionary<ISensorEntry, float> values)
        {
            using var snapshots = new System.Reactive.Subjects.Subject<(DateTime, Dictionary<ISensorEntry, float>)>();
            var service = new Mock<ISensorService>();
            service.Setup(x => x.SensorSnapshotStream).Returns(snapshots);
            service.Setup(x => x.SensorServiceCompletionSource).Returns(new TaskCompletionSource<bool>());
            _viewModel = CreateViewModel(service.Object);

            bool isShown = false;
            _viewModel.PropertyChanged += (_, e) => isShown |= e.PropertyName == nameof(InfoViewModel.RamAvailableText);
            var frame = new System.Windows.Threading.DispatcherFrame();
            var started = System.Diagnostics.Stopwatch.StartNew();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            timer.Tick += (_, _) => frame.Continue = !isShown && started.Elapsed < TimeSpan.FromSeconds(10);
            snapshots.OnNext((DateTime.UtcNow, values));
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            timer.Stop();
            Assert.IsTrue(isShown, "The values never arrived.");
        }

        private static ISensorEntry Sensor(string hardwareType, string sensorType, string name) => new SensorEntry
        {
            Identifier = $"/{hardwareType}/{sensorType}/{name}",
            HardwareType = hardwareType,
            SensorType = sensorType,
            Name = name
        };

        [TestMethod]
        public void ShellMinimized_TelemetryPaused_RestoredOnShow()
        {
            PublishShellVisibility(false);
            Assert.IsFalse(IsTelemetryArmed, "Minimized/hidden shell must pause the telemetry.");

            PublishShellVisibility(true);
            Assert.IsTrue(IsTelemetryArmed, "Restoring the shell must resume the telemetry.");
        }

        [TestMethod]
        public void OtherTabActive_TelemetryPaused_RestoredOnNavigateBack()
        {
            _viewModel.OnNavigatedFrom(null);
            Assert.IsFalse(IsTelemetryArmed, "An inactive info tab must pause the telemetry.");

            _viewModel.OnNavigatedTo(null);
            Assert.IsTrue(IsTelemetryArmed, "Navigating back must resume the telemetry.");
        }

        [TestMethod]
        public void ShellRestored_WhileOtherTabActive_TelemetryStaysPaused()
        {
            _viewModel.OnNavigatedFrom(null);
            PublishShellVisibility(false);
            PublishShellVisibility(true);

            Assert.IsFalse(IsTelemetryArmed,
                "A visible shell alone must not arm the telemetry while another tab is active.");
        }

        [TestMethod]
        public void NavigateBack_WhileShellMinimized_TelemetryStaysPaused()
        {
            PublishShellVisibility(false);
            _viewModel.OnNavigatedFrom(null);
            _viewModel.OnNavigatedTo(null);

            Assert.IsFalse(IsTelemetryArmed,
                "An active info tab alone must not arm the telemetry while the shell is minimized.");
        }
    }
}
