using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using Prism.Commands;
using Prism.Mvvm;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows.Threading;

namespace CapFrameX.ViewModel.OverlayRows
{
    /// <summary>
    /// The row overlay as the overlay page edits it: the rows with their empty lines, the selected rows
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

        private static readonly string[] SelectionProperties =
        {
            nameof(SelectedRows), nameof(SelectedRow), nameof(SelectedValue), nameof(HasSelection), nameof(IsMultiSelection),
            nameof(SelectionText), nameof(SelectionNameColor), nameof(SelectionValueColor), nameof(SelectionNameSize),
            nameof(SelectionValueSize), nameof(SelectionSmallUnit), nameof(IsNameColorMixed), nameof(IsValueColorMixed)
        };

        private readonly ObservableCollection<IOverlayEntry> _entries;
        private readonly Action<IReadOnlyList<IOverlayEntry>> _applyOrder;
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private readonly OverlayProfileHistory _history = new();
        private readonly OverlayValueCatalog _catalog = new();
        private readonly OverlayRowSelection _selection;
        private readonly List<INotifyPropertyChanged> _watched = new();
        private readonly Func<IReadOnlyList<IOverlayEntry>> _getDrawnEntries;
        private Dictionary<IOverlayEntry, OverlayValueItem> _values = new();
        private readonly Dictionary<IOverlayEntry, IOverlayEntry> _drawn = new();
        private OverlayRowItem _selectedRow;
        private OverlayValueItem _selectedValue;
        private OverlayRowItem _pressedBlock;
        private int _selectedPane;
        private int _refreshPending;
        private bool _isEditing;
        private bool _isMoreOptionsOpen;
        private bool _isValuePicked;

        /// <param name="entries">All entries of the profile in their order.</param>
        /// <param name="applyOrder">Gives the entries a new order, here and at the provider.</param>
        /// <param name="getDrawnEntries">
        /// The entries as the overlay got them last. The CapFrameX renderers draw copies: only those hold the
        /// frame rate and times and the name that takes the place of &lt;APP&gt;.
        /// </param>
        internal OverlayRowEditor(ObservableCollection<IOverlayEntry> entries, Action<IReadOnlyList<IOverlayEntry>> applyOrder,
            Func<IReadOnlyList<IOverlayEntry>> getDrawnEntries = null)
        {
            _entries = entries;
            _applyOrder = applyOrder;
            _getDrawnEntries = getDrawnEntries;
            _entries.CollectionChanged += (_, _) => ScheduleRefresh();
            _selection = new OverlayRowSelection(() => Items.OfType<OverlayRowItem>().ToList());
            DropHandler = new OverlayRowDropHandler(this);
            DragHandler = new OverlayRowDragHandler(this);

            AddEmptyLineCommand = new DelegateCommand<OverlayRowItem>(row => ChangeEmptyLines(row, 1));
            RemoveEmptyLineCommand = new DelegateCommand<OverlayRowItem>(row => ChangeEmptyLines(row, -1));
            RemoveThisEmptyLineCommand = new DelegateCommand<OverlayEmptyLineItem>(RemoveEmptyLine);
            RemoveRowCommand = new DelegateCommand<OverlayRowItem>(row => HideRows(row));
            RemoveSelectedRowsCommand = new DelegateCommand(() => HideRows(SelectedRows.FirstOrDefault()));
            MoveUpCommand = new DelegateCommand(() => MoveSelection(-1), () => CanMoveSelection(-1));
            MoveDownCommand = new DelegateCommand(() => MoveSelection(1), () => CanMoveSelection(1));
            JoinRowAboveCommand = new DelegateCommand(JoinRowAbove, () => GetRowToJoin() != null);
            RemoveValueCommand = new DelegateCommand<OverlayValueItem>(RemoveValue);
            SelectValueCommand = new DelegateCommand<OverlayValueItem>(value => SelectEntry(value?.Entry, pick: true, showSettings: true));
            ShowAddValuesCommand = new DelegateCommand(() => SelectedPane = 1);
            ToggleCatalogValueCommand = new DelegateCommand<OverlayCatalogItem>(ToggleCatalogValue);
            ToggleCatalogFamilyCommand = new DelegateCommand<OverlayCatalogItem>(ToggleCatalogFamily);
            ToggleCatalogExpandedCommand = new DelegateCommand<OverlayCatalogItem>(_catalog.ToggleExpanded);
            UndoCommand = new DelegateCommand(() => Restore(_history.Undo), () => _history.CanUndo);
            RedoCommand = new DelegateCommand(() => Restore(_history.Redo), () => _history.CanRedo);
        }

