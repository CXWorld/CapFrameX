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

            public bool DirectoryIsEmpty { get; set; }

            // Stays true until the last record is read, unlike ShowLoadingHint.
            public bool DirectoryLoading { get; set; }

            public ObservableCollection<object> RecordInfoList { get; } = [];
        }
    }
}
