using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Mcp.Tools;
using CapFrameX.Overlay;
using CapFrameX.PresentMonInterface;
using CapFrameX.Test.Mocks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Linq;
using System.Reactive.Subjects;
using System.Threading.Tasks;

namespace CapFrameX.Test.Mcp
{
    [TestClass]
    public class OsdOptionsToolsTest
    {
        [TestMethod]
        public void GetOsdOptions_ReturnsCompleteTypedSnapshot()
        {
            var config = CreateConfiguration();
            config.Object.EnableHookOverlay = true;
            config.Object.IsOverlayActive = true;
            config.Object.AutoDisableOverlay = false;
            config.Object.ShowSystemTimeSeconds = true;
            config.Object.HideOverlay = true;
            config.Object.HookOverlayUsePresentMonFrametimes = true;
            config.Object.OsdReplayBufferSize = 1750;
            config.Object.HookFreeRefreshRate = 10;
            config.Object.OSDCustomPosition = true;
            config.Object.OSDPositionX = 123;
            config.Object.OSDPositionY = 456;
            config.Object.OsdBackgroundOpacity = 85;
            config.Object.OsdAnchor = (int)OsdAnchorPosition.BottomRight;
            config.Object.OsdMarginX = 31;
            config.Object.OsdMarginY = 32;
            config.Object.OsdZoom = 125;
            config.Object.UseOsdValueSmoothing = false;
            config.Object.OverlayHotKey = "Alt+O";
            config.Object.OverlayConfigHotKey = "Alt+C";
            config.Object.OverlayPositionHotkey = "Alt+P";
            config.Object.ResetMetricsHotkey = "Alt+M";
            config.Object.OSDRefreshPeriod = 750;
            config.Object.MetricInterval = 30;

            var rtss = new Mock<IRTSSService>();
            rtss.Setup(service => service.IsRTSSInstalled()).Returns(true);
            var tool = CreateOsdOptionsTool(config, rtss: rtss);

            var result = tool.GetOsdOptions();

            Assert.AreEqual("InGame", result.Renderer);
            Assert.IsTrue(result.RendererConfigurationValid);
            Assert.IsTrue(result.EnableHookOverlay);
            Assert.IsFalse(result.EnableHookFreeOverlay);
            Assert.IsTrue(result.RtssInstalled);
            Assert.IsTrue(result.IsOverlayActive);
            Assert.IsFalse(result.AutoDisableOverlay);
            Assert.IsTrue(result.ShowSystemTimeSeconds);
            Assert.IsTrue(result.HideOverlay);
            Assert.IsTrue(result.HookOverlayUsePresentMonFrametimes);
            Assert.AreEqual(1750, result.ReplayBufferSizeMs);
            Assert.AreEqual(10, result.HookFreeRefreshRate);
            Assert.IsTrue(result.OsdCustomPosition);
            Assert.AreEqual(123, result.OsdPositionX);
            Assert.AreEqual(456, result.OsdPositionY);
            Assert.AreEqual(85, result.BackgroundOpacity);
            Assert.AreEqual("BottomRight", result.Anchor);
            Assert.AreEqual((int)OsdAnchorPosition.BottomRight, result.AnchorValue);
            Assert.AreEqual(31, result.MarginX);
            Assert.AreEqual(32, result.MarginY);
            Assert.AreEqual(125, result.Zoom);
            Assert.IsFalse(result.UseValueSmoothing);
            Assert.AreEqual("Alt+O", result.OverlayHotkey);
            Assert.AreEqual("Alt+C", result.OverlayConfigHotkey);
            Assert.AreEqual("Alt+P", result.OverlayPositionHotkey);
            Assert.AreEqual("Alt+M", result.ResetMetricsHotkey);
            Assert.AreEqual(750, result.RefreshPeriodMs);
            Assert.AreEqual(30, result.MetricIntervalSeconds);
        }

