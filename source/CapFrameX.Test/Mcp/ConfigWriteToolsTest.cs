using System;
using System.Linq;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Mcp.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.Mcp
{
    [TestClass]
    public class ConfigWriteToolsTest
    {
        [TestMethod]
        [DataRow("FpsValuesRoundingDigits")]
        [DataRow("IntervalAverageWindowTime")]
        [DataRow("MovingAverageWindowSize")]
        [DataRow("PmdChartRefreshPeriod")]
        [DataRow("UsePmdDataLogging")]
        public void GetConfig_ListsTheSettingsOfTheBaseInterfaces(string name)
        {
            var property = Tools(Settings()).GetConfig(name).Properties.Single();

            Assert.AreEqual(name, property.Name);
            Assert.IsTrue(property.Settable);
        }

        [TestMethod]
        public void SetConfig_ChangesASettingOfABaseInterface()
        {
            var settings = Settings();
            settings.FpsValuesRoundingDigits = 1;

            var result = Tools(settings).SetConfig("fpsValuesRoundingDigits", "2");

            Assert.AreEqual(2, settings.FpsValuesRoundingDigits);
            Assert.AreEqual("1", result.OldValue);
            Assert.AreEqual("2", result.NewValue);
        }

        [TestMethod]
        [DataRow("FpsValuesRoundingDigits", "-1")]
        [DataRow("FpsValuesRoundingDigits", "16")]
        [DataRow("IntervalAverageWindowTime", "0")]
        [DataRow("OSDRefreshPeriod", "0")]
        [DataRow("SensorLoggingRefreshPeriod", "-1")]
        [DataRow("MetricInterval", "0")]
        [DataRow("PmdChartRefreshPeriod", "-5")]
        [DataRow("PmdMetricRefreshPeriod", "0")]
        [DataRow("DownSamplingMode", "\"Foo\"")]
        [DataRow("downSamplingMode", "\"1\"")]
        [DataRow("DownSamplingMode", "null")]
        public void SetConfig_RefusesAValueTheAppCannotUse(string name, string value)
        {
            var settings = Settings();
            settings.DownSamplingMode = "Average";
            var tools = Tools(settings);
            string before = Value(tools, name);

            Assert.ThrowsExactly<ArgumentException>(() => tools.SetConfig(name, value));

            Assert.AreEqual(before, Value(tools, name));
        }

        [TestMethod]
        [DataRow("FpsValuesRoundingDigits", "0")]
        [DataRow("FpsValuesRoundingDigits", "7")]
        [DataRow("PmdMetricRefreshPeriod", "250")]
        [DataRow("DownSamplingMode", "\"Single\"")]
        public void SetConfig_TakesAValueTheAppCanUse(string name, string value)
        {
            var tools = Tools(Settings());

            tools.SetConfig(name, value);

            Assert.AreEqual(value, Value(tools, name));
        }

        // The page also restarts the stream of the running device, which would go on with the former size.
        [TestMethod]
        public void SetConfig_LeavesTheDownSamplingSizeToThePage()
            => Assert.ThrowsExactly<InvalidOperationException>(() => Tools(Settings()).SetConfig("DownSamplingSize", "20"));

        [TestMethod]
        public void SetConfig_ReportsTheValueInUse()
        {
            var settings = new Mock<IAppConfiguration>();
            settings.SetupGet(item => item.HookFreeRefreshRate).Returns(10);

            Assert.AreEqual("10", Tools(settings.Object).SetConfig("HookFreeRefreshRate", "7").NewValue);
        }

        [TestMethod]
        public void GetConfig_ListsEverySettingOnce()
        {
            var names = Tools(Settings()).GetConfig().Properties.Select(property => property.Name).ToList();

            CollectionAssert.AllItemsAreUnique(names);
            CollectionAssert.Contains(names, nameof(IAppConfiguration.OSDRefreshPeriod));
        }

        private static string Value(ConfigWriteTools tools, string name)
            => tools.GetConfig(name).Properties.Single(property => property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;

        private static IAppConfiguration Settings() => new Mock<IAppConfiguration>().SetupAllProperties().Object;

        private static ConfigWriteTools Tools(IAppConfiguration settings) => new(settings, null, null, null, null, null, null);
    }
}
