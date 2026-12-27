using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using System.Xml.Linq;
using CapFrameX.Contracts.Configuration;
using CapFrameX.View;
using CapFrameX.View.Controls;
using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// A number box that is left without a number shows the value in use again.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class NumberBoxTest
    {
        [TestMethod]
        [DataRow("DataView.xaml", "FirstSeconds")]
        [DataRow("DataView.xaml", "LastSeconds")]
        [DataRow("SynchronizationView.xaml", "InputLagOffset")]
        [DataRow("OverlayView.xaml", "OSDPositionX")]
        public void ABoxLeftEmpty_ShowsTheValueInUseAgain(string view, string property)
        {
            var values = new Values { FirstSeconds = 1.5, LastSeconds = 9, InputLagOffset = 12, OSDPositionX = 30 };
            var box = Box(view, property, values);
            string shown = box.Text;
            Assert.AreNotEqual(string.Empty, shown);

            box.Text = string.Empty;
            Leave(box);

            Assert.AreEqual(shown, box.Text);
            Assert.IsFalse(Validation.GetHasError(box));
        }

        [TestMethod]
        [DataRow("DataView.xaml", "FirstSeconds")]
        [DataRow("OverlayView.xaml", "OSDPositionX")]
        public void ANumberBox_HasNoMessageOfWpf(string view, string property)
            => Assert.IsNull(Validation.GetErrorTemplate(Box(view, property, new Values())));

        [TestMethod]
        public void ANumber_IsStillTakenOver()
        {
            var values = new Values { FirstSeconds = 1.5 };
            var box = Box("DataView.xaml", "FirstSeconds", values);

            box.Text = "2.25";
            Leave(box);

            Assert.AreEqual(2.25, values.FirstSeconds);
            Assert.AreEqual("2.25", box.Text);
        }

        // A binding takes a comma for a thousands separator: "1,5" became 15.
        [TestMethod]
        [DataRow("DataView.xaml", "FirstSeconds", "1,5", "1.5")]
        [DataRow("DataView.xaml", "FirstSeconds", "2.25", "2.25")]
        [DataRow("DataView.xaml", "FirstSeconds", "1,234.5", "3")]
        [DataRow("OverlayView.xaml", "OSDPositionX", "1,5", "30")]
        [DataRow("OverlayView.xaml", "OSDPositionX", "15", "15")]
        public void APastedComma_IsADecimalPoint(string view, string property, string pasted, string used)
        {
            var values = new Values { FirstSeconds = 3, OSDPositionX = 30 };
            var box = Box(view, property, values);

            var paste = new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText, pasted), false, DataFormats.UnicodeText);
            box.RaiseEvent(paste);
            box.Text = (string)paste.DataObject.GetData(DataFormats.UnicodeText);
            Leave(box);

            object value = typeof(Values).GetProperty(property).GetValue(values);
            Assert.AreEqual(used, Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        // The mouse ends the entry here. It wrote 500 into an empty box, and a number was only taken
        // over with the next click into something else.
        [TestMethod]
        [DataRow("", "1920", 1920)]
        [DataRow("0", "1920", 1920)]
        [DataRow("00", "1920", 1920)]
        [DataRow("1280", "1280", 1280)]
        public void TheExportResolution_IsTakenOverWhenTheMouseLeaves(string text, string shown, int used)
        {
            var settings = ExportResolution();
            var box = ExportBox(settings, nameof(ColorbarViewModel.HorizontalGraphExportRes));
            Focus(new StackPanel { Children = { box } }, box);
            box.Text = text;

            MouseLeaves(box);

            Assert.AreEqual(shown, box.Text);
            Assert.AreEqual(used, settings.HorizontalGraphExportRes);
        }

        [TestMethod]
        public void TheMouseLeavingABox_DoesNotEndTheEntryInTheOther()
        {
            var settings = ExportResolution();
            var width = ExportBox(settings, nameof(ColorbarViewModel.HorizontalGraphExportRes));
            var height = ExportBox(settings, nameof(ColorbarViewModel.VerticalGraphExportRes));
            Focus(new StackPanel { Children = { width, height } }, height);
            height.Text = "10";

            MouseLeaves(width);

            Assert.IsTrue(height.IsFocused);
            Assert.AreEqual(1080, settings.VerticalGraphExportRes);
        }

        private static IAppConfiguration ExportResolution()
        {
            var settings = new Mock<IAppConfiguration>().SetupAllProperties().Object;
            settings.HorizontalGraphExportRes = 1920;
            settings.VerticalGraphExportRes = 1080;
            return settings;
        }

        private static TextBox ExportBox(IAppConfiguration settings, string property)
        {
            var viewModel = (ColorbarViewModel)RuntimeHelpers.GetUninitializedObject(typeof(ColorbarViewModel));
            typeof(ColorbarViewModel).GetField("_appConfiguration", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(viewModel, settings);
            var box = new TextBox();
            box.SetBinding(TextBox.TextProperty, new Binding(property)
                { Source = viewModel, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
            InvalidText.SetRestoresValue(box, true);
            return box;
        }

        private static void Focus(Panel page, TextBox box)
        {
            FocusManager.SetIsFocusScope(page, true);
            FocusManager.SetFocusedElement(page, box);
        }

        private static void MouseLeaves(TextBox box)
            => typeof(ColorbarView).GetMethod("TextBox_MouseLeave", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(RuntimeHelpers.GetUninitializedObject(typeof(ColorbarView)), [box, null]);

        // The boxes in popups are not laid out, so the XAML is checked. A box that takes text, shows a
        // hint for "no value" or has its own handling is not in the list.
        [TestMethod]
        [DataRow("DataView.xaml", "FirstSeconds", "LastSeconds", "StutteringLowFPSThreshold", "StutteringFactor")]
        [DataRow("ComparisonView.xaml", "FirstSeconds", "LastSeconds", "FirstSeconds", "LastSeconds")]
        [DataRow("SynchronizationView.xaml", "InputLagOffset")]
        [DataRow("OverlayView.xaml", "OSDPositionX", "OSDPositionY", "OsdMarginX", "OsdMarginY", "OsdPixelOrbitInterval", "OsdPixelOrbitRadius")]
        [DataRow("ColorbarView.xaml", "HorizontalGraphExportRes", "VerticalGraphExportRes")]
        [DataRow("Controls/OverlayRowEditorControl.xaml", "RowEditor.SelectedRow.FontSize", "SelectedOverlayEntry.ValueFontSize")]
        public void TheNumberBoxes_RestoreTheirValue(string view, params string[] properties)
        {
            var restored = RenderedView.Source("CapFrameX.View", view.Replace('/', Path.DirectorySeparatorChar)).Descendants()
                .Where(element => element.Name.LocalName == "TextBox"
                    && element.Attributes().Any(attribute => attribute.Name.LocalName == "InvalidText.RestoresValue" && attribute.Value == "True"))
                .Select(BoundProperty).ToList();

            CollectionAssert.AreEquivalent(properties, restored);
        }

        private static string BoundProperty(XElement box)
            => box.Attribute("Text")?.Value.Split(',')[0].Replace("{Binding ", string.Empty).TrimEnd('}')
                ?? box.Descendants().Single(element => element.Name.LocalName == "Binding").Attribute("Path").Value;

        private static TextBox Box(string view, string property, Values values)
        {
            var page = RenderedView.Load(view, 1200, 900);
            var box = AllTextBoxes(page).First(item => item.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == property);
            box.DataContext = values;
            // Bindings start with the dispatcher's next run.
            page.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            return box;
        }

        private static IEnumerable<TextBox> AllTextBoxes(DependencyObject root)
        {
            if (root is TextBox box)
                yield return box;
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(AllTextBoxes))
                yield return child;
        }

        private static void Leave(TextBox box) => box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent, box));

        private sealed class Values
        {
            public double FirstSeconds { get; set; }
            public double LastSeconds { get; set; }
            public int InputLagOffset { get; set; }
            public int OSDPositionX { get; set; }
        }
    }
}