        [TestMethod]
        public void SetOsdOptions_AppliesRuntimeSideEffectsAndReturnsResult()
        {
            var config = CreateConfiguration();
            config.Object.EnableHookOverlay = false;
            config.Object.EnableHookFreeOverlay = false;
            config.Object.IsOverlayActive = false;
            config.Object.OSDCustomPosition = false;
            config.Object.OSDPositionX = 0;
            config.Object.OSDPositionY = 0;
            config.Object.HookFreeRefreshRate = 1;
            config.Object.OSDRefreshPeriod = 1000;
            config.Object.MetricInterval = 20;

            var activeStream = new Subject<bool>();
            bool? publishedActiveState = null;
            activeStream.Subscribe(value => publishedActiveState = value);
            var overlayService = new Mock<IOverlayService>();
            overlayService.SetupGet(service => service.IsOverlayActiveStream).Returns(activeStream);
            var rtss = new Mock<IRTSSService>();
            rtss.Setup(service => service.IsRTSSInstalled()).Returns(false);
            var sensorService = new Mock<ISensorService>();
            var onlineMetricService = new Mock<IOnlineMetricService>();
            var tool = CreateOsdOptionsTool(config, overlayService, rtss, sensorService, onlineMetricService);

            var result = tool.SetOsdOptions(
                renderer: OsdRendererMode.HookFree,
                isOverlayActive: true,
                autoDisableOverlay: false,
                showSystemTimeSeconds: true,
                replayBufferSizeMs: 1500,
                hookFreeRefreshRate: 120,
                osdCustomPosition: true,
                osdPositionX: 100,
                osdPositionY: 200,
                backgroundOpacity: 80,
                anchor: OsdAnchorPosition.TopCenter,
                marginX: 40,
                marginY: 50,
                zoom: 130,
                scaleWithResolution: true,
                pixelOrbitEnabled: true,
                pixelOrbitIntervalSeconds: 240,
                pixelOrbitRadius: 4,
                useValueSmoothing: false,
                overlayPositionHotkey: "Control+P",
                refreshPeriodMs: 750,
                metricIntervalSeconds: 30);

            Assert.IsTrue(config.Object.EnableHookFreeOverlay);
            Assert.IsFalse(config.Object.EnableHookOverlay);
            Assert.IsTrue(config.Object.IsOverlayActive);
            Assert.IsFalse(config.Object.AutoDisableOverlay);
            Assert.IsTrue(config.Object.ShowSystemTimeSeconds);
            Assert.AreEqual(1500, config.Object.OsdReplayBufferSize);
            Assert.AreEqual(120, config.Object.HookFreeRefreshRate);
            Assert.IsTrue(config.Object.OSDCustomPosition);
            Assert.AreEqual(100, config.Object.OSDPositionX);
            Assert.AreEqual(200, config.Object.OSDPositionY);
            Assert.AreEqual(80, config.Object.OsdBackgroundOpacity);
            Assert.AreEqual((int)OsdAnchorPosition.TopCenter, config.Object.OsdAnchor);
            Assert.AreEqual(40, config.Object.OsdMarginX);
            Assert.AreEqual(50, config.Object.OsdMarginY);
            Assert.AreEqual(130, config.Object.OsdZoom);
            Assert.IsTrue(config.Object.OsdScaleWithResolution);
            Assert.IsTrue(result.Options.ScaleWithResolution);
            Assert.IsTrue(config.Object.OsdPixelOrbitEnabled);
            Assert.AreEqual(240, config.Object.OsdPixelOrbitInterval);
            Assert.AreEqual(4, config.Object.OsdPixelOrbitRadius);
            Assert.IsTrue(result.Options.PixelOrbitEnabled);
            Assert.AreEqual(240, result.Options.PixelOrbitIntervalSeconds);
            Assert.AreEqual(4, result.Options.PixelOrbitRadius);
            Assert.IsFalse(config.Object.UseOsdValueSmoothing);
            Assert.AreEqual("Control+P", config.Object.OverlayPositionHotkey);
            Assert.AreEqual(750, config.Object.OSDRefreshPeriod);
            Assert.AreEqual(30, config.Object.MetricInterval);
            Assert.AreEqual(true, publishedActiveState);

            rtss.Verify(service => service.SetOSDCustomPosition(true), Times.Once);
            rtss.Verify(service => service.SetOverlayPosition(100, 200), Times.Once);
            TimeSpan expectedSensorInterval = TimeSpan.FromMilliseconds(750);
            sensorService.Verify(service => service.SetOSDInterval(expectedSensorInterval), Times.Once);
            onlineMetricService.Verify(service => service.SetMetricInterval(), Times.Once);
            Assert.IsTrue(result.Applied);
            Assert.AreEqual(result.ChangedProperties.Count, result.ChangedCount);
            Assert.AreEqual("HookFree", result.Options.Renderer);
            Assert.AreEqual(1500, result.Options.ReplayBufferSizeMs);
            Assert.AreEqual(120, result.Options.HookFreeRefreshRate);
            Assert.AreEqual("Control+P", result.Options.OverlayPositionHotkey);
            CollectionAssert.Contains(result.ChangedProperties, nameof(IAppConfiguration.IsOverlayActive));
            CollectionAssert.Contains(result.ChangedProperties, nameof(IAppConfiguration.EnableHookFreeOverlay));
            CollectionAssert.Contains(result.ChangedProperties, nameof(IAppConfiguration.HookFreeRefreshRate));
            CollectionAssert.Contains(result.ChangedProperties, nameof(IAppConfiguration.OverlayPositionHotkey));
        }

        [TestMethod]
        public void SetOsdOptions_EmptyHotkeysDisableAndOmittedHotkeysRemainUnchanged()
        {
            var config = CreateConfiguration();
            var tool = CreateOsdOptionsTool(config);

            var cleared = tool.SetOsdOptions(overlayHotkey: string.Empty, overlayConfigHotkey: string.Empty,
                overlayPositionHotkey: string.Empty, resetMetricsHotkey: string.Empty);

            Assert.AreEqual(4, cleared.ChangedCount);
            Assert.AreEqual(string.Empty, config.Object.OverlayHotKey);
            Assert.AreEqual(string.Empty, config.Object.OverlayConfigHotKey);
            Assert.AreEqual(string.Empty, config.Object.OverlayPositionHotkey);
            Assert.AreEqual(string.Empty, config.Object.ResetMetricsHotkey);
            Assert.AreEqual(string.Empty, cleared.Options.OverlayHotkey);
            Assert.AreEqual(string.Empty, cleared.Options.OverlayConfigHotkey);
            Assert.AreEqual(string.Empty, cleared.Options.OverlayPositionHotkey);
            Assert.AreEqual(string.Empty, cleared.Options.ResetMetricsHotkey);

            var unchanged = tool.SetOsdOptions(zoom: config.Object.OsdZoom);
            Assert.AreEqual(0, unchanged.ChangedCount);
            Assert.AreEqual(string.Empty, unchanged.Options.OverlayHotkey);

            var reassigned = tool.SetOsdOptions(overlayHotkey: "Control+F9");
            Assert.AreEqual(1, reassigned.ChangedCount);
            Assert.AreEqual("Control+F9", reassigned.Options.OverlayHotkey);
            Assert.AreEqual(string.Empty, reassigned.Options.OverlayConfigHotkey);
            Assert.AreEqual(string.Empty, reassigned.Options.OverlayPositionHotkey);
            Assert.AreEqual(string.Empty, reassigned.Options.ResetMetricsHotkey);
        }

