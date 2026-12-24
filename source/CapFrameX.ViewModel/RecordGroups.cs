using CapFrameX.Contracts.Configuration;
using Prism.Mvvm;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Data;

namespace CapFrameX.ViewModel
{
    /// <summary>
    /// The groups of the record list, one per game. As the converter of the list's group description
    /// it names a group by its <see cref="RecordGroup"/>, so the expanded state survives everything
    /// that rebuilds the list: sorting, searching, another folder and a restart.
    /// </summary>
    public sealed class RecordGroups : IValueConverter
    {
        private readonly IAppConfiguration _appConfiguration;
        private readonly Dictionary<string, RecordGroup> _groups = new();
        private readonly HashSet<string> _collapsed;
        private readonly HashSet<string> _collapsedInSearch = new();
        private bool _isSearching;

        public RecordGroups(IAppConfiguration appConfiguration)
        {
            _appConfiguration = appConfiguration;
            _collapsed = new HashSet<string>(appConfiguration.RecordListCollapsedGames ?? []);
        }

        /// <summary>Raised after groups were expanded or collapsed on request.</summary>
        public event EventHandler ExpansionChanged;

        /// <summary>
        /// A search starts with every group expanded, so no match stays hidden. What is collapsed
        /// during a search only lasts until it ends.
        /// </summary>
        public bool IsSearching
        {
            get => _isSearching;
            set
            {
                if (_isSearching == value)
                    return;

                _isSearching = value;
                _collapsedInSearch.Clear();
                Notify(_groups.Keys);
            }
        }

        public RecordGroup Of(string gameName)
        {
            gameName ??= string.Empty;
            if (!_groups.TryGetValue(gameName, out var group))
                _groups[gameName] = group = new RecordGroup(this, gameName);

            return group;
        }

        public void SetExpanded(IEnumerable<string> gameNames, bool isExpanded)
        {
            var collapsed = _isSearching ? _collapsedInSearch : _collapsed;
            var changed = gameNames.Select(name => name ?? string.Empty).Distinct()
                .Where(name => isExpanded ? collapsed.Remove(name) : collapsed.Add(name)).ToArray();
            if (changed.Length == 0)
                return;

            if (!_isSearching)
                _appConfiguration.RecordListCollapsedGames = _collapsed.ToArray();

            Notify(changed);
            ExpansionChanged?.Invoke(this, EventArgs.Empty);
        }

        internal bool IsExpanded(string gameName)
            => !(_isSearching ? _collapsedInSearch : _collapsed).Contains(gameName);

        private void Notify(IEnumerable<string> gameNames)
        {
            foreach (var name in gameNames.ToArray())
                Of(name).NotifyIsExpanded();
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => Of(value as string);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public sealed class RecordGroup : BindableBase
    {
        private readonly RecordGroups _owner;

        internal RecordGroup(RecordGroups owner, string gameName)
        {
            _owner = owner;
            GameName = gameName;
        }

        public string GameName { get; }

        public bool IsExpanded
        {
            get => _owner.IsExpanded(GameName);
            set => _owner.SetExpanded([GameName], value);
        }

        internal void NotifyIsExpanded() => RaisePropertyChanged(nameof(IsExpanded));
    }
}
