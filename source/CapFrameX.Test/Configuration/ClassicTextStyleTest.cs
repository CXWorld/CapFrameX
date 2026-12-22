using System.Collections.Generic;
using System.Threading.Tasks;
using CapFrameX.Configuration;
using CapFrameX.Contracts.Configuration;
using CapFrameX.OSD.Integration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.Configuration
{
    [TestClass]
    public class ClassicTextStyleTest
    {
        [TestMethod]
        public void TheSettingsDefaultToRegularTextAndNoOutline()
        {
            IAppConfiguration config = new CapFrameXConfiguration(
                NullLogger<CapFrameXConfiguration>.Instance, new MemorySettings());

            Assert.IsFalse(config.OsdBoldText);
            Assert.IsFalse(config.OsdTextOutline);
            Assert.AreEqual("FF000000", config.OsdTextOutlineColor);
            Assert.AreEqual(CapFrameXConfiguration.DefaultOsdTextOutlineColor, config.OsdTextOutlineColor);
            Assert.AreEqual(1, config.OsdTextOutlineWidth);
            Assert.IsFalse(config.OsdFramelessGraphs);
        }

        [TestMethod]
        public void BoldTextSetsTheBoldFlag()
        {
            var style = ClassicTextStyle.From(Config(true, false, "FF000000", 1));

            Assert.IsTrue(style.Bold);
            Assert.IsFalse(style.Outline);
            Assert.AreEqual(1, style.OutlinePx);
            Assert.AreEqual(0x000000FFu, style.OutlineRgba);
            Assert.AreEqual(1u, style.Flags);
        }

        [TestMethod]
        public void TheOutlineColorIsAlwaysOpaqueAndTheWidthIsLimitedToTwoPixels()
        {
            // A translucent outline costs a Direct2D layer per text in every frame.
            var style = ClassicTextStyle.From(Config(true, true, "80FF0000", 5));

            Assert.AreEqual(3u, style.Flags);
            Assert.AreEqual(0xFF0000FFu, style.OutlineRgba);
            Assert.AreEqual(2, style.OutlinePx);
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("zz")]
        [DataRow(null)]
        public void AnInvalidOutlineColorFallsBackToOpaqueBlack(string color)
        {
            var style = ClassicTextStyle.From(Config(true, true, color, 1));

            Assert.AreEqual(0x000000FFu, style.OutlineRgba);
        }

        [TestMethod]
        [DataRow(0, 1)]
        [DataRow(-3, 1)]
        [DataRow(1, 1)]
        [DataRow(2, 2)]
        [DataRow(9, 2)]
        public void TheOutlineWidthIsLimitedToOneToTwoPixels(int width, int expected)
        {
            Assert.AreEqual(expected, ClassicTextStyle.From(Config(true, true, "FF000000", width)).OutlinePx);
        }

        [TestMethod]
        public void RegularTextClearsTheBoldFlag()
        {
            var style = ClassicTextStyle.From(Config(false, true, "FF000000", 1));

            Assert.IsFalse(style.Bold);
            Assert.AreEqual(2u, style.Flags);
        }

        [TestMethod]
        public void FramelessGraphsSetTheirFlagOnly()
        {
            var config = new Mock<IAppConfiguration>();
            config.SetupGet(x => x.OsdFramelessGraphs).Returns(true);

            Assert.AreEqual(8u, ClassicTextStyle.From(config.Object).Flags);
        }

        [TestMethod]
        public void TheSettingKeysNameEverySetting()
        {
            CollectionAssert.AreEquivalent(new[]
            {
                nameof(IAppConfiguration.OsdBoldText),
                nameof(IAppConfiguration.OsdTextOutline),
                nameof(IAppConfiguration.OsdTextOutlineColor),
                nameof(IAppConfiguration.OsdTextOutlineWidth),
                nameof(IAppConfiguration.OsdFramelessGraphs)
            }, new List<string>(ClassicTextStyle.SettingKeys));
        }

        private static IAppConfiguration Config(bool boldText, bool outline, string color, int width)
        {
            var config = new Mock<IAppConfiguration>();
            config.SetupGet(x => x.OsdBoldText).Returns(boldText);
            config.SetupGet(x => x.OsdTextOutline).Returns(outline);
            config.SetupGet(x => x.OsdTextOutlineColor).Returns(color);
            config.SetupGet(x => x.OsdTextOutlineWidth).Returns(width);
            return config.Object;
        }

        private sealed class MemorySettings : ISettingsStorage
        {
            private readonly Dictionary<string, object> _values = new Dictionary<string, object>();
            public Task Load() => Task.CompletedTask;
            public T GetValue<T>(string key) => (T)_values[key];
            public void SetValue(string key, object value) => _values[key] = value;
        }
    }
}