        [TestMethod]
        public void SetOsdOptions_TheOverlayModeHotkeyCanBeSetAndClearedAlone()
        {
            var config = CreateConfiguration();
            var tool = CreateOsdOptionsTool(config);

            var assigned = tool.SetOsdOptions(overlayModeHotkey: "Alt+T");
            CollectionAssert.AreEqual(new[] { nameof(IAppConfiguration.OverlayModeHotkey) }, assigned.ChangedProperties);
            Assert.AreEqual("Alt+T", assigned.Options.OverlayModeHotkey);

            Assert.ThrowsExactly<ArgumentException>(() => tool.SetOsdOptions(overlayModeHotkey: "Alt+NoKey"));
            Assert.AreEqual("Alt+T", config.Object.OverlayModeHotkey);

            var cleared = tool.SetOsdOptions(overlayModeHotkey: string.Empty);
            Assert.AreEqual(string.Empty, cleared.Options.OverlayModeHotkey);
        }

        [TestMethod]
        public void SetOsdOptions_FontFamilySetsTheClassicFontAndAnEmptyNameRestoresTheDefault()
        {
            var config = CreateConfiguration();
            config.Object.OsdFontFamily = "Segoe UI";
            var tool = CreateOsdOptionsTool(config);

            var set = tool.SetOsdOptions(fontFamily: "  Consolas ");
            Assert.AreEqual("Consolas", config.Object.OsdFontFamily);
            Assert.AreEqual("Consolas", set.Options.FontFamily);
            CollectionAssert.Contains(set.ChangedProperties, nameof(IAppConfiguration.OsdFontFamily));

            Assert.AreEqual(0, tool.SetOsdOptions(fontFamily: "Consolas").ChangedCount);

            var restored = tool.SetOsdOptions(fontFamily: string.Empty);
            Assert.AreEqual("Segoe UI", config.Object.OsdFontFamily);
            Assert.AreEqual(1, restored.ChangedCount);

            Assert.ThrowsExactly<ArgumentException>(() => tool.SetOsdOptions(fontFamily: new string('A', 101)));
            Assert.ThrowsExactly<ArgumentException>(() => tool.SetOsdOptions(fontFamily: new string('é', 64)),
                "The name must fit the 127 UTF-8 bytes the in-game renderers receive.");
            Assert.ThrowsExactly<ArgumentException>(() => tool.SetOsdOptions(fontFamily: "Segoe\nUI"));
            Assert.AreEqual("Segoe UI", config.Object.OsdFontFamily);
        }

        [TestMethod]
        public void SetOsdOptions_BoldTextAndTextOutlineAreAppliedAndReadBack()
        {
            var config = CreateConfiguration();
            config.Object.OsdBoldText = true;
            config.Object.OsdTextOutline = false;
            config.Object.OsdTextOutlineColor = "FF000000";
            config.Object.OsdTextOutlineWidth = 1;
            var tool = CreateOsdOptionsTool(config);

            var snapshot = tool.GetOsdOptions();
            Assert.IsTrue(snapshot.BoldText);
            Assert.IsFalse(snapshot.TextOutline);
            Assert.AreEqual("FF000000", snapshot.TextOutlineColor);
            Assert.AreEqual(1, snapshot.TextOutlineWidth);

            var set = tool.SetOsdOptions(boldText: false, textOutline: true, textOutlineColor: "3366cc", textOutlineWidth: 2);

            Assert.IsFalse(config.Object.OsdBoldText);
            Assert.IsTrue(config.Object.OsdTextOutline);
            Assert.AreEqual("FF3366CC", config.Object.OsdTextOutlineColor, "Six digits are stored as opaque AARRGGBB.");
            Assert.AreEqual(2, config.Object.OsdTextOutlineWidth);
            Assert.IsFalse(set.Options.BoldText);
            Assert.IsTrue(set.Options.TextOutline);
            Assert.AreEqual("FF3366CC", set.Options.TextOutlineColor);
            Assert.AreEqual(2, set.Options.TextOutlineWidth);
            Assert.AreEqual(4, set.ChangedCount);
            CollectionAssert.IsSubsetOf(new[]
            {
                nameof(IAppConfiguration.OsdBoldText),
                nameof(IAppConfiguration.OsdTextOutline),
                nameof(IAppConfiguration.OsdTextOutlineColor),
                nameof(IAppConfiguration.OsdTextOutlineWidth),
            }, set.ChangedProperties);

            Assert.AreEqual(0, tool.SetOsdOptions(boldText: false, textOutline: true,
                textOutlineColor: "ff3366cc", textOutlineWidth: 2).ChangedCount);

            var argb = tool.SetOsdOptions(textOutlineColor: "80ffeedd");
            Assert.AreEqual("80FFEEDD", config.Object.OsdTextOutlineColor);
            Assert.AreEqual(1, argb.ChangedCount);
        }

