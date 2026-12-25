using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace CapFrameX.View.Controls
{
    public class MultiSelectionDataGrid : DataGrid
    {
        private readonly List<object> _orderedSelection = new List<object>();

        public MultiSelectionDataGrid()
        {
            SelectionChanged += CustomDataGrid_SelectionChanged;
        }

        /// <summary>Whether an item's row is hidden, as in a collapsed group.</summary>
        public Predicate<object> IsItemHidden { get; set; }

        /// <summary>Shows the row of a hidden item.</summary>
        public Action<object> RevealItem { get; set; }

        /// <summary>
        /// Deselects the hidden items, so no command reaches a record the user does not see.
        /// </summary>
        public void DeselectHiddenItems() => Deselect(HiddenItemsOf(SelectedItems));

        /// <summary>
        /// Shows a single selected item that became hidden and deselects several.
        /// </summary>
        public void KeepSelectionVisible()
        {
            var hidden = HiddenItemsOf(SelectedItems);
            if (hidden.Count == 1 && SelectedItems.Count == 1)
                RevealItem?.Invoke(hidden[0]);
            else
                Deselect(hidden);
        }

        protected override void OnItemsChanged(NotifyCollectionChangedEventArgs e)
        {
            base.OnItemsChanged(e);
            KeepSelectionVisibleOnceSettled();
        }

        protected override void OnSelectionChanged(SelectionChangedEventArgs e)
        {
            base.OnSelectionChanged(e);
            KeepSelectionVisibleOnceSettled();
        }

        // Select all, a range over a collapsed group and a changed list reach hidden items. The
        // selection is corrected after the grid has finished its own update, which would otherwise
        // leave the cells of these items selected, and before the next input.
        private void KeepSelectionVisibleOnceSettled()
        {
            if (HiddenItemsOf(SelectedItems).Count > 0)
                Dispatcher.BeginInvoke(DispatcherPriority.DataBind, KeepSelectionVisible);
        }

        private List<object> HiddenItemsOf(IList items)
            => IsItemHidden == null ? new List<object>() : items.Cast<object>().Where(item => IsItemHidden(item)).ToList();

        private void Deselect(List<object> items)
        {
            // One by one: a batch leaves the cells of rows outside the viewport selected. The
            // selected item goes last, so it changes only once.
            foreach (var item in items.OrderBy(item => item == SelectedItem).ToList())
                SelectedItems.Remove(item);
        }

        void CustomDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Remove deselected items from our ordered list
            foreach (var item in e.RemovedItems)
            {
                _orderedSelection.Remove(item);
            }

            // Append newly selected items to maintain selection order
            foreach (var item in e.AddedItems)
            {
                if (!_orderedSelection.Contains(item))
                {
                    _orderedSelection.Add(item);
                }
            }

            // Expose the ordered list
            SelectedItemsList = new List<object>(_orderedSelection);
        }

        public IList SelectedItemsList
        {
            get { return (IList)GetValue(SelectedItemsListProperty); }
            set { SetValue(SelectedItemsListProperty, value); }
        }

        public static readonly DependencyProperty SelectedItemsListProperty =
            DependencyProperty.Register("SelectedItemsList", typeof(IList), typeof(MultiSelectionDataGrid), new PropertyMetadata(null));

    }
}