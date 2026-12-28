using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO.Packaging;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Overlay;
using CapFrameX.View;
using CapFrameX.View.Controls;
using CapFrameX.ViewModel.OverlayRows;
using MaterialDesignThemes.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    /// <summary>The right side of the row overlay page at the size it has in the smallest window.</summary>
    [STATestClass]
    [DoNotParallelize]
    public class OverlayRowEditorControlTest
    {
        private const string LongName = "Samsung SSD 990 PRO with Heatsink 2TB Drive Temperature (°C)";

        private string _uiLanguage;

        // The font of the main window.
        private static FontFamily AppFont => (FontFamily)new MaterialDesignFontExtension().ProvideValue(null);

        // What the control reads from the OverlayViewModel.
        private sealed class Model
        {
            public OverlayRowEditor RowEditor { get; init; }
            public IOverlayEntry SelectedOverlayEntry => RowEditor.SelectedValue?.Entry;
            public bool OverlayItemsOptionsEnabled => true;
        }

        [TestInitialize]
        public void Initialize()
        {
            _uiLanguage = CxLang.Instance.UiLanguage;
            CxLang.Instance.SetUiLanguage("en");
        }

        [TestCleanup]
        public void Cleanup() => CxLang.Instance.SetUiLanguage(_uiLanguage);

        [TestMethod]
        public void ASearchWithoutResult_ShowsAMessageForScreenReadersToo()
        {
            var control = Create(out var editor);
            editor.SelectedPane = 1;
            Layout(control);
            Assert.IsNull(Find(control, CxLang.T("OverlayRows_NothingFound")));

            editor.CatalogSearchText = "xyz";
            Layout(control);

            var message = Find(control, CxLang.T("OverlayRows_NothingFound"));
            Assert.IsNotNull(message);
            Assert.AreEqual(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(message));
            Assert.AreEqual(message.Text, UIElementAutomationPeer.CreatePeerForElement(message).GetName());
        }

        [TestMethod]
        public void TheAppRow_SaysWhatItsNameBecomes()
        {
            var control = Create(out var editor);
            Layout(control);
            Assert.IsNull(Find(control, CxLang.T("OverlayRows_AppNameHint")));

            editor.SelectedRow.Name = "<APP>";
            Layout(control);

            AssertWrapped(Find(control, CxLang.T("OverlayRows_AppNameHint")));
        }

        [TestMethod]
        public void ALongText_LeavesRoomForItsName()
        {
            var control = Create(out var editor, "CustomGPU", "Custom GPU Name");
            var entry = editor.SelectedValue.Entry;
            entry.IsNumeric = false;
            entry.Value = "NVIDIA GeForce RTX 3070 with a description that is far too long for any row of the list";
            editor.RefreshValues();
            Layout(control);

            var name = Visuals(control).OfType<TextBlock>().Single(text => text.Text == "Custom GPU Name" && IsInList(text));
            var text = Visuals(control).OfType<TextBlock>().Single(block => block.Text == (string)entry.Value);
            Assert.IsGreaterThanOrEqualTo(name.DesiredSize.Width, name.ActualWidth, "the name is complete");
            Assert.AreEqual(TextTrimming.CharacterEllipsis, text.TextTrimming);
            Assert.IsLessThanOrEqualTo(180, text.ActualWidth);
        }

        [TestMethod]
        public void Colors_SayWhatTheyColor()
        {
            var control = Create(out _);
            Layout(control);

            foreach (string key in new[] { "OverlayRows_NameColor", "OverlayRows_ValueColor" })
                Assert.IsNotNull(Find(control, CxLang.T(key)), key);

            var swatches = Visuals(control).OfType<CXColorPicker>().ToList();
            Assert.AreEqual("Name color, Value color, Upper limit and color, Lower limit and color",
                string.Join(", ", swatches.Select(swatch => swatch.ToolTip)));
            // The picker itself is unknown to screen readers, its button is not.
            foreach (var swatch in swatches)
                Assert.AreEqual(swatch.ToolTip, AutomationProperties.GetName(Visuals(swatch).OfType<ToggleButton>().First()));
        }

        [TestMethod]
        public void Sizes_SayWhatTheyChange()
        {
            var control = Create(out var editor);
            editor.IsMoreOptionsOpen = true;
            Layout(control);

            foreach (string name in new[] { "Name size", "Value size" })
            {
                string hint = (string)((FrameworkElement)Find(control, name).Parent).ToolTip;
                StringAssert.StartsWith(hint, "How large the " + name.Split(' ')[0].ToLowerInvariant());
            }
        }

        [TestMethod]
        public void LongNames_AreReadableToTheEnd()
        {
            var control = Create(out var editor);
            Layout(control);
            AssertWrapped(Visuals(control).OfType<TextBlock>().Single(text => text.Text == LongName && !IsInList(text)));

            editor.SelectedPane = 1;
            editor.CatalogSearchText = "ssd";
            Layout(control);
            AssertWrapped(Visuals(control).OfType<TextBlock>().Single(text => text.Text == LongName && !IsInList(text, "RowList")));
        }

        [TestMethod]
        [DataRow("en")]
        [DataRow("de")]
        [DataRow("es")]
        [DataRow("pt")]
        [DataRow("ko")]
        [DataRow("ru")]
        [DataRow("zh")]
        public void MoreOptions_ShowTheirWholeSummaryInTheSmallestWindow(string language)
        {
            CxLang.Instance.SetUiLanguage(language);
            var control = Create(out _);
            Layout(control, height: 200); // with the scroll bar

            var summary = Find(control, CxLang.T("OverlayRows_MoreOptionsSummary"));
            Assert.IsFalse(TrimmedTextToolTip.IsTrimmed(summary), $"{summary.Text}: {summary.ActualWidth}");
        }

        [TestMethod]
        public void CopyStylePopup_StandsOutAndIsAsWideAsItsButton()
        {
            var control = Create(out _);
            Brush background = new SolidColorBrush(Colors.Navy), line = new SolidColorBrush(Colors.Silver);
            control.Resources["Cx.Brush.Floating.Background"] = background;
            control.Resources["Cx.Brush.Floating.Border"] = line;
            Layout(control);

            var popup = (Popup)control.FindName("CopyStylePopup");
            var surface = (Border)popup.Child;
            Assert.AreEqual(background, surface.Background);
            Assert.AreEqual(line, surface.BorderBrush);
            Assert.AreEqual(new Thickness(1), surface.BorderThickness);
            Assert.AreEqual(((Button)control.FindName("CopyStyleButton")).ActualWidth, surface.Width);
            // WPF leaves out the margin of the child when it places a popup: no offset puts both edges on the button's.
            Assert.AreEqual(0, popup.HorizontalOffset);
            Assert.IsLessThan(0, popup.VerticalOffset, "above the button, not on it");
        }

        [TestMethod]
        public void CopyStylePopup_SaysWhatIsCopiedAndWhere()
        {
            var control = Create(out _);
            Layout(control);

            var texts = Logical(((Popup)control.FindName("CopyStylePopup")).Child).OfType<TextBlock>().Select(text => text.Text);
            Assert.AreEqual("What to copy, Copy to", string.Join(", ", texts));
        }

        [TestMethod]
        public void Menus_StandOutFromThePage()
        {
            _ = PackUriHelper.UriSchemePack;
            var menus = Logical(new OverlayProfileBar()).OfType<Button>().Select(button => button.ContextMenu).Where(menu => menu != null)
                .Append(((ListBox)Create(out _).FindName("RowList")).ContextMenu).ToList();
            Assert.HasCount(3, menus);

            foreach (var menu in menus)
            {
                Brush background = new SolidColorBrush(Colors.Navy), line = new SolidColorBrush(Colors.Silver);
                menu.Resources["Cx.Brush.Floating.Background"] = background;
                menu.Resources["Cx.Brush.Floating.Border"] = line;
                menu.ApplyTemplate();

                Assert.IsTrue(Visuals(menu).OfType<Border>().Any(border => border.Background == background && border.BorderBrush == line
                    && border.BorderThickness == new Thickness(1)));
            }
        }

        // Both buttons stand at the right end of the page: a menu that starts at their left edge leaves the window.
        [TestMethod]
        public void MenusOfTheProfileBar_EndWithTheirButtonAndStandCloseBelowIt()
        {
            foreach (var button in MenuButtons())
            {
                var menu = button.ContextMenu;
                menu.ApplyTemplate();
                Assert.AreEqual(PlacementMode.Custom, menu.Placement);
                double scale = VisualTreeHelper.GetDpi(button).DpiScaleX;
                double shadow = Visuals(menu).OfType<Border>().First().Margin.Right * scale;
                Size menuSize = new(260, 200), buttonSize = new(100, 26);

                var position = menu.CustomPopupPlacementCallback(menuSize, buttonSize, new Point()).Single().Point;

                Assert.AreEqual(buttonSize.Width, position.X + menuSize.Width - shadow, 0.01);
                Assert.AreEqual(buttonSize.Height + 4 * scale, position.Y + shadow, 0.01);
            }
        }

        [TestMethod]
        public void TheSubmenu_StartsLevelWithItsMenuAndLooksLikeIt()
        {
            var menu = MenuButtons().Select(button => button.ContextMenu).Single(menu => menu.Items.OfType<MenuItem>().Any(item => item.HasItems));
            var item = menu.Items.OfType<MenuItem>().Single(item => item.HasItems);
            Assert.AreEqual(item, menu.Items[0]);
            Brush background = new SolidColorBrush(Colors.Navy), line = new SolidColorBrush(Colors.Silver);
            menu.Resources["Cx.Brush.Floating.Background"] = background;
            menu.Resources["Cx.Brush.Floating.Border"] = line;
            menu.Measure(new Size(800, 600));
            item.ApplyTemplate();
            item.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));

            var popup = (Popup)item.Template.FindName("PART_Popup", item);
            var surface = (Border)popup.Child;
            Assert.AreEqual(line, surface.BorderBrush);
            Assert.AreEqual(background, surface.Background);
            double above = Visuals(menu).OfType<Border>().First().BorderThickness.Top + Visuals(menu).OfType<ItemsPresenter>().Single().Margin.Top;
            Assert.AreEqual(-above, popup.VerticalOffset);
            Assert.AreEqual(Visuals(menu).OfType<ItemsPresenter>().Single().Margin, MenuAssist.GetMenuItemsPresenterMargin(surface));
        }

        // The sizes are whole percentages: "1,5" became 15. A limit can have decimals.
        [TestMethod]
        [DataRow("RowEditor.SelectionNameSize", false)]
        [DataRow("RowEditor.SelectionValueSize", false)]
        [DataRow("RowEditor.SelectedRow.FontSize", false)]
        [DataRow("SelectedOverlayEntry.ValueFontSize", false)]
        [DataRow("SelectedOverlayEntry.UpperLimitValue", true)]
        [DataRow("SelectedOverlayEntry.LowerLimitValue", true)]
        public void NumberBoxes_TakeAComma_OnlyWhereDecimalsCount(string property, bool takesComma)
        {
            var box = Logical(Create(out _)).OfType<TextBox>()
                .Single(item => item.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == property);

            Assert.IsTrue(Takes(box, "5"));
            Assert.IsFalse(Takes(box, "a"));
            foreach (string text in new[] { ",", ".", "-" })
                Assert.AreEqual(takesComma, Takes(box, text), text);
        }

        private static bool Takes(TextBox box, string text)
        {
            var typed = new TextCompositionEventArgs(InputManager.Current.PrimaryKeyboardDevice, new TextComposition(InputManager.Current, box, text))
                { RoutedEvent = UIElement.PreviewTextInputEvent };
            box.RaiseEvent(typed);
            return !typed.Handled;
        }

        private static List<Button> MenuButtons()
        {
            _ = PackUriHelper.UriSchemePack;
            var buttons = Logical(new OverlayProfileBar()).OfType<Button>().Where(button => button.ContextMenu != null).ToList();
            Assert.HasCount(2, buttons);
            return buttons;
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void MenuColors_DifferFromTheCardsInBothThemes(bool isDark)
        {
            var palette = ((string Key, string Dark, string Light)[])typeof(ColorbarView)
                .GetField("BrandPalette", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            Color Get(string key)
            {
                var entry = palette.SingleOrDefault(brush => brush.Key == key);
                Assert.IsNotNull(entry.Key, key);
                return (Color)ColorConverter.ConvertFromString(isDark ? entry.Dark : entry.Light);
            }

            var card = Get("MaterialDesign.Brush.TextBox.FilledBackground");
            Assert.IsGreaterThanOrEqualTo(15, Get("Cx.Brush.Floating.Background").R - card.R);
            Assert.IsGreaterThanOrEqualTo(40, Math.Abs(Get("Cx.Brush.Floating.Border").R - card.R));
        }

        private static IEnumerable<DependencyObject> Logical(DependencyObject root)
            => LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(Logical).Prepend(root);

        private static void AssertWrapped(TextBlock text)
        {
            Assert.AreEqual(TextWrapping.Wrap, text.TextWrapping);
            Assert.IsGreaterThan(text.FontSize * 2, text.ActualHeight, "two lines");
            for (DependencyObject parent = text; parent is not (ScrollViewer or OverlayRowEditorControl); parent = VisualTreeHelper.GetParent(parent))
            {
                if (parent is FrameworkElement element)
                    Assert.IsLessThanOrEqualTo(element.ActualHeight, text.TranslatePoint(new Point(0, text.ActualHeight), element).Y, element.ToString());
            }
        }

        private static bool IsInList(DependencyObject element, string name = null)
        {
            for (; element != null; element = VisualTreeHelper.GetParent(element))
            {
                if (element is ListBox list && (name == null || list.Name == name))
                    return true;
            }

            return false;
        }

        private static OverlayRowEditorControl Create(out OverlayRowEditor editor, string identifier = "/nvme/0/temperature/0", string name = LongName)
        {
            _ = PackUriHelper.UriSchemePack; // registers the pack scheme
            var entries = new ObservableCollection<IOverlayEntry>
            {
                new OverlayEntryWrapper(identifier)
                {
                    Description = name, GroupName = "SSD",
                    OverlayEntryType = EOverlayEntryType.HDD, ShowOnOverlay = true, ShowOnOverlayIsEnabled = true, IsNumeric = true
                }
            };
            editor = new OverlayRowEditor(entries, _ => { });
            editor.Reset();
            editor.SelectEntry(entries[0], pick: true);
            return new OverlayRowEditorControl { DataContext = new Model { RowEditor = editor }, FontFamily = AppFont };
        }

        private static void Layout(OverlayRowEditorControl control, double height = 470)
        {
            // The bindings to the languages update on the dispatcher.
            control.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            control.Measure(new Size(780, height));
            control.Arrange(new Rect(0, 0, 780, height));
            control.UpdateLayout();
        }

        private static TextBlock Find(DependencyObject root, string text)
            => Visuals(root).OfType<TextBlock>().FirstOrDefault(block => block.Text == text);

        // What is laid out; a collapsed part has no size.
        private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
        {
            if (root is UIElement { Visibility: not Visibility.Visible })
                yield break;
            yield return root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                foreach (var child in Visuals(VisualTreeHelper.GetChild(root, i)))
                    yield return child;
            }
        }
    }
}