        [TestMethod]
        public void SetOsdOptions_FramelessGraphsAreAppliedAndReadBack()
        {
            var config = CreateConfiguration();
            var tool = CreateOsdOptionsTool(config);
            Assert.IsFalse(tool.GetOsdOptions().FramelessGraphs);

            var set = tool.SetOsdOptions(framelessGraphs: true);

            Assert.IsTrue(config.Object.OsdFramelessGraphs);
            Assert.IsTrue(set.Options.FramelessGraphs);
            CollectionAssert.AreEqual(new[] { nameof(IAppConfiguration.OsdFramelessGraphs) }, set.ChangedProperties);
        }

        [TestMethod]
        public void SetOsdOptions_TextStyleArgumentsLeftOutChangeNothing()
        {
            var config = CreateConfiguration();
            config.Object.OsdBoldText = true;
            config.Object.OsdTextOutline = true;
            config.Object.OsdTextOutlineColor = "FF112233";
            config.Object.OsdTextOutlineWidth = 2;
            var tool = CreateOsdOptionsTool(config);

            var set = tool.SetOsdOptions(zoom: 150);

            Assert.IsTrue(config.Object.OsdBoldText);
            Assert.IsTrue(config.Object.OsdTextOutline);
            Assert.AreEqual("FF112233", config.Object.OsdTextOutlineColor);
            Assert.AreEqual(2, config.Object.OsdTextOutlineWidth);
            CollectionAssert.DoesNotContain(set.ChangedProperties, nameof(IAppConfiguration.OsdBoldText));
            CollectionAssert.DoesNotContain(set.ChangedProperties, nameof(IAppConfiguration.OsdTextOutlineColor));
        }

        [TestMethod]
        public void SetOsdOptions_InvalidTextOutlineInputIsRejectedBeforeAnythingIsWritten()
        {
            var config = CreateConfiguration();
            config.Object.OsdBoldText = true;
            config.Object.OsdTextOutlineColor = "FF000000";
            config.Object.OsdTextOutlineWidth = 1;
            var tool = CreateOsdOptionsTool(config);

            foreach (var color in new[] { string.Empty, "#FF0000", "12345", "1234567", "GG0000", "FF00000000" })
            {
                Assert.ThrowsExactly<ArgumentException>(
                    () => tool.SetOsdOptions(boldText: false, textOutlineColor: color), color);
            }
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(
                () => tool.SetOsdOptions(boldText: false, textOutlineWidth: 0));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(
                () => tool.SetOsdOptions(boldText: false, textOutlineWidth: 3));

            Assert.IsTrue(config.Object.OsdBoldText);
            Assert.AreEqual("FF000000", config.Object.OsdTextOutlineColor);
            Assert.AreEqual(1, config.Object.OsdTextOutlineWidth);
        }

