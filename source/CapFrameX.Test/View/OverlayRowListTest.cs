using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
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
using CapFrameX.PresentMonInterface;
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

        [TestCleanup]
        public void Cleanup() => _window?.Dispose();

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

        private void Show(string profile)
        {
            var entries = OverlayRowProfile.Parse(profile).ToArray();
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
            _control = new OverlayRowEditorControl { DataContext = model };
            _window = new HwndSource(new HwndSourceParameters("CxTest") { Width = 780, Height = 480, WindowStyle = 0 }) { RootVisual = _control };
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
            _list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, _window, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Pump();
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
