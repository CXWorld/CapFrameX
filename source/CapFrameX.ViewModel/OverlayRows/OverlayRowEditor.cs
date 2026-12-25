using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using Prism.Commands;
using Prism.Mvvm;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Windows.Threading;

namespace CapFrameX.ViewModel.OverlayRows
{
    /// <summary>
    /// The row overlay as the overlay page edits it: the rows with their empty lines, the selected row
    /// and value, the catalog of all values, undo and redo. It works on the entry list of
    /// <see cref="OverlayViewModel"/> and follows every change of it, so edits by an MCP client, a
    /// template or a profile switch show up here without anyone telling it.
    /// </summary>
    public sealed class OverlayRowEditor : BindableBase
    {
        private const string AnyProperty = "";

        // Everything the list, the catalog and the snapshots show. The entries report more than that,
        // such as the RTSS format, on every refresh of the overlay.
        private static readonly HashSet<string> WatchedProperties = new(StringComparer.Ordinal)
        {
            nameof(IOverlayEntry.ShowOnOverlay), nameof(IOverlayEntry.ShowOnOverlayIsEnabled), nameof(IOverlayEntry.ShowGraph),
            nameof(IOverlayEntry.ShowGraphIsEnabled), nameof(IOverlayEntry.GroupName), nameof(IOverlayEntry.GroupSeparators),
            nameof(IOverlayEntry.GroupColor), nameof(IOverlayEntry.GroupFontSize), nameof(IOverlayEntry.Color),
            nameof(IOverlayEntry.ValueFontSize), nameof(IOverlayEntry.UnitSuperscript), nameof(IOverlayEntry.ValueDisplayMode),
            nameof(IOverlayEntry.UpperLimitValue), nameof(IOverlayEntry.LowerLimitValue), nameof(IOverlayEntry.UpperLimitColor),
            nameof(IOverlayEntry.LowerLimitColor), "LocalizedDescription", AnyProperty
        };

        private readonly ObservableCollection<IOverlayEntry> _entries;
        private readonly Action<IReadOnlyList<IOverlayEntry>> _applyOrder;
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private readonly OverlayProfileHistory _history = new();
        private readonly OverlayValueCatalog _catalog = new();
        private readonly List<INotifyPropertyChanged> _watched = new();
        private Dictionary<IOverlayEntry, OverlayValueItem> _values = new();
        private OverlayRowItem _selectedRow;
        private OverlayValueItem _selectedValue;
        private int _selectedPane;
        private int _refreshPending;
        private bool _isEditing;
        private bool _isMoreOptionsOpen;

        /// <param name="entries">All entries of the profile in their order.</param>
        /// <param name="applyOrder">Gives the entries a new order, here and at the provider.</param>
        internal OverlayRowEditor(ObservableCollection<IOverlayEntry> entries, Action<IReadOnlyList<IOverlayEntry>> applyOrder)
        {
            _entries = entries;
            _applyOrder = applyOrder;
            _entries.CollectionChanged += (_, _) => ScheduleRefresh();
            DropHandler = new OverlayRowDropHandler(this);

            AddEmptyLineCommand = new DelegateCommand<OverlayRowItem>(row => ChangeEmptyLines(row, 1));
            RemoveEmptyLineCommand = new DelegateCommand<OverlayRowItem>(row => ChangeEmptyLines(row, -1));
            RemoveRowCommand = new DelegateCommand<OverlayRowItem>(row => Hide(row?.Row.Entries));
            RemoveValueCommand = new DelegateCommand<OverlayValueItem>(value => Hide(value == null ? null : new[] { value.Entry }));
            SelectValueCommand = new DelegateCommand<OverlayValueItem>(value => SelectEntry(value?.Entry, showSettings: true));
            ShowAddValuesCommand = new DelegateCommand(() => SelectedPane = 1);
            ToggleCatalogValueCommand = new DelegateCommand<OverlayCatalogItem>(ToggleCatalogValue);
            ToggleCatalogFamilyCommand = new DelegateCommand<OverlayCatalogItem>(ToggleCatalogFamily);
            ToggleCatalogExpandedCommand = new DelegateCommand<OverlayCatalogItem>(_catalog.ToggleExpanded);
            UndoCommand = new DelegateCommand(() => Restore(_history.Undo), () => _history.CanUndo);
            RedoCommand = new DelegateCommand(() => Restore(_history.Redo), () => _history.CanRedo);
        }

        /// <summary>Raised when another value is selected, or none.</summary>
        public event Action<IOverlayEntry> SelectedEntryChanged;

        /// <summary>Raised after the rows were read again, whatever changed them.</summary>
        public event Action Refreshed;

        /// <summary>Rows and empty lines, from top to bottom as in the overlay.</summary>
        public ObservableCollection<OverlayListItem> Items { get; } = new();

