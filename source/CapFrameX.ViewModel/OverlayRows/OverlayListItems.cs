using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using Prism.Mvvm;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace CapFrameX.ViewModel.OverlayRows
{
    /// <summary>An item of the list "In overlay": a row, or one of the empty lines above it.</summary>
    public abstract class OverlayListItem : BindableBase
    {
        public abstract bool IsRow { get; }
    }

    /// <summary>
    /// The placeholder of an empty line. Its text is for the list only; the overlay shows a gap. It
    /// cannot be selected. Its own button removes it, and so do the arrows of the row below.
    /// </summary>
    public sealed class OverlayEmptyLineItem : OverlayListItem
    {
        public override bool IsRow => false;

        // The name screen readers get.
        public override string ToString() => CxLang.T("OverlayRows_EmptyLine");
    }

    /// <summary>A row of the overlay with its values.</summary>
    public sealed class OverlayRowItem : OverlayListItem
    {
        private const string AppName = "<APP>";

        private readonly OverlayRowEditor _editor;
        private string _label;
        private bool _isSelected;
        private bool _isDropTarget;
        private bool _isFirst;
        private bool _isBlockHot;
        private bool _isDragged;
        private bool _isOnlySelected;

        internal OverlayRowItem(OverlayRowEditor editor) => _editor = editor;

        internal OverlayRow Row { get; private set; }

        /// <summary>The group name when the rows were read last; that of <see cref="Row"/> follows its entries.</summary>
        internal string KnownName { get; private set; }

        public override bool IsRow => true;

        public ObservableCollection<OverlayValueItem> Values { get; } = new();

        /// <summary>The label as the overlay shows it.</summary>
        public string Label
        {
            get => _label;
            private set => SetProperty(ref _label, value);
        }

        // The name screen readers get.
        public override string ToString() => Label;

        /// <summary>The overlay puts the graphics API of the game in the place of &lt;APP&gt;.</summary>
        public bool HasAppName => Row.Name.Contains(AppName, System.StringComparison.Ordinal);

        /// <summary>The run history brings a label for each run and has none to edit.</summary>
        public bool HasLabel => !Row.IsRunHistory;

        /// <summary>The stored group name. Setting the name of another row joins that row.</summary>
        public string Name
        {
            get => Row.Name.Trim();
            set => _editor.RenameRow(this, value);
        }

        public string Color
        {
            get => Row.Head.GroupColor;
            set => _editor.SetRowStyle(this, entry => entry.GroupColor != value, entry => entry.GroupColor = value);
        }

        public int FontSize
        {
            get => Row.Head.GroupFontSize;
            set => _editor.SetRowStyle(this, entry => entry.GroupFontSize != value, entry => entry.GroupFontSize = value);
        }

        public bool IsAvailable => Values.Any(value => value.IsAvailable);

        /// <summary>
        /// Nothing is above the first row, so there an empty line would separate nothing, and the
        /// CapFrameX renderers would not draw it. One left there by a row that moved away can be removed.
        /// </summary>
        public bool CanAddEmptyLine => !_isFirst;

        public bool CanRemoveEmptyLine => Row.EmptyLines > 0;

        public bool IsSelected
        {
            get => _isSelected;
            internal set => SetProperty(ref _isSelected, value);
        }

        public bool IsOnlySelected
        {
            get => _isOnlySelected;
            internal set => SetProperty(ref _isOnlySelected, value);
        }

        /// <summary>A dragged value or row would join this row.</summary>
        public bool IsDropTarget
        {
            get => _isDropTarget;
            internal set => SetProperty(ref _isDropTarget, value);
        }

        /// <summary>The first row of a block, which are the rows between two empty lines.</summary>
        public bool IsFirstInBlock => _isFirst || Row.EmptyLines > 0;

        public bool IsLastInBlock { get; private set; }

        /// <summary>The mouse is over the block, which shows its handle.</summary>
        public bool IsBlockHot
        {
            get => _isBlockHot;
            internal set => SetProperty(ref _isBlockHot, value);
        }

        public bool IsDragged
        {
            get => _isDragged;
            internal set => SetProperty(ref _isDragged, value);
        }

        internal void Update(OverlayRow row, bool isFirst, bool isLastInBlock, IReadOnlyList<OverlayValueItem> values)
        {
            Row = row;
            KnownName = row.Name;
            _isFirst = isFirst;
            IsLastInBlock = isLastInBlock;
            OverlayRowEditor.Synchronize(Values, values);
            RefreshLabel();
            // Row is a new object every time; the bindings compare the values themselves.
            RaisePropertyChanged(string.Empty);
        }

        internal void RefreshLabel()
            => Label = CxLang.Instance.TranslateOverlayLabel(HasAppName ? _editor.GetDrawn(Row.Head).GroupName : Row.Name);
    }

    /// <summary>One value of a row, or a graph without its value.</summary>
    public sealed class OverlayValueItem : BindableBase
    {
        // Texts that stay the same while CapFrameX runs. The others, such as the capture status, are
        // sentences that change and would move the values behind them.
        private static readonly HashSet<string> SystemInfos = new(System.StringComparer.Ordinal)
        {
            "CustomCPU", "CustomGPU", "CustomRAM", "Mainboard", "OS", "GPUDriver"
        };

        // " (MT/s)" and its translations. What is longer explains the name and may be shortened with it.
        private const int LongestUnit = 8;

        private readonly OverlayRowEditor _editor;
        private bool _isSelected;
        private bool _isPicked;
        private bool _isInsertBefore;
        private bool _isInsertAfter;
        private string _valueText;
        private string _reservedText = string.Empty;

        internal OverlayValueItem(OverlayRowEditor editor, IOverlayEntry entry)
        {
            _editor = editor;
            Entry = entry;
        }

        public IOverlayEntry Entry { get; }

        public string Label => CxLang.Instance.TranslateOverlayDescription(Entry);

        /// <summary>The label without its unit. A narrow list shortens this part first.</summary>
        public string LabelName => Label[..GetUnitStart(Label)];

        /// <summary>
        /// The unit at the end of the label with the space before it, " (W)", or empty. Values of one row
        /// often have the same name, so only the unit tells them apart.
        /// </summary>
        public string LabelUnit => Label[GetUnitStart(Label)..];

        // The name screen readers get.
        public override string ToString() => Label;

        /// <summary>Name and text, for the tool tip of a value that is shortened.</summary>
        public string FullText => Entry.IsNumeric || string.IsNullOrEmpty(ValueText) ? Label : $"{Label}: {ValueText}";

        public string Color => Entry.Color;

        /// <summary>The reading or the system info as the overlay draws it. Empty for other texts.</summary>
        public string ValueText
        {
            get => _valueText;
            private set => SetProperty(ref _valueText, value);
        }

        /// <summary>
        /// Zeros in the widest form the reading had or usually has, to keep its room: the values behind it
        /// must not move with every new digit.
        /// </summary>
        public string ReservedText
        {
            get => _reservedText;
            private set => SetProperty(ref _reservedText, value);
        }

        public bool HasGraph => Entry.ShowGraph && Entry.ShowGraphIsEnabled;

        public bool HasLimit => Entry.IsNumeric
            && (!string.IsNullOrEmpty(Entry.UpperLimitValue) || !string.IsNullOrEmpty(Entry.LowerLimitValue));

        /// <summary>False for a value the current renderer or a disabled option does not provide.</summary>
        public bool IsAvailable => Entry.IsEntryEnabled;

        /// <summary>The run history has no format of its own.</summary>
        public bool HasOptions => Entry.Identifier != OverlayRow.RunHistoryIdentifier;

        public bool CanShowGraph => Entry.ShowGraphIsEnabled;

        /// <summary>0: value only, 1: value and graph, 2: graph only.</summary>
        public int GraphMode
        {
            get => !HasGraph ? 0 : Entry.ShowOnOverlay ? 1 : 2;
            set => _editor.SetGraphMode(this, value);
        }

        /// <summary>The right side shows the settings of this value. A selected row always has one.</summary>
        public bool IsSelected
        {
            get => _isSelected;
            internal set => SetProperty(ref _isSelected, value);
        }

        /// <summary>The user pointed at this value and not at its row, so Delete removes it alone.</summary>
        public bool IsPicked
        {
            get => _isPicked;
            internal set => SetProperty(ref _isPicked, value);
        }

        /// <summary>A dragged value would be inserted in front of this one.</summary>
        public bool IsInsertBefore
        {
            get => _isInsertBefore;
            internal set => SetProperty(ref _isInsertBefore, value);
        }

        /// <summary>A dragged value would be inserted behind this one, the last of its row.</summary>
        public bool IsInsertAfter
        {
            get => _isInsertAfter;
            internal set => SetProperty(ref _isInsertAfter, value);
        }

        internal void Refresh()
        {
            RefreshValue();
            RaisePropertyChanged(string.Empty);
        }

        internal void RefreshValue()
        {
            ValueText = FormatValue(Entry, _editor.GetDrawn(Entry).Value);
            if (!Entry.IsNumeric)
            {
                ReservedText = string.Empty;
                return;
            }

            string zeros = string.Concat(ValueText.Select(character => char.IsAsciiDigit(character) ? '0' : character));
            ReservedText = new[] { ReservedText, GetUsualRoom(Entry), zeros }.MaxBy(text => text.Length);
        }

        private static int GetUnitStart(string label)
        {
            int start = label.EndsWith(')') ? label.LastIndexOf(" (", System.StringComparison.Ordinal) : -1;
            return start > 0 && label.Length - start <= LongestUnit ? start : label.Length;
        }

        private static string GetUsualRoom(IOverlayEntry entry)
        {
            int digits = entry.ValueUnitFormat?.Trim() switch
            {
                "MHz" or "RPM" or "MB" or "MT/s" => 4,
                "V" => 2,
                _ => 3
            };
            return new string('0', digits - 1) + Format(entry, 0);
        }

        internal static string FormatValue(IOverlayEntry entry, object reading)
        {
            string text = System.Convert.ToString(reading, CultureInfo.InvariantCulture) ?? string.Empty;
            if (!entry.IsNumeric)
                return SystemInfos.Contains(entry.Identifier) ? text.Trim() : string.Empty;

            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value))
                return "–";

            return Format(entry, value);
        }

        // The alignment and digits of the RTSS format, e.g. "{0,5:F1}".
        private static string Format(IOverlayEntry entry, double value)
            => string.IsNullOrEmpty(entry.ValueAlignmentAndDigits)
                ? value.ToString("0.#", CultureInfo.InvariantCulture)
                : string.Format(CultureInfo.InvariantCulture, entry.ValueAlignmentAndDigits, value).Trim();
    }
}
