using System;
using System.Collections.Generic;
using System.Linq;

namespace CapFrameX.ViewModel.OverlayRows
{
    /// <summary>
    /// The selected rows of the list, one or several, next to each other or not. Empty lines are no part
    /// of it. It follows the mouse as the file lists of Windows do: a click on a row that is selected
    /// already takes effect when the button comes up, so the selection can be dragged.
    /// </summary>
    internal sealed class OverlayRowSelection
    {
        private readonly Func<IReadOnlyList<OverlayRowItem>> _allRows;
        private readonly HashSet<OverlayRowItem> _selected = new();
        private OverlayRowItem _anchor;
        private Action _onRelease;

        public OverlayRowSelection(Func<IReadOnlyList<OverlayRowItem>> allRows) => _allRows = allRows;

        /// <summary>The selected rows from top to bottom.</summary>
        public IReadOnlyList<OverlayRowItem> Rows => _allRows().Where(_selected.Contains).ToList();

        /// <summary>The row clicked last, from which Shift selects a range.</summary>
        public OverlayRowItem Anchor => _anchor;

        public bool Contains(OverlayRowItem row) => _selected.Contains(row);

        /// <summary>The mouse button goes down on a row.</summary>
        public void Press(OverlayRowItem row, bool control, bool shift)
        {
            _onRelease = null;
            if (shift && _anchor != null)
            {
                SelectRange(row, control);
                return;
            }

            if (control)
            {
                if (_selected.Contains(row))
                    _onRelease = () => _selected.Remove(row);
                else
                    _selected.Add(row);
                _anchor = row;
                return;
            }

            if (_selected.Contains(row))
                _onRelease = () => Select(new[] { row });
            else
                Select(new[] { row });
        }

        /// <summary>The button comes up without a drag in between. Returns whether that changed the selection.</summary>
        public bool Release()
        {
            var onRelease = _onRelease;
            _onRelease = null;
            onRelease?.Invoke();
            return onRelease != null;
        }

        /// <summary>The rows are being dragged: the click that began it changes nothing any more.</summary>
        public void CancelRelease() => _onRelease = null;

        public void Select(IEnumerable<OverlayRowItem> rows)
        {
            _onRelease = null;
            _selected.Clear();
            _selected.UnionWith(rows.Where(row => row != null));
            _anchor = Rows.FirstOrDefault();
        }

        /// <summary>Selects the neighbour of the row clicked last, or extends the selection to it.</summary>
        public OverlayRowItem Step(int direction, bool extend)
        {
            var all = _allRows();
            if (all.Count == 0)
                return null;

            var selected = Rows;
            // The end of the range that moves is the one away from the anchor.
            var current = selected.Count == 0 ? null : !extend ? _anchor
                : selected[0] == _anchor ? selected[^1] : selected[0];
            int index = current == null ? (direction > 0 ? 0 : all.Count - 1)
                : Math.Clamp(IndexOf(all, current) + direction, 0, all.Count - 1);
            if (extend && _anchor != null)
                SelectRange(all[index], add: false);
            else
                Select(new[] { all[index] });
            return all[index];
        }

        /// <summary>Forgets rows that are gone.</summary>
        public void RemoveMissing()
        {
            _selected.IntersectWith(_allRows());
            if (!_selected.Contains(_anchor))
                _anchor = Rows.FirstOrDefault();
        }

        private void SelectRange(OverlayRowItem row, bool add)
        {
            var all = _allRows();
            int from = IndexOf(all, _anchor), to = IndexOf(all, row);
            if (!add)
                _selected.Clear();
            _selected.UnionWith(all.Skip(Math.Min(from, to)).Take(Math.Abs(from - to) + 1));
        }

        // A row that is gone counts as the first one.
        private static int IndexOf(IReadOnlyList<OverlayRowItem> rows, OverlayRowItem row)
            => rows.Contains(row) ? rows.TakeWhile(candidate => candidate != row).Count() : 0;
    }
}
