using CapFrameX.ViewModel;
using CapFrameX.ViewModel.OverlayRows;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace CapFrameX.View.Controls
{
    /// <summary>The page of the row overlay: its rows, and the selected row or the catalog of all values.</summary>
    public partial class OverlayRowEditorControl : UserControl
    {
        // The entries do not report new readings; the overlay reads them on its own refresh, too.
        private readonly DispatcherTimer _valueTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };

        public OverlayRowEditorControl()
        {
            InitializeComponent();
            _valueTimer.Tick += (_, _) => Editor?.RefreshValues();
            IsVisibleChanged += (_, _) => UpdateValueTimer();
            Unloaded += (_, _) => _valueTimer.Stop();
            Loaded += (_, _) => UpdateValueTimer();
        }

        private OverlayRowEditor Editor => (DataContext as OverlayViewModel)?.RowEditor;

        private void UpdateValueTimer()
        {
            if (IsVisible)
                _valueTimer.Start();
            else
                _valueTimer.Stop();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            // A text field undoes its own typing first.
            if (Editor is OverlayRowEditor editor && Keyboard.Modifiers == ModifierKeys.Control && Keyboard.FocusedElement is not TextBox)
            {
                var command = e.Key == Key.Z ? editor.UndoCommand : e.Key == Key.Y ? editor.RedoCommand : null;
                if (command?.CanExecute() == true)
                {
                    command.Execute();
                    e.Handled = true;
                }
            }

            base.OnPreviewKeyDown(e);
        }

        // Adding a value or an edit from outside may select a row that is out of sight.
        private void OnRowSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (RowList.SelectedItem is object item)
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => RowList.ScrollIntoView(item)));
        }

        // The mouse button went down on the row, which selected its first value; coming up on a value
        // without a drag in between selects that one.
        private void OnValueMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: OverlayValueItem value })
                Editor?.SelectValueCommand.Execute(value);
        }

        // A click on the row that is selected already changes no selection, but means its settings, too.
        private void OnRowMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is FrameworkElement { DataContext: OverlayRowItem { IsSelected: true } } && !IsInButton(e.OriginalSource))
                Editor.SelectedPane = 0;
        }

        private void OnCatalogMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: OverlayCatalogItem { IsValue: false } item } && !IsInButton(e.OriginalSource))
                Editor?.ToggleCatalogExpandedCommand.Execute(item);
        }

        private static bool IsInButton(object source)
        {
            for (var element = source as DependencyObject; element != null; element = System.Windows.Media.VisualTreeHelper.GetParent(element))
            {
                if (element is Button)
                    return true;
                if (element is ListBoxItem)
                    return false;
            }

            return false;
        }

        private void OnAddValueClick(object sender, RoutedEventArgs e)
            => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => CatalogSearch.Focus()));

        private void OnCopyStyleClick(object sender, RoutedEventArgs e) => CopyStylePopup.IsOpen = true;

        private void OnCopyStyleTargetClick(object sender, RoutedEventArgs e) => CopyStylePopup.IsOpen = false;

        // The fields write on losing the focus.
        private void OnFieldPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                RowList.Focus();
        }

        private void OnNumberPreviewTextInput(object sender, TextCompositionEventArgs e)
            => e.Handled = e.Text.Any(character => !char.IsAsciiDigit(character) && character != '.' && character != '-');
    }
}