        /// <summary>Raised when another value is selected, or none.</summary>
        public event Action<IOverlayEntry> SelectedEntryChanged;

        /// <summary>Raised when the page itself selected a row, which may be out of sight.</summary>
        public event Action<OverlayListItem> RevealRequested;

        /// <summary>Raised after the rows were read again, whatever changed them.</summary>
        public event Action Refreshed;

        /// <summary>Raised after undo or redo.</summary>
        public event Action Restored;

        /// <summary>Rows and empty lines, from top to bottom as in the overlay.</summary>
        public ObservableCollection<OverlayListItem> Items { get; } = new();

        public ObservableCollection<OverlayCatalogItem> CatalogItems => _catalog.Items;

        public OverlayRowDropHandler DropHandler { get; }

        public OverlayRowDragHandler DragHandler { get; }

        public DelegateCommand<OverlayRowItem> AddEmptyLineCommand { get; }

        public DelegateCommand<OverlayRowItem> RemoveEmptyLineCommand { get; }

        /// <summary>Removes the empty line itself, where <see cref="RemoveEmptyLineCommand"/> goes by the row below.</summary>
        public DelegateCommand<OverlayEmptyLineItem> RemoveThisEmptyLineCommand { get; }

        /// <summary>Removes a row. One of several selected rows stands for all of them.</summary>
        public DelegateCommand<OverlayRowItem> RemoveRowCommand { get; }

        public DelegateCommand RemoveSelectedRowsCommand { get; }

        /// <summary>Moves the selected rows past the line above, be it a row or an empty line.</summary>
        public DelegateCommand MoveUpCommand { get; }

        public DelegateCommand MoveDownCommand { get; }

