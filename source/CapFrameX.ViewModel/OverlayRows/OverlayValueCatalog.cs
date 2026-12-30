using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Data;
using Prism.Mvvm;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace CapFrameX.ViewModel.OverlayRows
{
    public enum EOverlayCatalogItemKind
    {
        Category,
        Family,
        Value
    }

    /// <summary>
    /// A line of the catalog "Add values": a sensor category, a family of values that are added
    /// together, or a value.
    /// </summary>
    public sealed class OverlayCatalogItem : BindableBase
    {
        private readonly Func<string> _label;
        private int _shown;
        private bool _isExpanded;

        internal OverlayCatalogItem(EOverlayCatalogItemKind kind, object key, EOverlayEntryType entryType, int level,
            IReadOnlyList<IOverlayEntry> entries, Func<string> label, OverlayValueFamily family = null)
        {
            Kind = kind;
            Key = key;
            EntryType = entryType;
            Level = level;
            Entries = entries;
            Family = family;
            _label = label;
        }

        public EOverlayCatalogItemKind Kind { get; }

        public EOverlayEntryType EntryType { get; }

        /// <summary>Indentation: 0 for categories, 1 for families and loose values, 2 for values of a family.</summary>
        public int Level { get; }

        // A value is known by its entry: a profile file can hold the same identifier twice.
        internal object Key { get; }

        internal IReadOnlyList<IOverlayEntry> Entries { get; }

        internal OverlayValueFamily Family { get; }

        public string Label => _label();

        // The name screen readers get.
        public override string ToString() => Label;

        public bool IsValue => Kind == EOverlayCatalogItemKind.Value;

        public bool IsExpanded
        {
            get => _isExpanded;
            internal set => SetProperty(ref _isExpanded, value);
        }

        public bool IsInOverlay => _shown > 0;

        /// <summary>A value that is not available now stays removable, but cannot be added.</summary>
        public bool CanToggle => IsInOverlay || Entries[0].ShowOnOverlayIsEnabled;

        /// <summary>The values of this line that "Add all" and "Remove all" act on.</summary>
        public bool HasFamilyCommand => Family != null;

        public bool IsFamilyInOverlay => Family != null && Entries.Any(OverlayRow.IsInOverlay)
            && Entries.All(entry => OverlayRow.IsInOverlay(entry) || !entry.ShowOnOverlayIsEnabled);

        /// <summary>In words on a category; a family has less room and says them in the tool tip.</summary>
        public string CountText => Kind == EOverlayCatalogItemKind.Family ? $"{_shown} / {Entries.Count}" : CountToolTip;

        public string CountToolTip => _shown == 0
            ? CxLang.Format("OverlayRows_CatalogAvailable", Entries.Count)
            : CxLang.Format("OverlayRows_CatalogShown", _shown, Entries.Count);

        internal void Refresh()
        {
            _shown = Entries.Count(OverlayRow.IsInOverlay);
            RaisePropertyChanged(string.Empty);
        }
    }

    /// <summary>Values that are switched on and off together, formerly "Group control".</summary>
    internal sealed record OverlayValueFamily(string Id, EOverlayEntryType EntryType, Func<string> Label, Func<IOverlayEntry, bool> Contains)
    {
        private static readonly HashSet<string> CaptureItems = new() { "CaptureServiceStatus", "CaptureTimer", "RunHistory" };

        private static readonly HashSet<string> SystemInfos = new()
        {
            "CustomCPU", "CustomGPU", "Mainboard", "CustomRAM", "OS", "GPUDriver"
        };

        private static readonly HashSet<string> RealTimeMetrics = new()
        {
            "OnlineAverage", "OnlineP1", "OnlineP0dot1", "OnlineP0dot2", "Online1PercentLow", "Online0dot1PercentLow",
            "Online0dot2PercentLow", "OnlineGpuActiveTimeAverage", "OnlineCpuActiveTimeAverage", "OnlineFrameTimeAverage",
            "OnlineGpuActiveTimePercentageDeviation", "OnlineStutteringPercentage", "OnlinePcLatency", "OnlineAnimationError",
            "PmdGpuPowerCurrent", "PmdCpuPowerCurrent", "PmdSystemPowerCurrent"
        };

        public static readonly IReadOnlyList<OverlayValueFamily> All = new[]
        {
            new OverlayValueFamily("capture", EOverlayEntryType.CX, () => CxLang.T("OverlayView_CaptureItems"),
                entry => CaptureItems.Contains(entry.Identifier)),
            new OverlayValueFamily("system", EOverlayEntryType.CX, () => CxLang.T("OverlayView_SystemInfos"),
                entry => SystemInfos.Contains(entry.Identifier)),
            new OverlayValueFamily("metrics", EOverlayEntryType.OnlineMetric, () => CxLang.T("OverlayView_RealTimeMetrics"),
                entry => RealTimeMetrics.Contains(entry.Identifier)),
            new OverlayValueFamily("gpu", EOverlayEntryType.GPU, () => CxLang.T("OverlayView_GPUBasics"),
                entry => entry.Description?.Contains("GPU Core") == true),
            new OverlayValueFamily("load", EOverlayEntryType.CPU, () => CxLang.T("OverlayView_CPUCoreLoads"), IsPerCore("/load/")),
            new OverlayValueFamily("clock", EOverlayEntryType.CPU, () => CxLang.T("OverlayView_CPUCoreClocks"), IsPerCore("/clock/")),
            new OverlayValueFamily("power", EOverlayEntryType.CPU, () => CxLang.T("OverlayView_CPUCorePowers"), IsPerCore("/power/")),
            new OverlayValueFamily("temperature", EOverlayEntryType.CPU, () => CxLang.T("OverlayView_CPUCoreTemps"), IsPerCore("/temperature/")),
            new OverlayValueFamily("voltage", EOverlayEntryType.CPU, () => CxLang.T("OverlayView_CPUCoreVoltages"), IsPerCore("/voltage/")),
            new OverlayValueFamily("ram", EOverlayEntryType.RAM, () => CxLang.T("OverlayView_RAMItems"), _ => true)
        };

        private static Func<IOverlayEntry, bool> IsPerCore(string sensorType)
            => entry => entry.StableIdentifier?.Contains(sensorType) == true && entry.Description?.Contains("Core #") == true;
    }

    /// <summary>
    /// Every value of the profile, shown or not, by category. The order is that of the sensors, not of
    /// the overlay, so a value stays at its place in here while the rows are rearranged.
    /// </summary>
    internal sealed class OverlayValueCatalog
    {
        private static readonly EOverlayEntryType[] Categories =
        {
            EOverlayEntryType.CX, EOverlayEntryType.OnlineMetric, EOverlayEntryType.GPU, EOverlayEntryType.CPU,
            EOverlayEntryType.RAM, EOverlayEntryType.HDD, EOverlayEntryType.Mainboard, EOverlayEntryType.FanController,
            EOverlayEntryType.Undefined
        };

        private readonly HashSet<object> _expanded = new();
        private IReadOnlyList<IOverlayEntry> _entries = Array.Empty<IOverlayEntry>();
        private string _searchText = string.Empty;

        /// <summary>The lines on screen: headers, and what is below the expanded ones.</summary>
        public ObservableCollection<OverlayCatalogItem> Items { get; } = new();

        public string SearchText
        {
            get => _searchText;
            set
            {
                _searchText = value ?? string.Empty;
                Rebuild();
            }
        }

        public bool IsSearchEmpty => IsSearching && Items.Count == 0;

        public void SetEntries(IEnumerable<IOverlayEntry> entries)
        {
            // Entries of the application share one sort key; their own order in the profile changes
            // with every moved row.
            _entries = entries.OrderBy(entry => entry.SortKey, new SortKeyComparer())
                .ThenBy(entry => entry.Description, StringComparer.OrdinalIgnoreCase).ToList();
            Rebuild();
        }

        public void ToggleExpanded(OverlayCatalogItem item)
        {
            if (item == null || item.IsValue || IsSearching)
                return;
            if (!_expanded.Remove(item.Key))
                _expanded.Add(item.Key);
            Rebuild();
        }

        public void Refresh()
        {
            foreach (var item in Items)
                item.Refresh();
        }

        private bool IsSearching => !string.IsNullOrWhiteSpace(_searchText);

        private void Rebuild()
        {
            var former = Items.ToDictionary(item => item.Key);
            var items = new List<OverlayCatalogItem>();
            foreach (var type in Categories)
            {
                var entries = _entries.Where(entry => CategoryOf(entry) == type && MatchesSearch(entry)).ToList();
                if (entries.Count == 0)
                    continue;

                var families = IsSearching ? new List<(OverlayValueFamily Family, List<IOverlayEntry> Entries)>()
                    : OverlayValueFamily.All.Where(family => family.EntryType == type)
                        .Select(family => (Family: family, Entries: entries.Where(family.Contains).ToList()))
                        .Where(family => family.Entries.Count > 0).ToList();
                // A family of the whole category needs no line of its own: its command sits on the category.
                var whole = families.FirstOrDefault(family => family.Entries.Count == entries.Count).Family;
                if (whole != null)
                    families.Clear();

                string key = "category/" + type;
                bool expanded = IsSearching || _expanded.Contains(key);
                items.Add(Reuse(former, new OverlayCatalogItem(EOverlayCatalogItemKind.Category, key, type, 0, entries,
                    () => GetCategoryName(type), whole), expanded));
                if (!expanded)
                    continue;

                var inFamily = families.SelectMany(family => family.Entries).ToHashSet();
                items.AddRange(entries.Where(entry => !inFamily.Contains(entry)).Select(entry => CreateValue(former, entry, 1)));
                foreach (var (family, members) in families)
                {
                    string familyKey = "family/" + family.Id;
                    bool familyExpanded = _expanded.Contains(familyKey);
                    items.Add(Reuse(former, new OverlayCatalogItem(EOverlayCatalogItemKind.Family, familyKey, type, 1, members,
                        family.Label, family), familyExpanded));
                    if (familyExpanded)
                        items.AddRange(members.Select(entry => CreateValue(former, entry, 2)));
                }
            }

            OverlayRowEditor.Synchronize(Items, items);
            Refresh();
        }

        private static OverlayCatalogItem CreateValue(IReadOnlyDictionary<object, OverlayCatalogItem> former, IOverlayEntry entry, int level)
            => Reuse(former, new OverlayCatalogItem(EOverlayCatalogItemKind.Value, entry, CategoryOf(entry), level,
                new[] { entry }, () => CxLang.Instance.TranslateOverlayDescription(entry)), false);

        // Keeps the object of a line that did not change, so the list keeps its scroll position.
        private static OverlayCatalogItem Reuse(IReadOnlyDictionary<object, OverlayCatalogItem> former, OverlayCatalogItem item, bool expanded)
        {
            if (former.TryGetValue(item.Key, out var known) && known.Level == item.Level && known.Family == item.Family
                && known.Entries.SequenceEqual(item.Entries))
                item = known;
            item.IsExpanded = expanded;
            return item;
        }

        private static EOverlayEntryType CategoryOf(IOverlayEntry entry)
            => Categories.Contains(entry.OverlayEntryType) ? entry.OverlayEntryType : EOverlayEntryType.Undefined;

        private static string GetCategoryName(EOverlayEntryType type) => type switch
        {
            EOverlayEntryType.CX => CxLang.T("OverlayRows_CategoryApp"),
            EOverlayEntryType.OnlineMetric => CxLang.T("OverlayRows_CategoryMetrics"),
            EOverlayEntryType.HDD => CxLang.T("OverlayRows_CategoryStorage"),
            EOverlayEntryType.Mainboard => CxLang.T("OverlayRows_CategoryMainboard"),
            EOverlayEntryType.FanController => CxLang.T("OverlayRows_CategoryFans"),
            EOverlayEntryType.Undefined => CxLang.T("OverlayRows_CategoryOther"),
            _ => type.ToString()
        };

        private bool MatchesSearch(IOverlayEntry entry)
        {
            if (!IsSearching)
                return true;

            string category = GetCategoryName(CategoryOf(entry));
            string sensorType = GetSensorType(entry);
            var texts = new[]
            {
                entry.Description, CxLang.Instance.TranslateOverlayDescription(entry), entry.GroupName,
                CxLang.Instance.TranslateOverlay(entry.GroupName), entry.StableIdentifier, entry.ValueUnitFormat,
                category, CxLang.Instance.TranslateOverlay(category),
                sensorType, CxLang.Instance.TranslateOverlay(sensorType), CxLang.Instance.TranslateUiText(sensorType),
                // The other usual word for it, which no text of the page has.
                entry.OverlayEntryType == EOverlayEntryType.Mainboard ? "Motherboard" : null
            };
            return _searchText.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
                .All(word => texts.Any(text => text?.Contains(word, StringComparison.OrdinalIgnoreCase) == true));
        }

        // "temperature" of "/amdcpu/0/temperature/2". The stable identifier may be missing, and in it the
        // name of the hardware can contain a slash, too.
        private static string GetSensorType(IOverlayEntry entry)
            => entry.Identifier?.Split('/') is { Length: > 2 } parts ? parts[^2] : null;
    }
}
