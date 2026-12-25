using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO.Packaging;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Overlay;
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

        private static OverlayRowEditorControl Create(out OverlayRowEditor editor)
        {
            _ = PackUriHelper.UriSchemePack; // registers the pack scheme
            var entries = new ObservableCollection<IOverlayEntry>
            {
                new OverlayEntryWrapper("/nvme/0/temperature/0")
                {
                    Description = LongName, GroupName = "SSD",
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