        public ObservableCollection<OverlayCatalogItem> CatalogItems => _catalog.Items;

        public OverlayRowDropHandler DropHandler { get; }

        public DelegateCommand<OverlayRowItem> AddEmptyLineCommand { get; }

        public DelegateCommand<OverlayRowItem> RemoveEmptyLineCommand { get; }

        public DelegateCommand<OverlayRowItem> RemoveRowCommand { get; }

        public DelegateCommand<OverlayValueItem> RemoveValueCommand { get; }

        public DelegateCommand<OverlayValueItem> SelectValueCommand { get; }

        public DelegateCommand ShowAddValuesCommand { get; }

        public DelegateCommand<OverlayCatalogItem> ToggleCatalogValueCommand { get; }

        public DelegateCommand<OverlayCatalogItem> ToggleCatalogFamilyCommand { get; }

        public DelegateCommand<OverlayCatalogItem> ToggleCatalogExpandedCommand { get; }

        public DelegateCommand UndoCommand { get; }

        public DelegateCommand RedoCommand { get; }

        /// <summary>"13 rows, 16 values".</summary>
        public string Summary => CxLang.Format("OverlayRows_Summary", Items.Count(item => item.IsRow), _values.Count);

        public bool HasRows => Items.Count > 0;

        /// <summary>0: the settings of the selected row, 1: the catalog.</summary>
        public int SelectedPane
        {
            get => _selectedPane;
            set
            {
                if (!SetProperty(ref _selectedPane, value))
                    return;
                RaisePropertyChanged(nameof(IsSettingsPane));
                RaisePropertyChanged(nameof(IsCatalogPane));
            }
        }

        public bool IsSettingsPane
        {
            get => SelectedPane == 0;
            set => SelectedPane = value ? 0 : 1;
        }

        public bool IsCatalogPane
        {
            get => SelectedPane == 1;
            set => SelectedPane = value ? 1 : 0;
        }

        public bool IsMoreOptionsOpen
        {
            get => _isMoreOptionsOpen;
            set => SetProperty(ref _isMoreOptionsOpen, value);
        }

        public string CatalogSearchText
        {
            get => _catalog.SearchText;
            set
            {
                _catalog.SearchText = value;
                RaisePropertyChanged();
            }
        }

        /// <summary>The selected row. Set by the list, so a click on a row also opens its settings.</summary>
        public OverlayListItem SelectedItem
        {
            get => _selectedRow;
            set
            {
                // The list reports "nothing selected" while its items are rearranged.
                if (value is OverlayRowItem row && row != _selectedRow)
                    SelectEntry(row.Row.Entries[0], showSettings: true);
            }
        }

        public OverlayRowItem SelectedRow => _selectedRow;

        public OverlayValueItem SelectedValue => _selectedValue;

        internal IReadOnlyList<OverlayRow> Rows => Items.OfType<OverlayRowItem>().Select(item => item.Row).ToList();

        /// <summary>Another profile was loaded: its edits start anew, the former ones cannot be undone in it.</summary>
        public void Reset()
        {
            Refresh();
            _history.Reset(OverlayProfileSnapshot.Take(_entries));
            RaiseHistoryChanged();
        }

        /// <summary>Reads the current values of the shown entries. They do not report their changes.</summary>
        public void RefreshValues()
        {
            foreach (var value in _values.Values)
                value.RefreshValue();
        }

        /// <summary>The names in the list and in the catalog, after a change of a language.</summary>
        public void RefreshTexts() => ScheduleRefresh();

        internal void MoveRow(OverlayRowItem row, OverlayRowPosition position)
            => Edit(entries => OverlayRowOperations.MoveRow(entries, row.Row, position), row.Row.Entries[0]);

        internal void AddToRow(IReadOnlyList<IOverlayEntry> values, OverlayRowItem target, int valueIndex)
            => Edit(entries => OverlayRowOperations.AddToRow(entries, values, target.Row, valueIndex), values[0]);

        internal void AddAsRow(IReadOnlyList<IOverlayEntry> values, OverlayRowPosition position)
            => Edit(entries => OverlayRowOperations.AddAsRow(entries, values, position), values[0]);

        internal void RenameRow(OverlayRowItem row, string name)
            => Edit(entries => OverlayRowOperations.RenameRow(entries, row.Row, name), _selectedValue?.Entry);

        internal void SetRowStyle(OverlayRowItem row, Func<IOverlayEntry, bool> differs, Action<IOverlayEntry> set)
            => Edit(entries =>
            {
                foreach (var entry in row.Row.Entries.Where(differs))
                    set(entry);
                return entries;
            }, _selectedValue?.Entry);

