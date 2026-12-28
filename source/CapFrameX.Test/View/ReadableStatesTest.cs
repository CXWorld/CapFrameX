using CapFrameX.Contracts.Overlay;
using CapFrameX.MVVM.Converter;
using CapFrameX.View;
using CapFrameX.ViewModel;
using MaterialDesignThemes.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// States have to be readable in both themes, and what is only switched off does not look like a fault.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class ReadableStatesTest
    {
        private const string Good = "Cx.Brush.Status.Good", Attention = "Cx.Brush.Status.Attention", Error = "Cx.Brush.Status.Error",
            Action = "Cx.Brush.Status.Action", Neutral = "Cx.Brush.Status.Neutral";

        private static readonly (string Key, string Dark, string Light)[] Palette = ((string, string, string)[])typeof(ColorbarView)
            .GetField("BrandPalette", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void StatusColors_CanBeReadOnTheStatusBar(bool isDark)
        {
            var bar = PaletteColor("MaterialDesign.Brush.TextBox.FilledBackground", isDark);
            foreach (string key in new[] { Good, Attention, Error, Action, Neutral })
                Assert.IsGreaterThanOrEqualTo(4.5, ReadableColorConverter.GetContrast(Over(PaletteColor(key, isDark), bar), bar), key);
        }

        // The arrow keys select the row, so the frame lies on the color of the selection.
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void KeyboardFrame_CanBeSeenOnTheSelectedRecord(bool isDark)
        {
            var page = Themed("ControlView.xaml", isDark);
            var frame = Show(page, new Control { Template = (ControlTemplate)((Style)page.FindResource("CxFocusVisual")).Setters.OfType<Setter>().Single().Value });
            var selection = PaletteColor("MaterialDesignSelection", isDark);

            Assert.IsGreaterThanOrEqualTo(3, ReadableColorConverter.GetContrast(((SolidColorBrush)RenderedView.Descendants<Rectangle>(frame).Single().Stroke).Color, selection));
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void SwitchedOff_CanBeSeen(bool isDark)
        {
            var page = Themed("ColorbarView.xaml", isDark);
            var toggle = Show(page, new CheckBox { Style = (Style)Resources(page)["SettingsCheckBox"], Width = 34 });
            var track = RenderedView.Descendants<Rectangle>(toggle).Single(shape => shape.Name == "Track");
            var card = PaletteColor("MaterialDesign.Brush.TextBox.FilledBackground", isDark);
            var color = ((SolidColorBrush)track.Fill).Color;
            color.A = (byte)(color.A * track.Opacity);

            Assert.IsGreaterThanOrEqualTo(3, ReadableColorConverter.GetContrast(Over(color, card), card));
        }

        [TestMethod]
        [DataRow("StateView_LoggedIn", "IsLoggedIn", true, Good)]
        [DataRow("StateView_NotLoggedIn", "IsLoggedIn", false, Attention)]
        [DataRow("StateView_On", "IsLoggingActive", true, Good)]
        [DataRow("StateView_Off", "IsLoggingActive", false, Attention)]
        public void LoginAndSensorLogging_AreNoFaultWhileOff(string _, string property, bool value, string expected)
        {
            var page = StatusBar(new Values { IsLoggedIn = property == "IsLoggedIn" && value, IsLoggingActive = property == "IsLoggingActive" && value });

            Assert.AreSame(page.FindResource(expected), Value(page, property).Foreground);
        }

        [TestMethod]
        [DataRow(true, true, Good)]
        [DataRow(false, true, Attention)]
        [DataRow(false, false, Neutral)]
        public void OverlaySwitch_ShowsWhetherItCanBeUsed(bool isOn, bool canSwitch, string expected)
        {
            var page = StatusBar(new Values { IsOverlayActive = isOn, CanSwitchOverlay = canSwitch });
            var toggle = RenderedView.Descendants<ToggleButton>(page).Single();

            Assert.AreSame(page.FindResource(expected), RenderedView.Descendants<TextBlock>(toggle).Single().Foreground);
            Assert.AreSame(page.FindResource(expected), RenderedView.Descendants<PackIcon>(toggle).Single().Foreground);
        }

        [TestMethod]
        public void EveryHookState_HasItsColor()
        {
            var expected = new Dictionary<EHookOverlayStatus, string>
            {
                [EHookOverlayStatus.Active] = Good,
                [EHookOverlayStatus.Error] = Error,
                [EHookOverlayStatus.Blocked] = Action,
                [EHookOverlayStatus.RestartPending] = Action,
                [EHookOverlayStatus.Disabled] = Neutral,
                [EHookOverlayStatus.Hidden] = Neutral
            };
            var model = (StateViewModel)RuntimeHelpers.GetUninitializedObject(typeof(StateViewModel));
            foreach (var state in Enum.GetValues<EHookOverlayStatus>())
            {
                typeof(StateViewModel).GetField("_hookOverlayStatus", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(model, new HookOverlayStatus(state));
                var page = StatusBar(new Values { IsHookOverlayStatusVisible = true, HookOverlayStatusColor = model.HookOverlayStatusColor });

                Assert.AreSame(page.FindResource(expected.GetValueOrDefault(state, Attention)), Value(page, "HookOverlayStatusColor").Foreground, state.ToString());
            }
        }

        [TestMethod]
        [DataRow("LimeGreen", Good)]
        [DataRow("Orange", Attention)]
        [DataRow("Gray", Neutral)]
        public void ResizableBar_HasTheColorsOfTheOthers(string color, string expected)
        {
            var page = StatusBar(new Values { ResizableBarStatusColor = color });

            Assert.AreSame(page.FindResource(expected), Value(page, "ResizableBarStatusColor").Foreground);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void ChosenSettingsPage_CanBeRead(bool isDark)
        {
            var page = Themed("ColorbarView.xaml", isDark);
            var button = Show(page, new RadioButton { Style = (Style)Resources(page)["SettingsNavigationButton"], Content = "Update", IsChecked = true });
            var card = PaletteColor("MaterialDesign.Brush.TextBox.FilledBackground", isDark);
            var surface = Over(PaletteColor("MaterialDesign.Brush.TextBox.HoverBackground", isDark), card);

            Assert.IsGreaterThanOrEqualTo(4.5, ReadableColorConverter.GetContrast(Over(((SolidColorBrush)button.Foreground).Color, surface), surface));
        }

        // The chosen page of the row editor and the chosen profile look like the chosen tab.
        [TestMethod]
        public void ChosenSegmentAndProfile_AreAsBlueAsTheChosenTab()
        {
            var page = RenderedView.Load("Controls/OverlayRowEditorControl.xaml", 1070, 780);
            var segment = RenderedView.Descendants<RadioButton>(page).First(button => button.ActualHeight == 28);
            segment.IsChecked = true;
            page.UpdateLayout();
            var primary = ((SolidColorBrush)page.FindResource("MaterialDesign.Brush.Primary")).Color;

            Assert.AreEqual(primary, ((SolidColorBrush)RenderedView.Descendants<Border>(segment).First().Background).Color);
            Assert.AreEqual(Colors.White, ((SolidColorBrush)RenderedView.Descendants<TextBlock>(segment).First().Foreground).Color);

            var bar = RenderedView.Load("Controls/OverlayProfileBar.xaml", 400, 40);
            var profile = RenderedView.Descendants<Button>(bar).First(button => Equals(button.Content, "1"));
            profile.Tag = "active";
            bar.UpdateLayout();
            Assert.AreEqual(primary, ((SolidColorBrush)profile.Background).Color);
            Assert.AreEqual(Colors.White, ((SolidColorBrush)profile.Foreground).Color);
            Assert.AreEqual(Colors.White, ((SolidColorBrush)RenderedView.Descendants<Ellipse>(profile).Single().Fill).Color, "Unsaved changes.");
        }

        [TestMethod]
        public void DisabledTab_KeepsAReadableName()
        {
            var page = RenderedView.Load("DataView.xaml", 1070, 780);
            var tab = RenderedView.Descendants<TabItem>(page).Single(item => item.Name == "SensorDataTab");
            var surface = RenderedView.Descendants<Border>(tab).Single(border => border.Name == "HeaderSurface");
            double enabled = NameOpacity(tab);
            tab.IsEnabled = false;
            page.UpdateLayout();

            Assert.IsGreaterThanOrEqualTo(0.4, NameOpacity(tab));
            Assert.IsLessThan(enabled, NameOpacity(tab), "It must still look disabled.");
            Assert.AreEqual(Colors.Transparent, ((SolidColorBrush)surface.Background).Color, "It is no button to press.");

            // The next record has no sensor data while the tab is open.
            tab.IsSelected = true;
            page.UpdateLayout();
            Assert.AreSame(page.FindResource("MaterialDesign.Brush.Foreground"), RenderedView.Descendants<TextBlock>(tab).Single(text => text.Name == "HeaderText").Foreground,
                "White cannot be read without the blue surface.");
        }

        private static double NameOpacity(TabItem tab)
        {
            double opacity = 1;
            for (DependencyObject element = RenderedView.Descendants<TextBlock>(tab).Single(text => text.Name == "HeaderText"); element != null; element = VisualTreeHelper.GetParent(element))
                opacity *= element is UIElement visual ? visual.Opacity : 1;
            return opacity;
        }

        private static TextBlock Value(DependencyObject page, string property)
            => RenderedView.Descendants<TextBlock>(page).Single(text => text.GetBindingExpression(FrameworkElement.TagProperty)?.ParentBinding.Path.Path == property
                || text.GetBindingExpression(TextBlock.ForegroundProperty)?.ParentBinding.Path.Path == property);

        private static FrameworkElement StatusBar(Values values)
        {
            var page = Themed("StateView.xaml", true);
            page.DataContext = values;
            page.UpdateLayout();
            page.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            return page;
        }

        private static FrameworkElement Themed(string view, bool isDark)
        {
            var page = RenderedView.Load(view, 1600, 60);
            foreach (var (key, _, _) in Palette)
                page.Resources[key] = new SolidColorBrush(PaletteColor(key, isDark));
            page.Resources["MaterialDesign.Brush.Foreground"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(isDark ? "#DDFFFFFF" : "#DD000000"));
            return page;
        }

        private static ResourceDictionary Resources(FrameworkElement page) => ((FrameworkElement)((Grid)page).Children[0]).Resources;

        private static T Show<T>(FrameworkElement page, T element) where T : UIElement
        {
            ((Grid)page).Children.Add(element);
            page.UpdateLayout();
            return element;
        }

        private static Color PaletteColor(string key, bool isDark)
        {
            var entry = Palette.SingleOrDefault(brush => brush.Key == key);
            Assert.IsNotNull(entry.Key, key);
            return (Color)ColorConverter.ConvertFromString(isDark ? entry.Dark : entry.Light);
        }

        private static Color Over(Color color, Color background)
        {
            byte Mix(byte front, byte back) => (byte)Math.Round(back + (front - back) * color.A / 255d);
            return Color.FromRgb(Mix(color.R, background.R), Mix(color.G, background.G), Mix(color.B, background.B));
        }

        private sealed class Values
        {
            public bool IsLoggedIn { get; set; }
            public bool IsLoggingActive { get; set; }
            public bool IsOverlayActive { get; set; }
            public bool CanSwitchOverlay { get; set; } = true;
            public bool IsHookOverlayStatusVisible { get; set; }
            public string HookOverlayStatusColor { get; set; }
            public string ResizableBarStatusColor { get; set; }
        }
    }
}
