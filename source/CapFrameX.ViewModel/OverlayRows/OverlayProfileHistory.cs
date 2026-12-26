using CapFrameX.Contracts.Overlay;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace CapFrameX.ViewModel.OverlayRows
{
    /// <summary>What a user can edit of one entry. Values, formats and availability belong to the program.</summary>
    internal sealed record OverlayEntryState(string Identifier, int Occurrence, bool ShowOnOverlay, bool ShowGraph,
        string GroupName, int EmptyLines, string GroupColor, int GroupFontSize, string Color, int ValueFontSize,
        bool UnitSuperscript, EOverlayValueDisplayMode ValueDisplayMode, string UpperLimit, string LowerLimit,
        string UpperLimitColor, string LowerLimitColor)
    {
        public static OverlayEntryState Read(IOverlayEntry entry, int occurrence) => new(entry.Identifier, occurrence,
            entry.ShowOnOverlay, entry.ShowGraph, entry.GroupName, entry.GroupSeparators, entry.GroupColor, entry.GroupFontSize,
            entry.Color, entry.ValueFontSize, entry.UnitSuperscript, entry.ValueDisplayMode, entry.UpperLimitValue,
            entry.LowerLimitValue, entry.UpperLimitColor, entry.LowerLimitColor);

        // The entries' setters report a change and clear a pending format change even for the same
        // value, so only differing ones are written.
        public void WriteTo(IOverlayEntry entry)
        {
            var current = Read(entry, Occurrence);
            if (current == this)
                return;

            if (current.ShowOnOverlay != ShowOnOverlay) entry.ShowOnOverlay = ShowOnOverlay;
            if (current.ShowGraph != ShowGraph) entry.ShowGraph = ShowGraph;
            if (current.GroupName != GroupName) entry.GroupName = GroupName;
            // An entry that joins a group takes over its empty lines (OverlayViewModel.JoinGroupSeparators).
            if (entry.GroupSeparators != EmptyLines) entry.GroupSeparators = EmptyLines;
            if (current.GroupColor != GroupColor) entry.GroupColor = GroupColor;
            if (current.GroupFontSize != GroupFontSize) entry.GroupFontSize = GroupFontSize;
            if (current.Color != Color) entry.Color = Color;
            if (current.ValueFontSize != ValueFontSize) entry.ValueFontSize = ValueFontSize;
            if (current.UnitSuperscript != UnitSuperscript) entry.UnitSuperscript = UnitSuperscript;
            if (current.ValueDisplayMode != ValueDisplayMode) entry.ValueDisplayMode = ValueDisplayMode;
            if (current.UpperLimit != UpperLimit) entry.UpperLimitValue = UpperLimit;
            if (current.LowerLimit != LowerLimit) entry.LowerLimitValue = LowerLimit;
            if (current.UpperLimitColor != UpperLimitColor) entry.UpperLimitColor = UpperLimitColor;
            if (current.LowerLimitColor != LowerLimitColor) entry.LowerLimitColor = LowerLimitColor;
            entry.FormatChanged = true;
        }

        /// <summary>The names of the properties in which two states of the same entry differ.</summary>
        public IEnumerable<string> Differences(OverlayEntryState other)
        {
            if (ShowOnOverlay != other.ShowOnOverlay) yield return nameof(ShowOnOverlay);
            if (ShowGraph != other.ShowGraph) yield return nameof(ShowGraph);
            if (GroupName != other.GroupName) yield return nameof(GroupName);
            if (EmptyLines != other.EmptyLines) yield return nameof(EmptyLines);
            if (GroupColor != other.GroupColor) yield return nameof(GroupColor);
            if (GroupFontSize != other.GroupFontSize) yield return nameof(GroupFontSize);
            if (Color != other.Color) yield return nameof(Color);
            if (ValueFontSize != other.ValueFontSize) yield return nameof(ValueFontSize);
            if (UnitSuperscript != other.UnitSuperscript) yield return nameof(UnitSuperscript);
            if (ValueDisplayMode != other.ValueDisplayMode) yield return nameof(ValueDisplayMode);
            if (UpperLimit != other.UpperLimit) yield return nameof(UpperLimit);
            if (LowerLimit != other.LowerLimit) yield return nameof(LowerLimit);
            if (UpperLimitColor != other.UpperLimitColor) yield return nameof(UpperLimitColor);
            if (LowerLimitColor != other.LowerLimitColor) yield return nameof(LowerLimitColor);
        }
    }

    /// <summary>The user's settings of all entries of a profile, in their order.</summary>
    internal sealed class OverlayProfileSnapshot : IEquatable<OverlayProfileSnapshot>
    {
        private readonly ImmutableArray<OverlayEntryState> _states;

        private OverlayProfileSnapshot(IEnumerable<OverlayEntryState> states) => _states = states.ToImmutableArray();

        public static OverlayProfileSnapshot Take(IEnumerable<IOverlayEntry> entries)
            => new(Number(entries).Select(item => OverlayEntryState.Read(item.Entry, item.Occurrence)));

        /// <summary>
        /// Writes the settings back and returns the order of the entries. Templates and a reset replace
        /// the entry objects, so entries are found by identifier; one the snapshot does not know, such as
        /// a display connected since, stays behind its neighbour.
        /// </summary>
        public List<IOverlayEntry> Restore(IReadOnlyList<IOverlayEntry> entries)
        {
            var known = Number(entries).ToDictionary(item => (item.Entry.Identifier, item.Occurrence), item => item.Entry);
            var order = new List<IOverlayEntry>();
            foreach (var state in _states)
            {
                if (!known.TryGetValue((state.Identifier, state.Occurrence), out var entry))
                    continue;
                state.WriteTo(entry);
                order.Add(entry);
            }

            for (int i = 0; i < entries.Count; i++)
            {
                if (!order.Contains(entries[i]))
                    order.Insert(i == 0 ? 0 : order.IndexOf(entries[i - 1]) + 1, entries[i]);
            }

            return order;
        }

        /// <summary>
        /// Which color of which entries was changed between two snapshots, or null for any other
        /// difference. Two steps with the same answer belong to one action: a color picker reports every
        /// position of the mouse. Two clicks on an arrow are two actions, however fast.
        /// </summary>
        public string DescribeColorChange(OverlayProfileSnapshot other)
        {
            if (_states.Length != other._states.Length)
                return null;

            string property = null;
            var changed = new List<string>();
            for (int i = 0; i < _states.Length; i++)
            {
                if (_states[i].Identifier != other._states[i].Identifier || _states[i].Occurrence != other._states[i].Occurrence)
                    return null;
                foreach (string difference in _states[i].Differences(other._states[i]))
                {
                    if (!difference.EndsWith("Color", StringComparison.Ordinal) || (property != null && property != difference))
                        return null;
                    property = difference;
                    changed.Add(_states[i].Identifier + "#" + _states[i].Occurrence);
                }
            }

            return property == null ? null : property + ":" + string.Join("|", changed);
        }

        public bool Equals(OverlayProfileSnapshot other) => other != null && _states.SequenceEqual(other._states);

        public override bool Equals(object obj) => Equals(obj as OverlayProfileSnapshot);

        public override int GetHashCode() => _states.Length;

        private static IEnumerable<(IOverlayEntry Entry, int Occurrence)> Number(IEnumerable<IOverlayEntry> entries)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                string identifier = entry.Identifier ?? string.Empty;
                counts.TryGetValue(identifier, out int occurrence);
                counts[identifier] = occurrence + 1;
                yield return (entry, occurrence);
            }
        }
    }

    /// <summary>
    /// Undo and redo of the profile being edited. It compares snapshots, so it covers every edit
    /// whatever its source: the page, a template, the sort command or an MCP client.
    /// </summary>
    internal sealed class OverlayProfileHistory
    {
        private const int MaximumSteps = 100;
        // The reports of a color picker within this time are one step.
        private static readonly TimeSpan OneAction = TimeSpan.FromSeconds(1);

        private readonly LinkedList<OverlayProfileSnapshot> _undo = new();
        private readonly Stack<OverlayProfileSnapshot> _redo = new();
        private OverlayProfileSnapshot _current;
        private string _lastChange;
        private DateTime _lastChangeUtc;

        public bool CanUndo => _undo.Count > 0;

        public bool CanRedo => _redo.Count > 0;

        /// <summary>Starts anew: a profile was loaded, its steps do not belong to the former one.</summary>
        public void Reset(OverlayProfileSnapshot current)
        {
            _undo.Clear();
            _redo.Clear();
            _current = current;
            _lastChange = null;
        }

        /// <summary>
        /// The state a restored step really led to. It can differ from the stored one, for example by
        /// entries that came or went since; the difference is no edit of the user.
        /// </summary>
        public void Replace(OverlayProfileSnapshot current) => _current = current;

        /// <summary>Takes the state after an edit. Nothing happens if it equals the last one.</summary>
        public void Record(OverlayProfileSnapshot current, DateTime nowUtc)
        {
            if (_current == null)
            {
                Reset(current);
                return;
            }

            if (_current.Equals(current))
                return;

            string change = _current.DescribeColorChange(current);
            bool sameAction = change != null && change == _lastChange && nowUtc - _lastChangeUtc < OneAction && _undo.Count > 0;
            if (!sameAction)
            {
                _undo.AddLast(_current);
                if (_undo.Count > MaximumSteps)
                    _undo.RemoveFirst();
            }

            _redo.Clear();
            _current = current;
            _lastChange = change;
            _lastChangeUtc = nowUtc;
        }

        /// <summary>The state before the last step, or null.</summary>
        public OverlayProfileSnapshot Undo()
        {
            if (!CanUndo)
                return null;
            _redo.Push(_current);
            _current = _undo.Last.Value;
            _undo.RemoveLast();
            _lastChange = null;
            return _current;
        }

        /// <summary>The state after the step undone last, or null.</summary>
        public OverlayProfileSnapshot Redo()
        {
            if (!CanRedo)
                return null;
            _undo.AddLast(_current);
            _current = _redo.Pop();
            _lastChange = null;
            return _current;
        }
    }
}
