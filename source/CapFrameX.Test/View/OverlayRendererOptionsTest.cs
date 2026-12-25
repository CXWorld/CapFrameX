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

        private static string SourcePath(params string[] parts)
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "CapFrameX.sln"))) root = root.Parent;
            Assert.IsNotNull(root);
            return Path.Combine([root.FullName, "source", .. parts]);
        }
    }
}
