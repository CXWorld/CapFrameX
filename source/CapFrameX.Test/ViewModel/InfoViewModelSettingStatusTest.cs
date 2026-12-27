using System;
using System.Collections.Generic;
using System.Reactive.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Monitoring.Contracts;
using CapFrameX.Test.Localization;
using CapFrameX.ViewModel;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Prism.Events;
using Status = CapFrameX.Contracts.Data.ESystemInfoTertiaryStatus;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>Resizable BAR, HAGS and Game Mode in words, beside the dots of the Info page.</summary>
    [TestClass]
    [DoNotParallelize]
    public class InfoViewModelSettingStatusTest
    {
        private const string Green = "#4CAF50";
        private const string Orange = "#FF9800";
        private const string Gray = "#757575";

        [TestMethod]
        [DataRow(Status.Enabled, "StateViewModelSystemStatus_On", Green)]
        [DataRow(Status.Disabled, "StateViewModelSystemStatus_Off", Orange)]
        [DataRow(Status.Error, "InfoViewModel_Unknown", Gray)]
        public void HagsAndGameMode_AreNamedLikeTheirDot(Status status, string textKey, string color)
        {
            using var subscriptions = new CxLangSubscriptions();
            var systemInfo = new Mock<ISystemInfo>();
            systemInfo.SetupGet(info => info.HardwareAcceleratedGPUSchedulingStatus).Returns(status);
            systemInfo.SetupGet(info => info.GameModeStatus).Returns(status);

            var model = NewInfoPage(systemInfo.Object);

            Assert.AreEqual(CxLang.T(textKey), model.HagsStatusText);
            Assert.AreEqual(CxLang.T(textKey), model.GameModeStatusText);
            Assert.AreEqual(color, model.HagsStatusColor);
            Assert.AreEqual(color, model.GameModeStatusColor);
        }

        [TestMethod]
        [DataRow(EResizableBarStatus.Enabled, "StateViewModelSystemStatus_On", "InfoViewModel_Enabled", Green, "LimeGreen")]
        [DataRow(EResizableBarStatus.Partial, "StateViewModelSystemStatus_Partial", "StateViewModelSystemStatus_Partial", Orange, "Orange")]
        [DataRow(EResizableBarStatus.Disabled, "StateViewModelSystemStatus_Off", "InfoViewModel_Disabled", Orange, "Orange")]
        [DataRow(EResizableBarStatus.NotApplicable, "StateViewModelSystemStatus_NotApplicable", "StateViewModelSystemStatus_NotApplicable", Gray, "Gray")]
        [DataRow(EResizableBarStatus.Unknown, "InfoViewModel_Unknown", "InfoViewModel_Unknown", Gray, "Gray")]
        public void ResizableBar_ReadsTheSameOnTheInfoPageInTheStatusBarAndInTheReport(
            EResizableBarStatus status, string textKey, string reportKey, string dot, string statusBar)
        {
            using var subscriptions = new CxLangSubscriptions();
            var systemInfo = new Mock<ISystemInfo>();
            systemInfo.SetupGet(info => info.ResizableBarStatus).Returns(status);
            systemInfo.SetupGet(info => info.ResizableBarHardwareStatus).Returns(Status.Error);
            systemInfo.SetupGet(info => info.ResizableBarD3DStatus).Returns(Status.Error);
            systemInfo.SetupGet(info => info.ResizableBarVulkanStatus).Returns(Status.Error);
            // The status properties need only the system info.
            var bar = (StateViewModel)RuntimeHelpers.GetUninitializedObject(typeof(StateViewModel));
            typeof(StateViewModel).GetField("_systemInfo", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(bar, systemInfo.Object);

            var model = NewInfoPage(systemInfo.Object);

            Assert.AreEqual(CxLang.T(textKey), bar.ResizableBarStatus);
            Assert.AreEqual(CxLang.T(textKey), model.ResizableBarStatusText);
            Assert.AreEqual(CxLang.T(reportKey), InfoViewModel.DescribeStatus(status));
            Assert.AreEqual(dot, model.ResizableBarStatusColor);
            Assert.AreEqual(statusBar, bar.ResizableBarStatusColor);
            // An integrated GPU has no readings, but the tool tip still says why.
            Assert.AreEqual(status == EResizableBarStatus.NotApplicable, bar.HasResizableBarDetails);
        }

        private static InfoViewModel NewInfoPage(ISystemInfo systemInfo)
        {
            var sensorService = new Mock<ISensorService>();
            sensorService.Setup(service => service.SensorServiceCompletionSource).Returns(new TaskCompletionSource<bool>());
            sensorService.Setup(service => service.SensorSnapshotStream)
                .Returns(Observable.Never<(DateTime, Dictionary<ISensorEntry, float>)>());
            var configuration = new Mock<IAppConfiguration>();
            configuration.Setup(config => config.OnValueChanged).Returns(Observable.Never<(string key, object value)>());

            var model = new InfoViewModel(sensorService.Object, Mock.Of<ISensorConfig>(), systemInfo, configuration.Object,
                Mock.Of<IRTSSService>(), Mock.Of<IAppVersionProvider>(), new EventAggregator(), NullLogger<InfoViewModel>.Instance);
            typeof(InfoViewModel).GetMethod("UpdateSystemStatus", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(model, null);
            return model;
        }
    }
}
