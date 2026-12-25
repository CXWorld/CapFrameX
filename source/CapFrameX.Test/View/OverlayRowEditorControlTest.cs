using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO.Packaging;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Overlay;
using CapFrameX.View.Controls;
using CapFrameX.ViewModel.OverlayRows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    /// <summary>The right side of the row overlay page at the size it has in the smallest window.</summary>
    [STATestClass]
    [DoNotParallelize]
    public class OverlayRowEditorControlTest
    {
        private string _uiLanguage;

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

        private static OverlayRowEditorControl Create(out OverlayRowEditor editor)
        {
            _ = PackUriHelper.UriSchemePack; // registers the pack scheme
            var entries = new ObservableCollection<IOverlayEntry>
            {
                new OverlayEntryWrapper("/nvme/0/temperature/0")
                {
                    Description = "Samsung SSD 990 PRO with Heatsink 2TB Drive Temperature (°C)", GroupName = "SSD",
                    OverlayEntryType = EOverlayEntryType.HDD, ShowOnOverlay = true, ShowOnOverlayIsEnabled = true, IsNumeric = true
                }
            };
            editor = new OverlayRowEditor(entries, _ => { });
            editor.Reset();
            editor.SelectEntry(entries[0]);
            return new OverlayRowEditorControl { DataContext = new Model { RowEditor = editor }, FontFamily = new FontFamily("Segoe UI") };
        }

        private static void Layout(OverlayRowEditorControl control)
        {
            // The bindings to the languages update on the dispatcher.
            control.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            control.Measure(new Size(780, 470));
            control.Arrange(new Rect(0, 0, 780, 470));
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
