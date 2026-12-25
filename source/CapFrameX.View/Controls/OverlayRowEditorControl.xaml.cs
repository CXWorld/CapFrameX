using CapFrameX.ViewModel;
using CapFrameX.ViewModel.OverlayRows;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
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
            DataContextChanged += OnDataContextChanged;
            AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(OnFieldTextChanged));
            AddHandler(LostFocusEvent, new RoutedEventHandler(OnFieldLostFocus));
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

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.OldValue is OverlayViewModel former)
                former.RowEditor.RevealRequested -= OnRevealRequested;
            if (e.NewValue is OverlayViewModel model)
                model.RowEditor.RevealRequested += OnRevealRequested;
        }

        // Adding a value or an undo may select a row that is out of sight.
        private void OnRevealRequested(OverlayListItem item)
            => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => RowList.ScrollIntoView(item)));

        // The focus first: a name being edited belongs to the row selected so far.
        private void OnRowMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            RowList.Focus();
            if (sender is FrameworkElement { DataContext: OverlayRowItem row })
                Editor?.Press(row, Keyboard.Modifiers.HasFlag(ModifierKeys.Control), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            e.Handled = true;
        }

        private void OnRowMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            var value = (e.OriginalSource as FrameworkElement)?.DataContext as OverlayValueItem;
            Editor?.Release(Keyboard.Modifiers == ModifierKeys.None ? value : null);
            e.Handled = true;
        }

        private void OnEmptyLineMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            RowList.Focus();
            Editor?.ClearSelection();
            e.Handled = true;
        }

        // The button goes away with its line, and Ctrl+Z needs the focus on the page.
        private void OnRemoveEmptyLineClick(object sender, RoutedEventArgs e) => RowList.Focus();

        private void OnBlockMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            RowList.Focus();
            if (sender is FrameworkElement { DataContext: OverlayRowItem row })
                Editor?.PressBlock(row);
            e.Handled = true;
        }

        private void OnBlockMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            Editor?.Release();
            e.Handled = true;
        }

        private void OnRowListMouseMove(object sender, MouseEventArgs e)
        {
            var container = e.OriginalSource is DependencyObject source ? ItemsControl.ContainerFromElement(RowList, source) as FrameworkElement : null;
            Editor?.HoverBlock(container?.DataContext as OverlayRowItem);
        }

        private void OnRowListMouseLeave(object sender, MouseEventArgs e) => Editor?.HoverBlock(null);

        private void OnRowListPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Editor is not OverlayRowEditor editor || e.OriginalSource is TextBox)
                return;

            bool shift = Keyboard.Modifiers == ModifierKeys.Shift;
            e.Handled = true;
            switch (e.Key)
            {
                case Key.Delete when Keyboard.Modifiers == ModifierKeys.None:
                    editor.RemoveSelection();
                    break;
                case Key.Up when shift || Keyboard.Modifiers == ModifierKeys.None:
                    editor.SelectNeighbour(-1, shift);
                    break;
                case Key.Down when shift || Keyboard.Modifiers == ModifierKeys.None:
                    editor.SelectNeighbour(1, shift);
                    break;
                case Key.A when Keyboard.Modifiers == ModifierKeys.Control:
                    editor.SelectAll();
                    break;
                default:
                    e.Handled = false;
                    break;
            }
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

        // A screen reader does not notice a text that appears; the event of a live region makes it read it.
        private void OnNothingFoundVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is true)
                UIElementAutomationPeer.CreatePeerForElement((UIElement)sender)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        private void OnCopyStyleClick(object sender, RoutedEventArgs e) => CopyStylePopup.IsOpen = true;

        private void OnCopyStyleTargetClick(object sender, RoutedEventArgs e) => CopyStylePopup.IsOpen = false;

        // The fields write on losing the focus.
        private void OnFieldPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                RowList.Focus();
        }

        // "Save" has to be usable while such a field has the focus: the click on it writes the field first.
        private void OnFieldTextChanged(object sender, TextChangedEventArgs e)
        {
            if (DataContext is OverlayViewModel model && e.OriginalSource is TextBox { IsKeyboardFocused: true } field
                && field.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.UpdateSourceTrigger == UpdateSourceTrigger.LostFocus)
                model.IsEditingField = true;
        }

        private void OnFieldLostFocus(object sender, RoutedEventArgs e)
        {
            if (DataContext is OverlayViewModel model)
                model.IsEditingField = false;
        }

        private void OnNumberPreviewTextInput(object sender, TextCompositionEventArgs e)
            => e.Handled = e.Text.Any(character => !char.IsAsciiDigit(character) && character is not ('.' or ',' or '-'));
    }
}