        internal void SetGraphMode(OverlayValueItem value, int mode)
        {
            // A combo box without a selection reports -1.
            if (mode < 0 || mode == value.GraphMode)
                return;
            Edit(entries =>
            {
                var entry = value.Entry;
                bool graph = mode != 0 && entry.ShowGraphIsEnabled;
                bool shown = mode != 2 || !graph;
                // The graph first: without both the entry would leave the overlay for a moment.
                if (graph && !entry.ShowGraph)
                    entry.ShowGraph = true;
                if (entry.ShowOnOverlay != shown)
                    entry.ShowOnOverlay = shown;
                if (!graph && entry.ShowGraph)
                    entry.ShowGraph = false;
                return entries;
            }, value.Entry);
        }

        /// <summary>The label belongs to the row: the colors reset for one value apply to all of them.</summary>
        internal void AlignRowStyle(IOverlayEntry source)
        {
            var row = Rows.FirstOrDefault(candidate => candidate.Entries.Contains(source));
            if (row == null)
                return;
            foreach (var entry in row.Entries.Where(entry => entry.GroupColor != source.GroupColor))
                entry.GroupColor = source.GroupColor;
        }

        /// <summary>Selects the value and its row; <paramref name="showSettings"/> also opens them on the right.</summary>
        internal void SelectEntry(IOverlayEntry entry, bool showSettings = false)
        {
            var row = entry == null ? null
                : Items.OfType<OverlayRowItem>().FirstOrDefault(item => item.Row.Entries.Contains(entry));
            var value = row == null ? null : _values[entry];
            if (showSettings && row != null)
                SelectedPane = 0;

            bool changed = _selectedValue != value;
            if (_selectedRow != row)
            {
                if (_selectedRow != null)
                    _selectedRow.IsSelected = false;
                _selectedRow = row;
                if (row != null)
                    row.IsSelected = true;
                RaisePropertyChanged(nameof(SelectedRow));
            }

            if (changed)
            {
                if (_selectedValue != null)
                    _selectedValue.IsSelected = false;
                _selectedValue = value;
                if (value != null)
                    value.IsSelected = true;
                RaisePropertyChanged(nameof(SelectedValue));
            }

            // Also without a change: the list drops its selection when it rebuilds an item.
            RaisePropertyChanged(nameof(SelectedItem));
            if (changed)
                SelectedEntryChanged?.Invoke(value?.Entry);
        }

        /// <summary>Makes a collection equal to a list with single moves, inserts and removals, which keep scroll position and focus.</summary>
        internal static void Synchronize<T>(ObservableCollection<T> collection, IReadOnlyList<T> target) where T : class
        {
            var keep = target.ToHashSet();
            for (int i = collection.Count - 1; i >= 0; i--)
            {
                if (!keep.Contains(collection[i]))
                    collection.RemoveAt(i);
            }

            for (int i = 0; i < target.Count; i++)
            {
                if (i < collection.Count && ReferenceEquals(collection[i], target[i]))
                    continue;
                int current = collection.IndexOf(target[i]);
                if (current >= 0)
                    collection.Move(current, i);
                else
                    collection.Insert(i, target[i]);
            }
        }

        private void ChangeEmptyLines(OverlayRowItem row, int change)
        {
            if (row == null || (change > 0 ? !row.CanAddEmptyLine : !row.CanRemoveEmptyLine))
                return;
            Edit(entries =>
            {
                OverlayRowOperations.SetEmptyLines(entries, row.Row, row.Row.EmptyLines + change);
                return entries;
            }, row == _selectedRow ? _selectedValue?.Entry : row.Row.Entries[0]);
        }

        private void Hide(IReadOnlyList<IOverlayEntry> values)
        {
            if (values == null || values.Count == 0)
                return;
            var selected = _selectedValue != null && !values.Contains(_selectedValue.Entry) ? _selectedValue.Entry : null;
            Edit(entries => OverlayRowOperations.HideEntries(entries, values), selected);
        }

        private void ToggleCatalogValue(OverlayCatalogItem item)
        {
            if (item == null || !item.IsValue || !item.CanToggle)
                return;
            var entry = item.Entries[0];
            if (OverlayRow.IsInOverlay(entry))
                Hide(item.Entries);
            else
                Edit(entries => OverlayRowOperations.ShowEntry(entries, entry), entry);
        }

        private void ToggleCatalogFamily(OverlayCatalogItem item)
        {
            if (item?.Family == null)
                return;
            if (item.IsFamilyInOverlay)
            {
                Hide(item.Entries);
                return;
            }

            var added = item.Entries.Where(entry => entry.ShowOnOverlayIsEnabled && !OverlayRow.IsInOverlay(entry)).ToList();
            if (added.Count == 0)
                return;
            Edit(entries => added.Aggregate(entries, (order, entry) => OverlayRowOperations.ShowEntry(order, entry)), added[0]);
        }

