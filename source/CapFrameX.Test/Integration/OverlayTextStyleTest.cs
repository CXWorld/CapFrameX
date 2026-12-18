using System;
using System.Reactive.Subjects;
using System.Reflection;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;
using CapFrameX.OSD.Interop;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.Integration
{
    /// <summary>The classic text style (small units, outline) reaches the hook-free renderer.</summary>
    [STATestClass]
    [DoNotParallelize]
    public class OverlayTextStyleTest
    {
        [TestMethod]
        public void HookFreeBridge_ForwardsTheTextStyleAtStartAndOnChange()
        {
            using var configChanges = new Subject<(string key, object value)>();
            using var active = new Subject<bool>();
            using var entries = new Subject<IOverlayEntry[]>();
            bool smallUnits = true, outline = false;
            string color = "FF000000";
            int width = 1;
            var config = new Mock<IAppConfiguration>();
            config.SetupGet(x => x.OnValueChanged).Returns(configChanges);
            config.SetupGet(x => x.OsdSmallUnits).Returns(() => smallUnits);
            config.SetupGet(x => x.OsdTextOutline).Returns(() => outline);
            config.SetupGet(x => x.OsdTextOutlineColor).Returns(() => color);
            config.SetupGet(x => x.OsdTextOutlineWidth).Returns(() => width);
            var overlay = new Mock<IOverlayService>();
            overlay.SetupGet(x => x.IsOverlayActiveStream).Returns(active);
            overlay.SetupGet(x => x.OnDictionaryUpdated).Returns(entries);

            using var bridge = new OsdOverlayBridge(overlay.Object, config.Object);
            object host = ReadField<object>(bridge, "_osd");

            void AssertStyle(string because) => Assert.AreEqual(
                ClassicTextStyle.From(config.Object), ReadField<OsdTextStyle>(host, "_textStyle"), because);

            Assert.AreEqual(new OsdTextStyle(true, false, 0x000000FFu, 1), ReadField<OsdTextStyle>(host, "_textStyle"),
                "A stored style must reach the renderer before it is first created.");

            smallUnits = false;
            configChanges.OnNext((nameof(IAppConfiguration.OsdSmallUnits), false));
            AssertStyle("small units");
            Assert.IsFalse(ReadField<OsdTextStyle>(host, "_textStyle").SmallUnits);

            outline = true;
            configChanges.OnNext((nameof(IAppConfiguration.OsdTextOutline), true));
            AssertStyle("outline");
            Assert.IsTrue(ReadField<OsdTextStyle>(host, "_textStyle").Outline);

            color = "FF3366CC";
            configChanges.OnNext((nameof(IAppConfiguration.OsdTextOutlineColor), color));
            AssertStyle("outline color");
            Assert.AreEqual(0x3366CCFFu, ReadField<OsdTextStyle>(host, "_textStyle").OutlineRgba);

            width = 2;
            configChanges.OnNext((nameof(IAppConfiguration.OsdTextOutlineWidth), 2));
            AssertStyle("outline width");
            Assert.AreEqual(2, ReadField<OsdTextStyle>(host, "_textStyle").OutlinePx);
        }

        private static T ReadField<T>(object target, string name) =>
            (T)(target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException($"Missing field: {name}")).GetValue(target);
    }
}