        /// <summary>Appends the values of the selected row to the row above, also across empty lines.</summary>
        public DelegateCommand JoinRowAboveCommand { get; }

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
                RaisePropertyChanged(nameof(IsCatalogSearchEmpty));
            }
        }

        /// <summary>The search finds nothing, which the page says instead of showing an empty list.</summary>
        public bool IsCatalogSearchEmpty => _catalog.IsSearchEmpty;

        /// <summary>The selected rows from top to bottom.</summary>
        public IReadOnlyList<OverlayRowItem> SelectedRows => _selection.Rows;

        /// <summary>The selected row, or null while none or several are selected.</summary>
        public OverlayRowItem SelectedRow => _selectedRow;

        public OverlayValueItem SelectedValue => _selectedValue;

        public bool HasSelection => SelectedRows.Count > 0;

        public bool IsMultiSelection => SelectedRows.Count > 1;

        /// <summary>"3 rows selected".</summary>
        public string SelectionText => CxLang.Format("OverlayRows_RowsSelected", SelectedRows.Count);

        // What several selected rows have in common. Null or empty stands for different settings; an edit
        // sets only the property that was touched, for all of them.

        public string SelectionNameColor
        {
            get => GetCommon(entry => entry.GroupColor);
            set => SetForSelection(value, entry => entry.GroupColor, (entry, color) => entry.GroupColor = color);
        }

        public string SelectionValueColor
        {
            get => GetCommon(entry => entry.Color);
            set => SetForSelection(value, entry => entry.Color, (entry, color) => entry.Color = color);
        }

        public string SelectionNameSize
        {
            get => GetCommon(entry => entry.GroupFontSize.ToString(CultureInfo.InvariantCulture));
            set => SetSizeForSelection(value, entry => entry.GroupFontSize, (entry, size) => entry.GroupFontSize = size);
        }

        public string SelectionValueSize
        {
            get => GetCommon(entry => entry.ValueFontSize.ToString(CultureInfo.InvariantCulture));
            set => SetSizeForSelection(value, entry => entry.ValueFontSize, (entry, size) => entry.ValueFontSize = size);
        }

        /// <summary>Null while the rows differ. A click on the check box then checks all.</summary>
        public bool? SelectionSmallUnit
        {
            get => GetCommon(entry => entry.UnitSuperscript ? "1" : "0") is string common ? common == "1" : null;
            set => SetForSelection(SelectionSmallUnit == null || value == true, entry => entry.UnitSuperscript,
                (entry, small) => entry.UnitSuperscript = small);
        }

        public bool IsNameColorMixed => IsMultiSelection && SelectionNameColor == null;

        public bool IsValueColorMixed => IsMultiSelection && SelectionValueColor == null;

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
            ReadDrawnEntries();
            foreach (var value in _values.Values)
                value.RefreshValue();
            foreach (var row in Items.OfType<OverlayRowItem>())
                row.RefreshLabel();
        }

        /// <summary>The entry as the overlay draws it, or the one of the profile if it is not drawn.</summary>
        internal IOverlayEntry GetDrawn(IOverlayEntry entry) => _drawn.GetValueOrDefault(entry, entry);

        private void ReadDrawnEntries()
        {
            _drawn.Clear();
            // A profile file can hold the same identifier twice. The drawn entries have the order of the
            // profile, so the first one belongs to the first, the second one to the second.
            var drawn = (_getDrawnEntries?.Invoke() ?? []).Where(entry => entry?.Identifier != null)
                .ToLookup(entry => entry.Identifier, StringComparer.Ordinal);
            foreach (var entries in _entries.GroupBy(entry => entry.Identifier, StringComparer.Ordinal))
            {
                foreach (var (entry, copy) in entries.Zip(drawn[entries.Key]))
                    _drawn[entry] = copy;
            }
        }

        /// <summary>The names in the list and in the catalog, after a change of a language.</summary>
        public void RefreshTexts() => ScheduleRefresh();

        internal void MoveRows(IReadOnlyList<OverlayRowItem> rows, int listIndex)
            => Edit(entries => OverlayRowOperations.MoveRows(entries, rows.Select(row => row.Row), listIndex));

        private bool CanMoveSelection(int direction) => HasSelection
            && (direction < 0 ? Items[0] != SelectedRows[0] : Items[^1] != SelectedRows[^1]);

        private void MoveSelection(int direction)
        {
            var rows = SelectedRows;
            MoveRows(rows, direction < 0 ? Items.IndexOf(rows[0]) - 1 : Items.IndexOf(rows[^1]) + 2);
            RevealRequested?.Invoke(direction < 0 ? rows[0] : rows[^1]);
        }

        private OverlayRowItem GetRowToJoin()
        {
            var above = _selectedRow == null ? null : Items.OfType<OverlayRowItem>().TakeWhile(row => row != _selectedRow).LastOrDefault();
            return above != null && OverlayRowOperations.CanAddToRow(_selectedRow.Row.Entries, above.Row) ? above : null;
        }

        private void JoinRowAbove()
        {
            var above = GetRowToJoin();
            AddToRow(_selectedRow.Row.Entries, above, above.Values.Count);
        }

        internal void MoveBlock(OverlayRowItem member, int listIndex)
            => Edit(entries => OverlayRowOperations.MoveBlock(entries, member.Row, listIndex));

        internal void AddToRow(IReadOnlyList<IOverlayEntry> values, OverlayRowItem target, int valueIndex)
            => Edit(entries => OverlayRowOperations.AddToRow(entries, values, target.Row, valueIndex), values[0], pick: values.Count == 1);

        internal void AddAsRow(IReadOnlyList<IOverlayEntry> values, int listIndex)
            => Edit(entries => OverlayRowOperations.AddAsRow(entries, values, listIndex), values[0]);

        internal void RenameRow(OverlayRowItem row, string name)
            => Edit(entries => OverlayRowOperations.RenameRow(entries, row.Row, name), _selectedValue?.Entry);

        internal void SetRowStyle(OverlayRowItem row, Func<IOverlayEntry, bool> differs, Action<IOverlayEntry> set)
            => Edit(entries =>
            {
                foreach (var entry in row.Row.Entries.Where(differs))
                    set(entry);
                return entries;
            });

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

        /// <summary>The mouse button goes down on a row, or on one of its values.</summary>
        public void Press(OverlayRowItem row, bool control = false, bool shift = false)
        {
            _pressedBlock = null;
            _selection.Press(row, control, shift);
            ApplySelection();
            SelectedPane = 0;
        }

        /// <summary>The button comes up again without a drag in between, on a value or beside them.</summary>
        public void Release(OverlayValueItem value = null)
        {
            _pressedBlock = null;
            _selection.Release();
            bool pick = value != null && _selectedRow != null && _selectedRow.Values.Contains(value);
            _isValuePicked = false;
            ApplySelection(pick ? value.Entry : null, pick);
        }

        /// <summary>The mouse button goes down on the handle of a block: its rows are selected and dragged as one.</summary>
        public void PressBlock(OverlayRowItem member)
        {
            _selection.Select(GetBlock(member));
            ApplySelection();
            SelectedPane = 0;
            _pressedBlock = member;
        }

        /// <summary>Shows the handle of the block below the mouse.</summary>
        public void HoverBlock(OverlayRowItem member)
        {
            var block = member == null ? new List<OverlayRowItem>() : GetBlock(member);
            foreach (var row in Items.OfType<OverlayRowItem>())
                row.IsBlockHot = block.Contains(row);
        }

        /// <summary>Selects with the keyboard: the row above or below, or up to there.</summary>
        public void SelectNeighbour(int direction, bool extend)
        {
            var row = _selection.Step(direction, extend);
            _isValuePicked = false;
            ApplySelection();
            if (row != null)
                RevealRequested?.Invoke(row);
        }

        /// <summary>Removes the picked value, or the selected rows when none is.</summary>
        public void RemoveSelection()
        {
            if (_isValuePicked)
                RemoveValue(_selectedValue);
            else
                RemoveSelectedRowsCommand.Execute();
        }

        /// <summary>An empty line was clicked: Delete must not go on with the row selected before.</summary>
        public void ClearSelection()
        {
            _selection.Select(Array.Empty<OverlayRowItem>());
            ApplySelection();
        }

        public void SelectAll()
        {
            _selection.Select(Items.OfType<OverlayRowItem>());
            _isValuePicked = false;
            ApplySelection();
        }

        /// <summary>What a drag that begins on an item of the list or the catalog moves, or null.</summary>
        internal OverlayRowDrag BeginDrag(object item)
        {
            _selection.CancelRelease();
            var drag = item switch
            {
                OverlayRowItem when _pressedBlock != null => OverlayRowDrag.ForBlock(GetBlock(_pressedBlock)),
                OverlayRowItem { IsSelected: true } => OverlayRowDrag.ForRows(SelectedRows),
                OverlayRowItem row => OverlayRowDrag.ForRows(new[] { row }),
                OverlayValueItem value => OverlayRowDrag.ForValue(value.Entry, value.Label),
                OverlayCatalogItem { IsValue: true, CanToggle: true } value => OverlayRowDrag.ForValue(value.Entries[0], value.Label),
                _ => null
            };
            foreach (var row in drag?.Rows ?? Array.Empty<OverlayRowItem>())
                row.IsDragged = true;
            return drag;
        }

        /// <summary>The drag is over: dropped, or cancelled with Esc.</summary>
        internal void EndDrag()
        {
            _pressedBlock = null;
            DropHandler.ClearMarks();
            foreach (var row in Items.OfType<OverlayRowItem>())
                row.IsDragged = false;
        }

        /// <summary>Selects the value and its row alone; <paramref name="showSettings"/> also opens them on the right.</summary>
        internal void SelectEntry(IOverlayEntry entry, bool pick, bool showSettings = false)
        {
            var row = Items.OfType<OverlayRowItem>().FirstOrDefault(item => item.Row.Entries.Contains(entry));
            if (row == null)
                return;
            if (showSettings)
                SelectedPane = 0;
            _selection.Select(new[] { row });
            ApplySelection(entry, pick);
            RevealRequested?.Invoke(row);
        }

        // Shows the selection on the rows and on the right. Without a value the one selected before
        // stays, or the first of the row is taken. That one is not picked: nobody pointed at it.
        private void ApplySelection(IOverlayEntry entry = null, bool pick = false)
        {
            var selected = _selection.Rows;
            foreach (var item in Items.OfType<OverlayRowItem>())
            {
                item.IsSelected = _selection.Contains(item);
                item.IsOnlySelected = item.IsSelected && selected.Count == 1;
            }

            var row = selected.Count == 1 ? selected[0] : null;
            var value = row == null ? null
                : row.Values.FirstOrDefault(candidate => candidate.Entry == (entry ?? _selectedValue?.Entry)) ?? row.Values[0];
            bool changed = _selectedValue != value;
            if (changed && _selectedValue != null)
                _selectedValue.IsSelected = _selectedValue.IsPicked = false;
            _isValuePicked = value != null && (pick || (_isValuePicked && !changed));
            if (value != null)
            {
                value.IsSelected = true;
                value.IsPicked = _isValuePicked;
            }

            _selectedRow = row;
            _selectedValue = value;
            foreach (string property in SelectionProperties)
                RaisePropertyChanged(property);
            MoveUpCommand.RaiseCanExecuteChanged();
            MoveDownCommand.RaiseCanExecuteChanged();
            JoinRowAboveCommand.RaiseCanExecuteChanged();
            if (changed)
                SelectedEntryChanged?.Invoke(value?.Entry);
        }

        private List<OverlayRowItem> GetBlock(OverlayRowItem member)
        {
            var rows = Items.OfType<OverlayRowItem>().ToList();
            return OverlayRow.GetBlocks(rows.Select(row => row.Row)).Select(block => rows.Where(row => block.Contains(row.Row)).ToList())
                .FirstOrDefault(block => block.Contains(member)) ?? new List<OverlayRowItem>();
        }

        private IEnumerable<IOverlayEntry> GetStyledEntries()
            => SelectedRows.Where(row => !row.Row.IsRunHistory).SelectMany(row => row.Row.Entries);

        private string GetCommon(Func<IOverlayEntry, string> read)
        {
            var values = GetStyledEntries().Select(read).Distinct().Take(2).ToList();
            return values.Count == 1 ? values[0] : null;
        }

        private void SetForSelection<T>(T value, Func<IOverlayEntry, T> read, Action<IOverlayEntry, T> write)
            => Edit(entries =>
            {
                foreach (var entry in GetStyledEntries().Where(entry => !Equals(read(entry), value)))
                    write(entry, value);
                return entries;
            });

        // An empty field means "different" and changes nothing.
        private void SetSizeForSelection(string value, Func<IOverlayEntry, int> read, Action<IOverlayEntry, int> write)
        {
            if (int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int size))
                SetForSelection(size, read, write);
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
            SetEmptyLines(row, row.Row.EmptyLines + change, IsMultiSelection || row.IsSelected ? null : row.Row.Entries[0]);
        }

        private void RemoveEmptyLine(OverlayEmptyLineItem line)
        {
            int index = Items.IndexOf(line);
            if (index < 0)
                return;
            ClearSelection();
            var row = Items.Skip(index).OfType<OverlayRowItem>().First();
            SetEmptyLines(row, row.Row.EmptyLines - 1);
        }

        private void SetEmptyLines(OverlayRowItem row, int count, IOverlayEntry select = null)
            => Edit(entries =>
            {
                OverlayRowOperations.SetEmptyLines(entries, row.Row, count);
                return entries;
            }, select);

        private void HideRows(OverlayRowItem row)
        {
            if (row != null)
                Hide((row.IsSelected ? SelectedRows : new[] { row }).SelectMany(item => item.Row.Entries).ToList());
        }

        // The next value takes the place of the selected one, so that Delete can go on with it.
        private void RemoveValue(OverlayValueItem value)
        {
            if (value == null)
                return;
            OverlayValueItem neighbour = null;
            if (value == _selectedValue)
            {
                int index = _selectedRow.Values.IndexOf(value);
                neighbour = _selectedRow.Values.ElementAtOrDefault(index + 1) ?? _selectedRow.Values.ElementAtOrDefault(index - 1);
            }

            Edit(entries => OverlayRowOperations.HideEntries(entries, new[] { value.Entry }), neighbour?.Entry, pick: _isValuePicked);
        }

        private void Hide(IReadOnlyList<IOverlayEntry> values)
        {
            if (values != null && values.Count > 0)
                Edit(entries => OverlayRowOperations.HideEntries(entries, values));
        }

        private void ToggleCatalogValue(OverlayCatalogItem item)
        {
            if (item == null || !item.IsValue || !item.CanToggle)
                return;
            var entry = item.Entries[0];
            if (OverlayRow.IsInOverlay(entry))
                Hide(item.Entries);
            else
                Edit(entries => OverlayRowOperations.ShowEntry(entries, entry), entry, pick: true);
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
            Restored?.Invoke();
        }

        // Runs an edit as one step: the entries report every property on the way. The selection stays,
        // unless an entry to select is given. That one is picked only by an edit of a single value.
        private void Edit(Func<IReadOnlyList<IOverlayEntry>, IReadOnlyList<IOverlayEntry>> operation, IOverlayEntry select = null,
            bool record = true, bool pick = false)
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
                SelectEntry(select, pick);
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
            ReadDrawnEntries();

            var formerValues = _values;
            var formerRows = Items.OfType<OverlayRowItem>().ToList();
            var rows = OverlayRow.GetRows(_entries);
            _values = rows.SelectMany(row => row.Entries).ToDictionary(entry => entry,
                entry => formerValues.TryGetValue(entry, out var value) ? value : new OverlayValueItem(this, entry));
            foreach (var value in _values.Values)
                value.Refresh();

            var placeholders = new Queue<OverlayListItem>(Items.Where(item => !item.IsRow));
            var items = new List<OverlayListItem>();
            // A row that gives or takes a value stays the same item: first the ones that kept their name.
            var known = new Dictionary<OverlayRow, OverlayRowItem>();
            foreach (bool sameName in new[] { true, false })
            {
                foreach (var row in rows.Where(row => !known.ContainsKey(row)))
                {
                    var former = formerRows.FirstOrDefault(candidate => (!sameName || candidate.KnownName == row.Name)
                        && candidate.Row.Entries.Any(row.Entries.Contains));
                    if (former == null)
                        continue;
                    formerRows.Remove(former);
                    known.Add(row, former);
                }
            }

            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var item = known.GetValueOrDefault(row) ?? new OverlayRowItem(this);
                item.Update(row, row == rows[0], row == rows[^1] || rows[i + 1].EmptyLines > 0,
                    row.Entries.Select(entry => _values[entry]).ToList());
                items.AddRange(Enumerable.Range(0, row.EmptyLines)
                    .Select(_ => placeholders.Count > 0 ? placeholders.Dequeue() : new OverlayEmptyLineItem()));
                items.Add(item);
            }

            int selectedIndex = SelectedRows.Count == 0 ? -1 : Items.IndexOf(SelectedRows[0]);
            Synchronize(Items, items);
            _catalog.SetEntries(_entries);
            RaisePropertyChanged(nameof(IsCatalogSearchEmpty));
            RaisePropertyChanged(nameof(Summary));
            RaisePropertyChanged(nameof(HasRows));

            // Removed rows hand the selection to the one that took their place.
            _selection.RemoveMissing();
            if (SelectedRows.Count == 0 && selectedIndex >= 0)
                _selection.Select(new[] { Items.Skip(selectedIndex).OfType<OverlayRowItem>().FirstOrDefault()
                    ?? Items.OfType<OverlayRowItem>().LastOrDefault() });
            ApplySelection();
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