        private void Restore(Func<OverlayProfileSnapshot> step)
        {
            // An edit made in the same moment is a step of its own.
            Record();
            var snapshot = step();
            if (snapshot == null)
                return;
            Edit(entries => snapshot.Restore(entries), _selectedValue?.Entry, record: false);
            _history.Replace(OverlayProfileSnapshot.Take(_entries));
            RaiseHistoryChanged();
        }

        // Runs an edit as one step: the entries report every property on the way.
        private void Edit(Func<IReadOnlyList<IOverlayEntry>, IReadOnlyList<IOverlayEntry>> operation, IOverlayEntry select, bool record = true)
        {
            if (record)
                Record();
            _isEditing = true;
            try
            {
                var order = operation(_entries.ToList());
                if (!order.SequenceEqual(_entries))
                    _applyOrder(order);
            }
            finally
            {
                _isEditing = false;
            }

            Refresh(record);
            if (select != null)
                SelectEntry(select);
        }

        private void Record()
        {
            _history.Record(OverlayProfileSnapshot.Take(_entries), DateTime.UtcNow);
            RaiseHistoryChanged();
        }

        private void RaiseHistoryChanged()
        {
            UndoCommand.RaiseCanExecuteChanged();
            RedoCommand.RaiseCanExecuteChanged();
        }

        // Entries report from every thread: MCP edits them from its own, the hardware monitoring adds
        // sensors. Many reports at once lead to one refresh.
        private void ScheduleRefresh()
        {
            if (_isEditing || Interlocked.Exchange(ref _refreshPending, 1) == 1)
                return;
            _dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                if (_refreshPending == 1)
                    Refresh();
            }));
        }

        private void Refresh(bool record = true)
        {
            Interlocked.Exchange(ref _refreshPending, 0);
            WatchEntries();

            var formerValues = _values;
            var formerRows = Items.OfType<OverlayRowItem>().ToList();
            var rows = OverlayRow.GetRows(_entries);
            _values = rows.SelectMany(row => row.Entries).ToDictionary(entry => entry,
                entry => formerValues.TryGetValue(entry, out var value) ? value : new OverlayValueItem(this, entry));
            foreach (var value in _values.Values)
                value.Refresh();

            var placeholders = new Queue<OverlayListItem>(Items.Where(item => !item.IsRow));
            var items = new List<OverlayListItem>();
            foreach (var row in rows)
            {
                var item = formerRows.FirstOrDefault(candidate => candidate.Row.Entries.Contains(row.Entries[0]))
                    ?? formerRows.FirstOrDefault(candidate => candidate.Row.Entries.Any(row.Entries.Contains))
                    ?? new OverlayRowItem(this);
                formerRows.Remove(item);
                item.Update(row, row == rows[0], row.Entries.Select(entry => _values[entry]).ToList());
                items.AddRange(Enumerable.Range(0, row.EmptyLines)
                    .Select(_ => placeholders.Count > 0 ? placeholders.Dequeue() : new OverlayEmptyLineItem()));
                items.Add(item);
            }

            int selectedIndex = _selectedRow == null ? -1 : Items.IndexOf(_selectedRow);
            Synchronize(Items, items);
            _catalog.SetEntries(_entries);
            RaisePropertyChanged(nameof(Summary));
            RaisePropertyChanged(nameof(HasRows));

            // A removed row hands the selection to the one that took its place.
            var selected = _selectedValue != null && _values.ContainsKey(_selectedValue.Entry) ? _selectedValue.Entry
                : _selectedRow != null && Items.Contains(_selectedRow) ? _selectedRow.Row.Entries[0]
                : selectedIndex < 0 ? null
                : (Items.Skip(selectedIndex).OfType<OverlayRowItem>().FirstOrDefault()
                    ?? Items.OfType<OverlayRowItem>().LastOrDefault())?.Row.Entries[0];
            SelectEntry(selected);
            if (record)
                Record();
            Refreshed?.Invoke();
        }

        private void WatchEntries()
        {
            var current = _entries.OfType<INotifyPropertyChanged>().ToList();
            if (current.Count == _watched.Count && !current.Except(_watched).Any())
                return;
            foreach (var entry in _watched)
                entry.PropertyChanged -= OnEntryChanged;
            _watched.Clear();
            _watched.AddRange(current);
            foreach (var entry in _watched)
                entry.PropertyChanged += OnEntryChanged;
        }

        private void OnEntryChanged(object sender, PropertyChangedEventArgs e)
        {
            if (WatchedProperties.Contains(e.PropertyName ?? AnyProperty))
                ScheduleRefresh();
        }
    }
}
