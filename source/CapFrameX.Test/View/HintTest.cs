using CapFrameX.Contracts.Localization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace CapFrameX.Test.View
{
    /// <summary>Pages without anything to show say what to do.</summary>
    [STATestClass]
    [DoNotParallelize]
    public class HintTest
    {
        [TestMethod]
        public void AnalysisWithoutARecord_SaysWhatToDo()
        {
            var values = new Values();
            var page = Load("DataView.xaml", values);
            var hint = Hint(page, "NoRecordHint");
            var charts = (FrameworkElement)hint.FindName("AnalysisContent") ?? RenderedView.Descendants<Grid>(page).Single(grid => grid.Name == "AnalysisContent");

            Assert.AreEqual(Visibility.Visible, hint.Visibility);
            Assert.IsGreaterThan(Panel.GetZIndex(charts), Panel.GetZIndex(hint));
            Assert.AreEqual(KeyboardNavigationMode.None, KeyboardNavigation.GetTabNavigation(charts), "What is covered must not take the keyboard.");
            var toolBar = RenderedView.Descendants<ToolBar>(page).Single();
            Assert.IsLessThanOrEqualTo(toolBar.TranslatePoint(new Point(), page).Y, hint.TranslatePoint(new Point(0, hint.ActualHeight), page).Y, "The tool bar stays, as on Comparison and Report.");

            values.RecordInfo = new object();
            Wait(page);
            Assert.AreEqual(Visibility.Collapsed, hint.Visibility);
            Assert.AreNotEqual(KeyboardNavigationMode.None, KeyboardNavigation.GetTabNavigation(charts));
        }

        [TestMethod]
        [DataRow("zzz", false, false, true)]
        [DataRow("", false, false, false)]
        [DataRow("zzz", true, false, false)]
        [DataRow("zzz", false, true, false)]
        public void SearchWithoutAResult_SaysSo(string text, bool isEmpty, bool isLoading, bool expected)
        {
            var page = Load("ControlView.xaml", new Values { DirectoryIsEmpty = isEmpty, DirectoryLoading = isLoading });
            RenderedView.Descendants<TextBox>(page).Single(box => box.Name == "RecordSearchBox").Text = text;
            Wait(page);

            Assert.AreEqual(expected ? Visibility.Visible : Visibility.Collapsed, Hint(page, "NoResultHint").Visibility);
        }

        [TestMethod]
        public void SearchWithAResult_ShowsNoHint()
        {
            var values = new Values();
            var page = Load("ControlView.xaml", values);
            RenderedView.Descendants<TextBox>(page).Single(box => box.Name == "RecordSearchBox").Text = "zzz";
            var hint = Hint(page, "NoResultHint");
            RenderedView.Descendants<DataGrid>(page).Single(grid => grid.Name == "RecordDataGrid").ItemsSource = new[] { "record" };
            Wait(page);

            Assert.AreEqual(Visibility.Collapsed, hint.Visibility);
        }

        // The row shows the selection. The keyboard can move without selecting, so its position stays visible.
        [TestMethod]
        public void ClickedCellOfARecord_HasNoFrameOfItsOwn()
        {
            var page = Load("ControlView.xaml", new Values());
            var records = RenderedView.Descendants<DataGrid>(page).Single(grid => grid.Name == "RecordDataGrid");
            var style = (Style)records.Resources[typeof(DataGridCell)];

            Assert.IsNotNull(style);
            var focus = style.Triggers.OfType<Trigger>().Single(trigger => trigger.Property == UIElement.IsKeyboardFocusWithinProperty);
            Assert.AreEqual(System.Windows.Media.Brushes.Transparent, focus.Setters.OfType<Setter>().Single(setter => setter.Property == Control.BorderBrushProperty).Value);
            Assert.IsNotNull(style.Setters.OfType<Setter>().Single(setter => setter.Property == FrameworkElement.FocusVisualStyleProperty).Value);
        }

        // Without any record there is nothing to click.
        [TestMethod]
        public void AnalysisWithoutAnyRecord_SaysHowToMakeOne()
        {
            var values = new Values { RecordListIsEmpty = true };
            var page = Load("DataView.xaml", values);
            var text = RenderedView.Descendants<TextBlock>(Hint(page, "NoRecordHint")).Single();

            Assert.AreEqual(CxLang.T("DataView_NoRecordsInFolder"), text.Text);

            values.RecordListIsEmpty = false;
            Wait(page);
            Assert.AreEqual(CxLang.T("DataView_NoRecordSelected"), text.Text);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void AnalysisHint_FollowsTheLanguage(bool recordListIsEmpty)
        {
            var page = Load("DataView.xaml", new Values { RecordListIsEmpty = recordListIsEmpty });
            string previous = CxLang.Instance.UiLanguage;
            try
            {
                CxLang.Instance.SetUiLanguage("de");
                Wait(page);
                Assert.AreEqual(CxLang.T(recordListIsEmpty ? "DataView_NoRecordsInFolder" : "DataView_NoRecordSelected"),
                    RenderedView.Descendants<TextBlock>(Hint(page, "NoRecordHint")).Single().Text);
            }
            finally
            {
                CxLang.Instance.SetUiLanguage(previous);
            }
        }

        private static FrameworkElement Load(string view, Values values)
        {
            var page = RenderedView.Load(view, 1070, 780);
            page.DataContext = values;
            Wait(page);
            return page;
        }

        private static FrameworkElement Hint(FrameworkElement page, string name)
            => RenderedView.Descendants<FrameworkElement>(page).Single(element => element.Name == name);

        private static void Wait(FrameworkElement page)
        {
            page.UpdateLayout();
            page.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            page.UpdateLayout();
        }

        private sealed class Values : INotifyPropertyChanged
        {
            private object _recordInfo;
            private bool _recordListIsEmpty;

            public event PropertyChangedEventHandler PropertyChanged;

            public object RecordInfo
            {
                get => _recordInfo;
                set
                {
                    _recordInfo = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RecordInfo)));
                }
            }

            public bool RecordListIsEmpty
            {
                get => _recordListIsEmpty;
                set
                {
                    _recordListIsEmpty = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RecordListIsEmpty)));
                }
            }

            public bool DirectoryIsEmpty { get; set; }

            // Stays true until the last record is read, unlike ShowLoadingHint.
            public bool DirectoryLoading { get; set; }

            public ObservableCollection<object> RecordInfoList { get; } = [];
        }
    }
}