        [TestMethod]
        public void SetOsdOptions_InvalidInputDoesNotPartiallyApply()
        {
            var config = CreateConfiguration();
            config.Object.AutoDisableOverlay = true;
            config.Object.OsdZoom = 100;
            config.Object.OsdReplayBufferSize = 750;
            config.Object.HookFreeRefreshRate = 1;
            var activeStream = new Subject<bool>();
            int publishedCount = 0;
            activeStream.Subscribe(_ => publishedCount++);
            var overlayService = new Mock<IOverlayService>();
            overlayService.SetupGet(service => service.IsOverlayActiveStream).Returns(activeStream);
            var tool = CreateOsdOptionsTool(config, overlayService);

            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
                tool.SetOsdOptions(autoDisableOverlay: false, zoom: 201));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
                tool.SetOsdOptions(autoDisableOverlay: false, replayBufferSizeMs: 499));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
                tool.SetOsdOptions(autoDisableOverlay: false, pixelOrbitIntervalSeconds: 9));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
                tool.SetOsdOptions(autoDisableOverlay: false, pixelOrbitRadius: 33));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
                tool.SetOsdOptions(autoDisableOverlay: false, hookFreeRefreshRate: 3));
            Assert.ThrowsExactly<ArgumentException>(() =>
                tool.SetOsdOptions(autoDisableOverlay: false, overlayPositionHotkey: "Alt+NotAKey"));
            Assert.ThrowsExactly<ArgumentException>(() =>
                tool.SetOsdOptions(overlayHotkey: string.Empty, overlayPositionHotkey: "Alt+NotAKey"));

            Assert.IsTrue(config.Object.AutoDisableOverlay);
            Assert.AreEqual(100, config.Object.OsdZoom);
            Assert.AreEqual(750, config.Object.OsdReplayBufferSize);
            Assert.AreEqual(1, config.Object.HookFreeRefreshRate);
            Assert.AreEqual("Alt+P", config.Object.OverlayPositionHotkey);
            Assert.AreEqual("Alt+O", config.Object.OverlayHotKey);
            Assert.AreEqual(0, publishedCount);
        }

        [TestMethod]
        public void SetOsdOptions_CannotActivateUnavailableRtssRenderer()
        {
            var config = CreateConfiguration();
            config.Object.EnableHookOverlay = false;
            config.Object.EnableHookFreeOverlay = false;
            config.Object.IsOverlayActive = false;
            var rtss = new Mock<IRTSSService>();
            rtss.Setup(service => service.IsRTSSInstalled()).Returns(false);
            var tool = CreateOsdOptionsTool(config, rtss: rtss);

            Assert.ThrowsExactly<InvalidOperationException>(() =>
                tool.SetOsdOptions(renderer: OsdRendererMode.Rtss, isOverlayActive: true));

            Assert.IsFalse(config.Object.IsOverlayActive);
        }

        [TestMethod]
        public void SetOsdOptions_CannotActivateTheOsdWithTheRendererOff()
        {
            var config = CreateConfiguration();
            config.Object.OverlayRenderer = EOverlayRenderer.InGame;
            config.Object.IsOverlayActive = false;
            var rtss = new Mock<IRTSSService>();
            rtss.Setup(service => service.IsRTSSInstalled()).Returns(true);
            var tool = CreateOsdOptionsTool(config, rtss: rtss);

            Assert.ThrowsExactly<InvalidOperationException>(() =>
                tool.SetOsdOptions(renderer: OsdRendererMode.Off, isOverlayActive: true));

            Assert.AreEqual(EOverlayRenderer.InGame, config.Object.OverlayRenderer);
            Assert.IsFalse(config.Object.IsOverlayActive);
        }

        // Selecting Off while the OSD is visible is no activation: OverlayService hides the OSD.
        [TestMethod]
        public void SetOsdOptions_SelectsOffWhileTheOsdIsVisible()
        {
            var config = CreateConfiguration();
            config.Object.OverlayRenderer = EOverlayRenderer.InGame;
            config.Object.IsOverlayActive = true;
            var tool = CreateOsdOptionsTool(config);

            var result = tool.SetOsdOptions(renderer: OsdRendererMode.Off);

            Assert.AreEqual(EOverlayRenderer.Off, config.Object.OverlayRenderer);
            Assert.AreEqual("Off", result.Options.Renderer);
            Assert.IsTrue(result.Options.RendererConfigurationValid);
            Assert.IsFalse(result.Options.EnableHookOverlay);
            Assert.IsFalse(result.Options.EnableHookFreeOverlay);
            CollectionAssert.AreEqual(new[]
            {
                nameof(IAppConfiguration.OverlayRenderer),
                nameof(IAppConfiguration.EnableHookOverlay),
            }, result.ChangedProperties.ToArray());
        }

        [TestMethod]
        public void GetOverlayEntries_ReturnsAllLiveFieldsInCurrentOrder()
        {
            var first = CreateEntry("Frametime", "z", "Frame Time");
            first.Value = 12.34;
            first.ValueFormat = "{0:F1}";
            first.GroupNameFormat = "[{0}]";
            first.GroupColor = "11223344";
            first.Color = "55667788";
            first.UpperLimitValue = "20";
            first.LowerLimitValue = "5";
            first.UpperLimitColor = "AABBCCDD";
            first.LowerLimitColor = "01020304";
            first.GroupFontSize = 90;
            first.ValueFontSize = 110;
            first.GroupSeparators = 2;
            first.IsNumeric = true;
            first.LastLimitState = LimitState.Upper;
            first.FormatChanged = false;
            var second = CreateEntry("Framerate", "a", "Frame Rate");

            var overlayService = new Mock<IOverlayService>();
            overlayService.SetupGet(service => service.CurrentOverlayEntries)
                .Returns(new IOverlayEntry[] { first, second });
            var tool = CreateOverlayEntryTool(overlayService);

            var result = tool.GetOverlayEntries();

            Assert.AreEqual(2, result.EntryCount);
            Assert.AreEqual("Frametime", result.Entries[0].Identifier,
                "Live order must not be replaced by the persisted SortKey order.");
            Assert.AreEqual(0, result.Entries[0].OrderIndex);
            Assert.AreEqual("12.3", result.Entries[0].FormattedValue);
            Assert.AreEqual("[Frame Time]", result.Entries[0].FormattedGroupName);
            Assert.AreEqual("11223344", result.Entries[0].GroupColor);
            Assert.AreEqual("AABBCCDD", result.Entries[0].UpperLimitColor);
            Assert.AreEqual("01020304", result.Entries[0].LowerLimitColor);
            Assert.AreEqual(90, result.Entries[0].GroupFontSize);
            Assert.AreEqual(110, result.Entries[0].ValueFontSize);
            Assert.AreEqual(2, result.Entries[0].GroupSeparators);
            Assert.IsTrue(result.Entries[0].ShowOnOverlayIsEnabled);
            Assert.IsTrue(result.Entries[0].ShowGraphIsEnabled);
            Assert.IsTrue(result.Entries[0].IsNumeric);
            Assert.AreEqual("Upper", result.Entries[0].LastLimitState);
        }

        [TestMethod]
        public void GetOverlayEntries_CountsOnlyAvailableEntriesAsShown()
        {
            var shown = CreateEntry("Framerate", "a", "Frame Rate");
            var switchedOff = CreateEntry("OnlinePcLatency", "b", "PC Latency");
            shown.ShowOnOverlay = switchedOff.ShowOnOverlay = true;
            switchedOff.IsEntryEnabled = false;
            var overlayService = new Mock<IOverlayService>();
            overlayService.SetupGet(service => service.CurrentOverlayEntries).Returns(new IOverlayEntry[] { shown, switchedOff });

            Assert.AreEqual(1, CreateOverlayEntryTool(overlayService).GetOverlayEntries().ShownCount);
        }

        [TestMethod]
        public async Task SetOverlayEntry_DetachedOutputUpdatesProviderEntryAndPersistsActiveSlot()
        {
            var entry = CreateEntry("Frametime", "0", "Frame Time");
            entry.IsNumeric = true;
            var outputEntry = CreateEntry("Frametime", "0", "Frame Time");
            var secondEntry = CreateEntry("Framerate", "1", "Frame Rate");
            var overlayService = new Mock<IOverlayService>();
            overlayService.SetupGet(service => service.CurrentOverlayEntries)
                .Returns(new IOverlayEntry[] { outputEntry, secondEntry });
            var provider = new Mock<IOverlayEntryProvider>();
            provider.Setup(service => service.GetOverlayEntry("Frametime")).Returns(entry);
            provider.Setup(service => service.SaveOverlayEntriesToJson(2)).Returns(Task.FromResult(true));
            var config = CreateConfiguration();
            config.Object.OverlayEntryConfigurationFile = 2;
            var tool = new OverlayConfigTools(overlayService.Object, provider.Object, config.Object);

            var result = await tool.SetOverlayEntry(
                identifier: "frametime",
                isEntryEnabled: false,
                showOnOverlay: true,
                groupName: "FT",
                showGraph: true,
                color: "11223344",
                groupColor: "55667788",
                upperLimitValue: "25.5",
                lowerLimitValue: "4",
                upperLimitColor: "AABBCCDD",
                lowerLimitColor: "01020304",
                valueFontSize: 115,
                groupFontSize: 95,
                groupSeparators: 1,
                orderIndex: 1);

            Assert.IsFalse(entry.IsEntryEnabled);
            Assert.IsTrue(entry.ShowOnOverlay);
            Assert.AreEqual("FT", entry.GroupName);
            Assert.IsTrue(entry.ShowGraph);
            Assert.AreEqual("11223344", entry.Color);
            Assert.AreEqual("55667788", entry.GroupColor);
            Assert.AreEqual("25.5", entry.UpperLimitValue);
            Assert.AreEqual("4", entry.LowerLimitValue);
            Assert.AreEqual("AABBCCDD", entry.UpperLimitColor);
            Assert.AreEqual("01020304", entry.LowerLimitColor);
            Assert.AreEqual(115, entry.ValueFontSize);
            Assert.AreEqual(95, entry.GroupFontSize);
            Assert.AreEqual(1, entry.GroupSeparators);
            Assert.IsTrue(entry.FormatChanged);
            Assert.IsTrue(result.Persisted);
            Assert.AreEqual(result.ChangedProperties.Count, result.ChangedCount);
            Assert.AreEqual(1, result.Entry.OrderIndex);
            Assert.IsTrue(outputEntry.IsEntryEnabled);
            Assert.IsFalse(outputEntry.ShowOnOverlay);
            Assert.AreEqual("Frame Time", outputEntry.GroupName);
            provider.Verify(service => service.MoveEntry(0, 1), Times.Once);
            provider.Verify(service => service.PublishEntryOrder(), Times.Once, "the overlay page would show the old order");
            provider.Verify(service => service.SaveOverlayEntriesToJson(2), Times.Once);
            overlayService.Verify(service => service.RequestRefresh(), Times.Once);
        }

        [TestMethod]
        public async Task SetOverlayEntry_InvalidColorDoesNotPartiallyApply()
        {
            var entry = CreateEntry("Frametime", "0", "Original");
            var overlayService = new Mock<IOverlayService>();
            overlayService.SetupGet(service => service.CurrentOverlayEntries)
                .Returns(new IOverlayEntry[] { entry });
            var provider = new Mock<IOverlayEntryProvider>();
            provider.Setup(service => service.GetOverlayEntry("Frametime")).Returns(entry);
            var tool = new OverlayConfigTools(overlayService.Object, provider.Object, CreateConfiguration().Object);

            await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
                tool.SetOverlayEntry("Frametime", groupName: "Changed", color: "not-a-color"));

            Assert.AreEqual("Original", entry.GroupName);
            provider.Verify(service => service.SaveOverlayEntriesToJson(It.IsAny<int>()), Times.Never);
        }

        [TestMethod]
        public async Task SetOverlayEntry_PercentageDisplay_PersistsAndReportsCapability()
        {
            var entry = CreateEntry("GpuLoad", "0", "GPU");
            entry.ValueUnitFormat = "%";
            var overlayService = new Mock<IOverlayService>();
            overlayService.SetupGet(service => service.CurrentOverlayEntries).Returns(new IOverlayEntry[] { entry });
            var provider = new Mock<IOverlayEntryProvider>();
            provider.Setup(service => service.GetOverlayEntry("GpuLoad")).Returns(entry);
            provider.Setup(service => service.SaveOverlayEntriesToJson(0)).Returns(Task.FromResult(true));
            var tool = new OverlayConfigTools(overlayService.Object, provider.Object, CreateConfiguration().Object);

            var result = await tool.SetOverlayEntry("GpuLoad", valueDisplayMode: EOverlayValueDisplayMode.TextAndBar);

            Assert.AreEqual(EOverlayValueDisplayMode.TextAndBar, entry.ValueDisplayMode);
            Assert.AreEqual("TextAndBar", result.Entry.ValueDisplayMode);
            Assert.IsTrue(result.Entry.SupportsPercentageBar);
            Assert.IsTrue(result.Persisted);
            provider.Verify(service => service.MarkPendingChanges(), Times.Once);
            provider.Verify(service => service.SaveOverlayEntriesToJson(0), Times.Once);
        }

        [TestMethod]
        public async Task SetOverlayEntry_UnitSuperscript_PersistsMarksFormatChangedAndIsReported()
        {
            var entry = CreateEntry("Framerate", "0", "FPS");
            entry.FormatChanged = false;
            var overlayService = new Mock<IOverlayService>();
            overlayService.SetupGet(service => service.CurrentOverlayEntries).Returns(new IOverlayEntry[] { entry });
            var provider = new Mock<IOverlayEntryProvider>();
            provider.Setup(service => service.GetOverlayEntry("Framerate")).Returns(entry);
            provider.Setup(service => service.SaveOverlayEntriesToJson(0)).Returns(Task.FromResult(true));
            var tool = new OverlayConfigTools(overlayService.Object, provider.Object, CreateConfiguration().Object);

            Assert.IsFalse(tool.GetOverlayEntries().Entries.Single().UnitSuperscript);

            var result = await tool.SetOverlayEntry("Framerate", unitSuperscript: true);

            Assert.IsTrue(entry.UnitSuperscript);
            Assert.IsTrue(entry.FormatChanged);
            Assert.IsTrue(result.Entry.UnitSuperscript);
            CollectionAssert.AreEqual(new[] { nameof(IOverlayEntry.UnitSuperscript) }, result.ChangedProperties);
            Assert.IsTrue(result.Persisted);
            provider.Verify(service => service.SaveOverlayEntriesToJson(0), Times.Once);
        }

        [TestMethod]
        public async Task SetOverlayEntry_UnitSuperscriptUnchangedOrOmitted_ChangesNothing()
        {
            var entry = CreateEntry("Framerate", "0", "FPS");
            entry.FormatChanged = false;
            var overlayService = new Mock<IOverlayService>();
            overlayService.SetupGet(service => service.CurrentOverlayEntries).Returns(new IOverlayEntry[] { entry });
            var provider = new Mock<IOverlayEntryProvider>();
            provider.Setup(service => service.GetOverlayEntry("Framerate")).Returns(entry);
            var tool = new OverlayConfigTools(overlayService.Object, provider.Object, CreateConfiguration().Object);

            var same = await tool.SetOverlayEntry("Framerate", unitSuperscript: false);
            var other = await tool.SetOverlayEntry("Framerate", groupName: "Rate", persist: false);

            Assert.AreEqual(0, same.ChangedCount);
            Assert.IsFalse(entry.UnitSuperscript);
            Assert.IsFalse(entry.FormatChanged);
            CollectionAssert.AreEqual(new[] { nameof(IOverlayEntry.GroupName) }, other.ChangedProperties);
        }

        [TestMethod]
        public async Task SetOverlayEntry_PercentageBarOnFps_RejectsBeforeApplyingOtherChanges()
        {
            var entry = CreateEntry("Online1PercentLow", "0", "Original");
            entry.ValueUnitFormat = "FPS";
            var overlayService = new Mock<IOverlayService>();
            overlayService.SetupGet(service => service.CurrentOverlayEntries).Returns(new IOverlayEntry[] { entry });
            var provider = new Mock<IOverlayEntryProvider>();
            provider.Setup(service => service.GetOverlayEntry("Online1PercentLow")).Returns(entry);
            var tool = new OverlayConfigTools(overlayService.Object, provider.Object, CreateConfiguration().Object);

            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => tool.SetOverlayEntry(
                entry.Identifier, groupName: "Changed", valueDisplayMode: EOverlayValueDisplayMode.TextAndBar));

            Assert.AreEqual("Original", entry.GroupName);
            provider.Verify(service => service.MarkPendingChanges(), Times.Never);
        }

        [TestMethod]
        public async Task SetOverlayEntry_DetachedAppNamePreservesConfiguredPlaceholder()
        {
            var entry = CreateEntry("Framerate", "0", "<APP>");
            var outputEntry = CreateEntry("Framerate", "0", "game.exe");
            var overlayService = new Mock<IOverlayService>();
            overlayService.SetupGet(service => service.CurrentOverlayEntries)
                .Returns(new IOverlayEntry[] { outputEntry });
            var provider = new Mock<IOverlayEntryProvider>();
            provider.Setup(service => service.GetOverlayEntry("Framerate")).Returns(entry);
            provider.Setup(service => service.SaveOverlayEntriesToJson(0)).Returns(Task.FromResult(true));
            var tool = new OverlayConfigTools(overlayService.Object, provider.Object, CreateConfiguration().Object);

            var result = await tool.SetOverlayEntry("framerate", showOnOverlay: true);

            Assert.IsTrue(entry.ShowOnOverlay);
            Assert.AreEqual("<APP>", entry.GroupName);
            Assert.AreEqual("<APP>", result.Entry.GroupName);
            Assert.AreEqual("game.exe", tool.GetOverlayEntries().Entries[0].GroupName);
            provider.Verify(service => service.SaveOverlayEntriesToJson(0), Times.Once);
        }

        [TestMethod]
        public void ToggleOverlayEntry_DetachedOutputUpdatesProviderEntryAndRefreshes()
        {
            var entry = CreateEntry("Framerate", "0", "<APP>");
            var outputEntry = CreateEntry("Framerate", "0", "game.exe");
            var overlayService = new Mock<IOverlayService>();
            overlayService.SetupGet(service => service.CurrentOverlayEntries)
                .Returns(new IOverlayEntry[] { outputEntry });
            var provider = new Mock<IOverlayEntryProvider>();
            provider.Setup(service => service.GetOverlayEntry("Framerate")).Returns(entry);
            var tool = new ConfigWriteTools(CreateConfiguration().Object, overlayService.Object,
                provider.Object, null, null, null, null);

            var result = tool.ToggleOverlayEntry("framerate", showOnOverlay: true, isEntryEnabled: false);

            Assert.IsTrue(entry.ShowOnOverlay);
            Assert.IsFalse(entry.IsEntryEnabled);
            Assert.IsFalse(outputEntry.ShowOnOverlay);
            Assert.IsTrue(outputEntry.IsEntryEnabled);
            Assert.IsFalse(result.OldShowOnOverlay);
            Assert.IsTrue(result.OldIsEntryEnabled);
            Assert.IsTrue(result.NewShowOnOverlay);
            Assert.IsFalse(result.NewIsEntryEnabled);
            overlayService.Verify(service => service.RequestRefresh(), Times.Once);
        }

        [TestMethod]
        public async Task OverlayEntryWrites_MissingProviderEntryNeverMutateOutputSnapshot()
        {
            var outputEntry = CreateEntry("Framerate", "0", "game.exe");
            var overlayService = new Mock<IOverlayService>();
            overlayService.SetupGet(service => service.CurrentOverlayEntries)
                .Returns(new IOverlayEntry[] { outputEntry });
            var provider = new Mock<IOverlayEntryProvider>();
            var config = CreateConfiguration();
            var configTool = new ConfigWriteTools(config.Object, overlayService.Object,
                provider.Object, null, null, null, null);
            var entryTool = new OverlayConfigTools(overlayService.Object, provider.Object, config.Object);

            Assert.ThrowsExactly<InvalidOperationException>(() =>
                configTool.ToggleOverlayEntry("framerate", showOnOverlay: true));
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
                entryTool.SetOverlayEntry("framerate", showOnOverlay: true));

            Assert.IsFalse(outputEntry.ShowOnOverlay);
            provider.Verify(service => service.SaveOverlayEntriesToJson(It.IsAny<int>()), Times.Never);
            overlayService.Verify(service => service.RequestRefresh(), Times.Never);
        }

        private static Mock<IAppConfiguration> CreateConfiguration()
        {
            var config = new Mock<IAppConfiguration>();
            config.SetupAllProperties();
            config.WireOverlayRenderer(EOverlayRenderer.Rtss);
            config.Object.OsdBackgroundOpacity = 97;
            config.Object.OsdReplayBufferSize = 750;
            config.Object.HookFreeRefreshRate = 1;
            config.Object.OsdZoom = 100;
            config.Object.OsdAnchor = 0;
            config.Object.OsdMarginX = 30;
            config.Object.OsdMarginY = 30;
            config.Object.CaptureHotKey = "F11";
            config.Object.OverlayHotKey = "Alt+O";
            config.Object.OverlayConfigHotKey = "Alt+C";
            config.Object.OverlayPositionHotkey = "Alt+P";
            config.Object.ResetHistoryHotkey = "Alt+R";
            config.Object.ThreadAffinityHotkey = "Control+A";
            config.Object.ResetMetricsHotkey = "Alt+M";
            config.Object.OSDRefreshPeriod = 1000;
            config.Object.MetricInterval = 20;
            return config;
        }

        private static OsdOptionsTools CreateOsdOptionsTool(
            Mock<IAppConfiguration> config,
            Mock<IOverlayService> overlayService = null,
            Mock<IRTSSService> rtss = null,
            Mock<ISensorService> sensorService = null,
            Mock<IOnlineMetricService> onlineMetricService = null)
        {
            if (overlayService == null)
            {
                overlayService = new Mock<IOverlayService>();
                overlayService.SetupGet(service => service.IsOverlayActiveStream)
                    .Returns(new Subject<bool>());
            }
            rtss ??= new Mock<IRTSSService>();
            sensorService ??= new Mock<ISensorService>();
            onlineMetricService ??= new Mock<IOnlineMetricService>();
            return new OsdOptionsTools(config.Object, overlayService.Object, rtss.Object,
                sensorService.Object, onlineMetricService.Object);
        }

        private static OverlayConfigTools CreateOverlayEntryTool(Mock<IOverlayService> overlayService)
        {
            return new OverlayConfigTools(overlayService.Object,
                new Mock<IOverlayEntryProvider>().Object,
                CreateConfiguration().Object);
        }

        private static OverlayEntryWrapper CreateEntry(string identifier, string sortKey, string groupName)
        {
            return new OverlayEntryWrapper(identifier)
            {
                SortKey = sortKey,
                OverlayEntryType = EOverlayEntryType.CX,
                Description = identifier,
                IsEntryEnabled = true,
                ShowOnOverlay = false,
                ShowOnOverlayIsEnabled = true,
                GroupName = groupName,
                ShowGraph = false,
                ShowGraphIsEnabled = true,
            };
        }
    }
}
