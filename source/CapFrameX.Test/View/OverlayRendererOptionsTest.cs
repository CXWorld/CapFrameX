using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The OSD options say which renderer uses them: "Custom position" is RTSS only, opacity, corner and
    /// size reach the hook, the Vulkan layer and the hook-free window alike.
    /// </summary>
    [TestClass]
    public class OverlayRendererOptionsTest
    {
        [TestMethod]
        [DataRow("en", "hook-free", "in-game")]
        [DataRow("de", "ohne Hook", "Ingame")]
        [DataRow("es", "sin hook", "en el juego")]
        [DataRow("pt", "sem hook", "no jogo")]
        [DataRow("ko", "후킹 없는", "게임 내")]
        [DataRow("ru", "без внедрения", "в игре")]
        [DataRow("zh", "无 Hook", "游戏内")]
        public void TheDescriptionsNameTheRenderersThatUseTheOption(string language, string hookFree, string inGame)
        {
            var texts = JObject.Parse(File.ReadAllText(SourcePath("CapFrameX.Contracts", "Localization", language + ".json")))["strings"];
            string Text(string key) => (string)texts["OverlayView_" + key] ?? string.Empty;

            foreach (string key in new[] { "AnchorCornerAndDistanceIn", "ScalesTextSpacingAndGraphs", "BackgroundOpacityDescription" })
            {
                Assert.IsFalse(Text(key).Contains(hookFree, StringComparison.OrdinalIgnoreCase), $"{key} names one renderer only: {Text(key)}");
                StringAssert.Contains(Text(key), "CapFrameX", key);
            }

            StringAssert.Contains(Text("CustomPositionDescription"), "RTSS");
            StringAssert.Contains(Text("MinimumBufferingUsedToSmooth"), hookFree);
            StringAssert.Contains(Text("MinimumBufferingUsedToSmooth"), inGame);
        }

        /// <summary>
        /// An option that does nothing with the selected renderer is disabled, and a line above it says for
        /// which one it is. The hook-free window stands in for the in-game renderer, so both share theirs.
        /// </summary>
        [TestMethod]
        [DataRow("OverlayModeRtss", "OverlayView_OnlyWithRtss", "OSDCustomPosition", "OSDPositionX", "OSDPositionY")]
        [DataRow("CanConfigureHookFreeOptions", "OverlayView_OnlyWithCapFrameX", "OsdBackgroundOpacity", "OsdAnchor", "OsdMarginX",
            "OsdMarginY", "OsdPixelOrbitEnabled", "OsdPixelOrbitInterval", "OsdPixelOrbitRadius", "OsdZoom", "OsdScaleWithResolution",
            "OsdFontFamily", "SmallUnits", "OsdBoldText", "OsdFramelessGraphs", "OsdTextOutline", "OsdTextOutlineColor",
            "OsdTextOutlineWidth", "UseOsdValueSmoothing")]
        // Its own description names the renderers.
        [DataRow("CanConfigureHookFreeOptions", "OverlayView_MinimumBufferingUsedToSmooth", "OsdReplayBufferSize")]
        public void AnOptionWithoutEffectIsDisabledAndSaysWhy(string condition, string note, params string[] options)
        {
            var page = XDocument.Load(SourcePath("CapFrameX.View", "OverlayView.xaml"));

            foreach (string option in options)
            {
                var control = page.Descendants().Single(element => element.Attributes().Any(attribute =>
                    attribute.Name != "IsEnabled" && attribute.Value.StartsWith($"{{Binding {option}, Mode=TwoWay")));
                var group = control.Ancestors().FirstOrDefault(element => (string)element.Attribute("IsEnabled") == $"{{Binding {condition}}}");

                Assert.IsNotNull(group, $"{option} stays enabled with a renderer that does not use it.");
                Assert.AreEqual($"{{loc:Tr {note}}}", (string)group.ElementsBeforeSelf().Last().Attribute("Text"),
                    $"Nothing says why {option} is disabled.");
            }
        }

        [TestMethod]
        public void TheOptionsOfEveryRendererStayEnabled()
        {
            var page = XDocument.Load(SourcePath("CapFrameX.View", "OverlayView.xaml"));

            foreach (string option in new[] { "AutoDisableOverlay", "ShowSystemTimeSeconds" })
            {
                var control = page.Descendants().Single(element =>
                    ((string)element.Attribute("IsChecked") ?? string.Empty).StartsWith($"{{Binding {option}, Mode=TwoWay"));
                Assert.IsFalse(control.AncestorsAndSelf().Any(element =>
                    ((string)element.Attribute("IsEnabled") ?? string.Empty) is "{Binding OverlayModeRtss}" or "{Binding CanConfigureHookFreeOptions}"));
            }
        }

        private static string SourcePath(params string[] parts)
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "CapFrameX.sln"))) root = root.Parent;
            Assert.IsNotNull(root);
            return Path.Combine([root.FullName, "source", .. parts]);
        }
    }
}
