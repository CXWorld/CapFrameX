using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.Hardware.Controller;
using CapFrameX.Overlay;
using CapFrameX.PresentMonInterface;
using CapFrameX.Test.Localization;
using CapFrameX.Test.ViewModel.OverlayRows;
using CapFrameX.View.Controls;
using CapFrameX.ViewModel;
using CapFrameX.ViewModel.OverlayRows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.View
{
    /// <summary>The list "In overlay" with real mouse and key events, in a window that is never shown.</summary>
    [STATestClass]
    public class OverlayRowListTest
    {
        private HwndSource _window;
        private OverlayRowEditorControl _control;
        private ListBox _list;
        private OverlayRowEditor _editor;

        private CxLangSubscriptions _languageSubscriptions;

        [TestCleanup]
        public void Cleanup()
        {
            _window?.Dispose();
            _languageSubscriptions?.Dispose();
            CxLang.Instance.SetUiLanguage("en");
        }

        [TestMethod]
        public void Delete_RemovesWhatWasClicked()
        {
            Show("A:a1 a2, B:b1 b2");
            Click(Chip("a2"));
            Press(Key.Delete);
            Assert.AreEqual("A:a1, B:b1 b2", Rows());

            Click(Label("B"));
            Press(Key.Delete);
            Assert.AreEqual("A:a1", Rows());
        }

        [TestMethod]
        public void AnEmptyLine_IsClickedAndRemoved()
        {
            Show("A:a, _, B:b");
            Click(Label("B"));
            var line = _editor.Items[1];
            var text = Find<TextBlock>(_list).Single(element => element.DataContext == line);

            Click(text);
            Assert.IsFalse(_editor.HasSelection);
            Press(Key.Delete);
            Assert.AreEqual("A:a, _, B:b", Rows(), "Delete must not remove the row selected before");

            Click(Label("B"));
            var remove = Find<Button>(_list).Single(button => button.DataContext == line);
            Assert.AreEqual(CxLang.T("OverlayRows_RemoveThisEmptyLine"), AutomationProperties.GetName(remove));
            Assert.IsTrue(remove.IsVisible && remove.Focusable, "there for the keyboard, too");
            ((IInvokeProvider)new ButtonAutomationPeer(remove)).Invoke();
            Pump();
            Assert.AreEqual("A:a, B:b", Rows());
            Press(Key.Delete);
            Assert.AreEqual("A:a, B:b", Rows());
        }

        [TestMethod]
        public void AltAndTheArrows_MoveTheSelectedRow()
        {
            Show("A:a, B:b, C:c");
            Click(Label("B"));
            Press(Key.Up, ModifierKeys.Alt);
            Assert.AreEqual("B:b, A:a, C:c", Rows());
            Press(Key.Down, ModifierKeys.Alt);
            Press(Key.Down, ModifierKeys.Alt);
            Assert.AreEqual("A:a, C:c, B:b", Rows());
            Press(Key.Up);
            Assert.AreEqual("C", _editor.SelectedRow.Name, "without Alt they select");
        }

        [TestMethod]
        public void TheMenuOfARow_ActsOnTheRowBelowTheMouse()
        {
            Show("A:a, _, B:b, C:c, D:d");
            Click(Label("A"));
            Click(Label("C"), MouseButton.Right);
            Assert.AreEqual("C", _editor.SelectedRow.Name);
            Assert.IsTrue(OpensMenu(Label("C")));

            _editor.Press(_editor.SelectedRow, control: false, shift: false);
            _editor.SelectNeighbour(1, extend: true);
            Click(Label("D"), MouseButton.Right);
            Assert.AreEqual(2, _editor.SelectedRows.Count, "a selected row stands for all selected ones");

            var line = Find<TextBlock>(_list).Single(element => element.DataContext is OverlayEmptyLineItem);
            Click(line, MouseButton.Right);
            Assert.IsFalse(OpensMenu(line));
            Assert.AreEqual(2, _editor.SelectedRows.Count);

            _list.ContextMenu.PlacementTarget = _list; // WPF does this when it opens the menu
            Pump();
            var items = _list.ContextMenu.Items.OfType<MenuItem>().ToList();
            Assert.AreSame(_editor.MoveUpCommand, items[0].Command);
            Assert.AreEqual("Alt+\u2191", items[0].InputGestureText);
            Assert.AreSame(_editor.MoveDownCommand, items[1].Command);
            Assert.AreEqual("Alt+\u2193", items[1].InputGestureText);
            Assert.AreSame(_editor.JoinRowAboveCommand, items[2].Command);
        }

        [TestMethod]
        [DataRow("%  ", 9.0, 10.0, 100.0)]
        [DataRow("MHz", 800.0, 1111.0, 4500.0)]
        public void NewReadings_DoNotMoveTheNextValue(string unit, params double[] readings)
        {
            Show("A:a1 a2");
            var entry = _editor.Items.OfType<OverlayRowItem>().Single().Values[0].Entry;
            entry.ValueUnitFormat = unit;
            entry.ValueAlignmentAndDigits = "{0,5:F0}";
            var places = new List<double>();
            foreach (double reading in readings)
            {
                entry.Value = reading;
                _editor.RefreshValues();
                Pump();
                Assert.IsTrue(Find<TextBlock>(_list).Any(text => text.Text == $"{reading}" && text.IsVisible));
                places.Add(Bounds(Chip("a2")).X);
            }

            Assert.AreEqual(1, places.Distinct().Count(), string.Join(" ", places));
        }

        // 780x480 is what the smallest window of 1224x660 leaves for the page.
        [TestMethod]
        public void TheHint_FitsInEveryLanguage()
        {
            foreach (string language in CxLang.Instance.Languages.Select(option => option.Code))
            {
                CxLang.Instance.SetUiLanguage(language);
                Show("A:a, B:b");
                string text = CxLang.T("OverlayRows_DragHint");
                var hint = Find<TextBlock>(_control).Single(element => element.Text == text);
                hint.Measure(new Size(hint.TextWrapping == TextWrapping.Wrap ? hint.ActualWidth : double.PositiveInfinity, double.PositiveInfinity));

                Assert.IsTrue(hint.DesiredSize.Width <= hint.ActualWidth + 1, $"{language}: cut off at the side");
                Assert.IsTrue(hint.DesiredSize.Height <= 26.5, $"{language}: {hint.DesiredSize.Height} high");
                Assert.IsTrue(Bounds(hint).Right <= Bounds(_list).Right, $"{language}: ends outside of the list");
                foreach (var other in Find<TextBlock>(_control).Where(element => element != hint && element.IsVisible))
                    Assert.IsFalse(Bounds(hint).IntersectsWith(Bounds(other)), $"{language}: covers \"{other.Text}\"");
                Cleanup();
            }
        }

        [TestMethod]
        public void AShortenedValue_KeepsItsUnit()
        {
            // As wide as in the smallest window, where "CPU Package (W)" and "CPU Package (°C)" both read "CPU Package…".
            Show("CPU Package:watts degrees", entries =>
            {
                Prepare(entries[0], "CPU Package (W)", 7.7, "{0,5:F1}", "W  ");
                Prepare(entries[1], "CPU Package (°C)", 70.0, "{0,5:F0}", "°C ");
            });

            var row = (OverlayRowItem)_editor.Items[0];
            Assert.IsTrue(row.Values.Any(value => Texts(value).Any(TrimmedTextToolTip.IsTrimmed)), "the names have to be too long here");
            foreach (var (value, unit) in row.Values.Zip(new[] { "(W)", "(°C)" }))
            {
                var text = Texts(value).Single(element => element.Text.EndsWith(unit, StringComparison.Ordinal));
                Assert.IsFalse(TrimmedTextToolTip.IsTrimmed(text), $"{unit} is cut off");
                Assert.IsTrue(Texts(value).All(other => other == text || Rect.Intersect(Bounds(other), Bounds(text)) is not { Width: > 0.5 }), $"{unit} is covered");
            }

            IEnumerable<TextBlock> Texts(OverlayValueItem value)
                => Find<TextBlock>(_list).Where(element => element.DataContext == value && element.IsVisible && element.Text.Length > 0);

            static void Prepare(IOverlayEntry entry, string description, double value, string digits, string unit)
            {
                ((OverlayEntryWrapper)entry).Description = description;
                entry.Value = value;
                entry.ValueAlignmentAndDigits = digits;
                entry.ValueUnitFormat = unit;
            }
        }

        private Rect Bounds(FrameworkElement element) => new(element.TranslatePoint(new Point(), _control), element.RenderSize);

        private static bool OpensMenu(UIElement element)
        {
            // The arguments have no public constructor; WPF raises the event before it opens the menu.
            var e = (ContextMenuEventArgs)Activator.CreateInstance(typeof(ContextMenuEventArgs), BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { element, true, 5.0, 5.0 }, null);
            element.RaiseEvent(e);
            return !e.Handled;
        }

        private void Show(string profile, Action<IOverlayEntry[]> prepare = null)
        {
            _languageSubscriptions = new CxLangSubscriptions();
            var entries = OverlayRowProfile.Parse(profile).ToArray();
            prepare?.Invoke(entries);
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupAllProperties();
            configuration.SetupGet(config => config.OnValueChanged).Returns(Observable.Never<(string key, object value)>());
            var provider = new Mock<IOverlayEntryProvider>();
            provider.Setup(service => service.GetOverlayEntries(It.IsAny<bool>())).Returns(Task.FromResult(entries));
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var model = new OverlayViewModel(Mock.Of<IOverlayService>(), provider.Object, configuration.Object, Mock.Of<IPathService>(),
                Mock.Of<ISensorService>(), Mock.Of<IRTSSService>(), Mock.Of<IThreadAffinityController>(), Mock.Of<IOnlineMetricService>(),
                Mock.Of<IOverlayTemplateService>(), hookLearnedProfileService: null, hookOverlayStatusService: null);
            _editor = model.RowEditor;
            _control = new OverlayRowEditorControl { DataContext = model, Width = 780, Height = 480 };
            // The font of the app's window.
            TextElement.SetFontFamily(_control, new FontFamily(new Uri("pack://application:,,,/"), "MaterialDesignThemes.Wpf;component/Resources/Roboto/#Roboto"));
            _window = new HwndSource(new HwndSourceParameters("CxTest") { Width = 2000, Height = 2000, WindowStyle = 0 }) { RootVisual = _control };
            _list = (ListBox)_control.FindName("RowList");
            Pump();
        }

        private string Rows() => OverlayRowProfile.Rows(_editor.Items.OfType<OverlayRowItem>().SelectMany(row => row.Values).Select(value => value.Entry));

        private TextBlock Chip(string label) => Find<TextBlock>(_list).Single(text => text.Text == label && text.DataContext is OverlayValueItem);

        private TextBlock Label(string label) => Find<TextBlock>(_list).Single(text => text.Text == label && text.DataContext is OverlayRowItem);

        private static void Click(UIElement element, MouseButton button = MouseButton.Left)
        {
            foreach (var routedEvent in new[] { Mouse.PreviewMouseDownEvent, Mouse.MouseDownEvent, Mouse.PreviewMouseUpEvent, Mouse.MouseUpEvent })
                element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, button) { RoutedEvent = routedEvent });
            Pump();
        }

        private void Press(Key key, ModifierKeys modifiers = ModifierKeys.None)
        {
            _list.RaiseEvent(new KeyEventArgs(new Keys(modifiers), _window, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Pump();
        }

        // Holds the modifiers down, whatever the real keyboard does.
        private sealed class Keys(ModifierKeys modifiers) : KeyboardDevice(InputManager.Current)
        {
            protected override KeyStates GetKeyStatesFromSystem(Key key) => key switch
            {
                Key.LeftAlt => modifiers.HasFlag(ModifierKeys.Alt),
                Key.LeftCtrl => modifiers.HasFlag(ModifierKeys.Control),
                Key.LeftShift => modifiers.HasFlag(ModifierKeys.Shift),
                _ => false
            } ? KeyStates.Down : KeyStates.None;
        }

        private static IEnumerable<T> Find<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                    yield return match;
                foreach (var nested in Find<T>(child))
                    yield return nested;
            }
        }

        private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
    }
}
