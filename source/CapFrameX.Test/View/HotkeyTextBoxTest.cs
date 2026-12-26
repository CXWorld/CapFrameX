using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Interop;
using CapFrameX.Hotkey;
using CapFrameX.View;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// A hotkey box takes every key as the new hotkey, except the ones that move the focus: with them
    /// a walk through the page with Tab replaced the hotkey.
    /// </summary>
    [STATestClass]
    public class HotkeyTextBoxTest
    {
        [TestMethod]
        [DataRow(Key.Tab, ModifierKeys.None, true)]
        [DataRow(Key.Tab, ModifierKeys.Shift, true)]
        [DataRow(Key.Tab, ModifierKeys.Control, false)]
        [DataRow(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift, false)]
        [DataRow(Key.O, ModifierKeys.None, false)]
        [DataRow(Key.O, ModifierKeys.Shift, false)]
        [DataRow(Key.Escape, ModifierKeys.None, false)]
        public void OnlyTabAndShiftTabMoveTheFocus(Key key, ModifierKeys modifiers, bool expected)
        {
            Assert.AreEqual(expected, CXHotkey.MovesFocus(key, modifiers));
        }

        [TestMethod]
        [DynamicData(nameof(Handlers))]
        public void EveryHotkeyBoxLeavesTabToTheFocus(string view, string handler)
        {
            Type type = typeof(OverlayView).Assembly.GetType(view);
            using var source = new HwndSource(new HwndSourceParameters("Hotkey box"));
            var pressed = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Tab) { RoutedEvent = Keyboard.PreviewKeyDownEvent };

            try
            {
                // The page needs the resources of the application, its key handler does not need the page.
                type.GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(RuntimeHelpers.GetUninitializedObject(type), [null, pressed]);
            }
            catch (TargetInvocationException)
            {
            }

            Assert.IsFalse(pressed.Handled, $"{type.Name}.{handler} keeps Tab as a hotkey.");
        }

        private static IEnumerable<object[]> Handlers => typeof(OverlayView).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(method => method.Name.EndsWith("HotkeyTextBox_PreviewKeyDown"))
            .Select(method => new object[] { method.DeclaringType.FullName, method.Name });
    }
}
