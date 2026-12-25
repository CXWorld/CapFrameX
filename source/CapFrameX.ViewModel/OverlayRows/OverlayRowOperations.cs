using CapFrameX.Contracts.Overlay;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CapFrameX.ViewModel.OverlayRows
{
    /// <summary>
    /// The edits of the row list, on the flat entry list the profile stores. Rows and empty lines exist
    /// only in <see cref="IOverlayEntry.GroupName"/>, <see cref="IOverlayEntry.GroupSeparators"/> and the
    /// order of the entries, so files and renderers know nothing of them. Every method changes the
    /// entries' properties and returns the order the list has to take; hidden entries keep their place.
    /// <para>
    /// Empty lines separate blocks and belong to their place, not to the row below: when that row moves
    /// away or is removed, the next row takes them over. Where two gaps meet, the larger one counts. No
    /// edit leaves empty lines above the first row.
    /// </para>
    /// </summary>
    internal static class OverlayRowOperations
    {
        /// <summary>Moves a row to another place, or lets it cross the empty lines around it.</summary>
        public static List<IOverlayEntry> MoveRow(IReadOnlyList<IOverlayEntry> entries, OverlayRow row, OverlayRowPosition position)
        {
            var order = entries.ToList();
            var rows = OverlayRow.GetRows(entries);
            int source = IndexOf(rows, row);
            if (source < 0)
                return order;

            position = Clamp(rows, position);
            int above = rows[source].EmptyLines;
            var next = source + 1 < rows.Count ? rows[source + 1] : null;
            if ((position.RowIndex == source && position.EmptyLinesAbove == above)
                || (position.RowIndex == source + 1 && position.EmptyLinesAbove == 0))
                return order;

            if (position.RowIndex == source)
            {
                SetEmptyLines(order, rows[source], source == 0 ? 0 : position.EmptyLinesAbove);
                if (next != null)
                    SetEmptyLines(order, next, Math.Max(above - position.EmptyLinesAbove, next.EmptyLines));
                return order;
            }

            if (position.RowIndex == source + 1 && next != null)
            {
                SetEmptyLines(order, rows[source], source == 0 ? 0 : Math.Max(above, position.EmptyLinesAbove));
                SetEmptyLines(order, next, next.EmptyLines - position.EmptyLinesAbove);
                return order;
            }

            HandOverEmptyLines(order, rows, source);
            SetEmptyLines(order, rows[source], position.RowIndex == 0 ? 0 : position.EmptyLinesAbove);
            InsertAt(order, rows, position, rows[source].Entries);
            return order;
        }

        /// <summary>
        /// Makes the values part of a row, in front of the value with the index <paramref name="valueIndex"/>.
        /// They take over the row's label with its color and size: with a different color or size RTSS
        /// would draw a second row. Hidden values are shown. Also moves values within their own row.
        /// </summary>
        public static List<IOverlayEntry> AddToRow(IReadOnlyList<IOverlayEntry> entries, IReadOnlyList<IOverlayEntry> values,
            OverlayRow target, int valueIndex)
        {
            var order = entries.ToList();
            var rows = OverlayRow.GetRows(entries);
            int targetIndex = IndexOf(rows, target);
            if (targetIndex < 0 || values.Count == 0 || !CanAddToRow(values, rows[targetIndex]))
                return order;

            target = rows[targetIndex];
            var added = values.Distinct().ToList();
            valueIndex = Math.Clamp(valueIndex, 0, target.Entries.Count);
            var sequence = target.Entries.Take(valueIndex).Except(added)
                .Concat(added)
                .Concat(target.Entries.Skip(valueIndex).Except(added))
                .ToList();
            if (sequence.SequenceEqual(target.Entries))
                return order;

            string name = target.Name;
            if (string.IsNullOrEmpty(name))
            {
                // Entries without a group name keep a row each; a name of spaces shows no label either.
                name = GetFreeBlankName(entries);
                foreach (var entry in target.Entries)
                    entry.GroupName = name;
            }

            TakeFromRows(order, rows, added, exceptRow: targetIndex);
            foreach (var entry in added)
            {
                Show(entry);
                if (entry.GroupName != name)
                    entry.GroupName = name;
                CopyLabelStyle(target.Head, entry);
            }

            Gather(order, target.Entries[0], sequence);
            // Read again: the row may have taken over the empty lines of one that is gone now.
            SetEmptyLines(order, name, new OverlayRow(target.Entries).EmptyLines);
            return order;
        }

        /// <summary>
        /// Gives the values a row of their own at a place between rows. Hidden values are shown. A name
        /// that is taken by the values left behind or by another row is replaced by a free one.
        /// </summary>
        public static List<IOverlayEntry> AddAsRow(IReadOnlyList<IOverlayEntry> entries, IReadOnlyList<IOverlayEntry> values,
            OverlayRowPosition position)
        {
            var rows = OverlayRow.GetRows(entries);
            var added = values.Distinct().ToList();
            if (added.Count == 0)
                return entries.ToList();

            var whole = rows.FirstOrDefault(row => row.Entries.Count == added.Count && row.Entries.All(added.Contains));
            if (whole != null)
                return MoveRow(entries, whole, position);

            var order = entries.ToList();
            position = Clamp(rows, position);
            string name = added[0].GroupName ?? string.Empty;
            bool taken = rows.SelectMany(row => row.Entries).Except(added)
                .Any(entry => !string.IsNullOrEmpty(name) && entry.GroupName == name);
            if (taken || (name.Length == 0 && added.Count > 1))
                name = name.Length == 0 ? GetFreeBlankName(entries) : GetFreeName(entries, added);

            // The row at the place may lose its first value to the new row; its place stays.
            var remaining = position.RowIndex < rows.Count
                ? rows[position.RowIndex].Entries.Except(added).ToList() : new List<IOverlayEntry>();
            TakeFromRows(order, rows, added, exceptRow: -1);
            foreach (var entry in added)
            {
                Show(entry);
                if (entry.GroupName != name)
                    entry.GroupName = name;
                CopyLabelStyle(added[0], entry);
            }

            if (remaining.Count > 0)
                InsertBefore(order, remaining[0], added);
            else
                InsertAt(order, rows, new OverlayRowPosition(position.RowIndex + 1, 0), added);

            int emptyLines = position.RowIndex == 0 ? 0 : position.EmptyLinesAbove;
            SetEmptyLinesOfNewRow(order, added, name, emptyLines);
            if (emptyLines > 0 && remaining.Count > 0)
                SetEmptyLines(order, new OverlayRow(remaining), rows[position.RowIndex].EmptyLines - emptyLines);
            return order;
        }

        /// <summary>
        /// Shows a hidden entry where the profile keeps it: in the row of its group name, or as a row of
        /// its own without empty lines above.
        /// </summary>
        public static List<IOverlayEntry> ShowEntry(IReadOnlyList<IOverlayEntry> entries, IOverlayEntry entry)
        {
            var order = entries.ToList();
            if (OverlayRow.IsInOverlay(entry))
                return order;

            var row = string.IsNullOrEmpty(entry.GroupName) || entry.Identifier == OverlayRow.RunHistoryIdentifier ? null
                : OverlayRow.GetRows(entries).FirstOrDefault(candidate => candidate.Name == entry.GroupName && !candidate.IsRunHistory);
            if (row != null)
            {
                int index = order.IndexOf(entry);
                return AddToRow(entries, new[] { entry }, row, row.Entries.Count(value => order.IndexOf(value) < index));
            }

            Show(entry);
            SetEmptyLinesOfNewRow(order, new[] { entry }, entry.GroupName, 0);
            return order;
        }

        /// <summary>Hides values. A row without values is gone, its empty lines go to the next row.</summary>
        public static List<IOverlayEntry> HideEntries(IReadOnlyList<IOverlayEntry> entries, IEnumerable<IOverlayEntry> values)
        {
            var order = entries.ToList();
            var hidden = values.Where(OverlayRow.IsInOverlay).Distinct().ToList();
            TakeFromRows(order, OverlayRow.GetRows(entries), hidden, exceptRow: -1);
            foreach (var entry in hidden)
            {
                if (entry.ShowOnOverlay)
                    entry.ShowOnOverlay = false;
                // A graph left on would stay in the overlay without its value.
                if (entry.ShowGraph)
                    entry.ShowGraph = false;
            }

            return order;
        }

        /// <summary>
        /// Renames a row. The name of another row joins that row, as entries with one group name share a
        /// row. A row of several values keeps them together without a label, too.
        /// </summary>
        public static List<IOverlayEntry> RenameRow(IReadOnlyList<IOverlayEntry> entries, OverlayRow row, string name)
        {
            name ??= string.Empty;
            var order = entries.ToList();
            var rows = OverlayRow.GetRows(entries);
            int index = IndexOf(rows, row);
            if (index < 0 || rows[index].Name == name
                || (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(rows[index].Name)))
                return order;

            row = rows[index];
            if (string.IsNullOrWhiteSpace(name))
                name = row.Entries.Count > 1 ? GetFreeBlankName(entries) : string.Empty;

            var target = name.Length == 0 ? null
                : rows.FirstOrDefault(candidate => candidate != row && candidate.Name == name);
            if (target != null && CanAddToRow(row.Entries, target))
                return AddToRow(entries, row.Entries, target, target.Entries.Count);

            foreach (var entry in row.Entries)
                entry.GroupName = name;
            // Hidden entries may have the new name already; a profile is loaded with the largest number
            // of empty lines of a group.
            SetEmptyLines(order, name, row.EmptyLines);
            return order;
        }

        /// <summary>
        /// Sets the empty lines above a row. The number belongs to the group name: every entry with that
        /// name gets it, hidden ones included, because loading a profile takes the largest of them.
        /// </summary>
        public static void SetEmptyLines(IReadOnlyList<IOverlayEntry> entries, OverlayRow row, int count)
        {
            if (string.IsNullOrEmpty(row.Name) || row.IsRunHistory)
            {
                foreach (var entry in row.Entries)
                    SetEmptyLines(entry, count);
                return;
            }

            SetEmptyLines(entries, row.Name, count);
        }

        public static bool CanAddToRow(IEnumerable<IOverlayEntry> values, OverlayRow target)
            => !target.IsRunHistory && values.All(value => value.Identifier != OverlayRow.RunHistoryIdentifier);

        private static void SetEmptyLines(IReadOnlyList<IOverlayEntry> entries, string name, int count)
        {
            if (string.IsNullOrEmpty(name))
                return;
            foreach (var entry in entries.Where(entry => entry.GroupName == name))
                SetEmptyLines(entry, count);
        }

        private static void SetEmptyLinesOfNewRow(IReadOnlyList<IOverlayEntry> entries, IReadOnlyList<IOverlayEntry> added,
            string name, int count)
        {
            foreach (var entry in added)
                SetEmptyLines(entry, count);
            SetEmptyLines(entries, name, count);
        }

        // The setters clear a pending format change when the value stays the same, so they are only
        // called with a new one.
        private static void SetEmptyLines(IOverlayEntry entry, int count)
        {
            if (entry.GroupSeparators != Math.Max(0, count))
                entry.GroupSeparators = Math.Max(0, count);
        }

        private static void CopyLabelStyle(IOverlayEntry source, IOverlayEntry target)
        {
            if (target.GroupColor != source.GroupColor)
                target.GroupColor = source.GroupColor;
            if (target.GroupFontSize != source.GroupFontSize)
                target.GroupFontSize = source.GroupFontSize;
        }

        private static void Show(IOverlayEntry entry)
        {
            if (!OverlayRow.IsInOverlay(entry))
                entry.ShowOnOverlay = true;
        }

        /// <summary>
        /// Prepares the rows that lose the given values: a row that keeps some stays where it begins now,
        /// one that keeps none hands its empty lines to the next row.
        /// </summary>
        private static void TakeFromRows(List<IOverlayEntry> order, IReadOnlyList<OverlayRow> rows,
            IReadOnlyCollection<IOverlayEntry> values, int exceptRow)
        {
            var gone = Enumerable.Range(0, rows.Count)
                .Where(i => i != exceptRow && rows[i].Entries.All(values.Contains)).ToHashSet();
            var emptyLines = rows.Select(row => row.EmptyLines).ToArray();
            bool first = true;
            int carried = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (gone.Contains(i))
                {
                    carried = Math.Max(carried, emptyLines[i]);
                    SetEmptyLines(order, rows[i], 0);
                    continue;
                }

                if (first && i > 0)
                    SetEmptyLines(order, rows[i], 0);
                else if (!first && carried > emptyLines[i])
                    SetEmptyLines(order, rows[i], carried);
                first = false;
                carried = 0;

                if (i != exceptRow && values.Contains(rows[i].Entries[0]))
                    Gather(order, rows[i].Entries[0], rows[i].Entries.Except(values).ToList());
            }
        }

        private static void HandOverEmptyLines(List<IOverlayEntry> order, IReadOnlyList<OverlayRow> rows, int source)
        {
            if (source + 1 >= rows.Count)
                return;
            SetEmptyLines(order, rows[source + 1],
                source == 0 ? 0 : Math.Max(rows[source].EmptyLines, rows[source + 1].EmptyLines));
        }

        // Puts values in front of the row at the position, or behind everything that is shown.
        private static void InsertAt(List<IOverlayEntry> order, IReadOnlyList<OverlayRow> rows, OverlayRowPosition position,
            IReadOnlyList<IOverlayEntry> values)
        {
            var target = rows.Skip(position.RowIndex).SelectMany(row => row.Entries).FirstOrDefault(entry => !values.Contains(entry));
            if (target != null)
            {
                if (position.RowIndex > 0 && position.EmptyLinesAbove > 0)
                    SetEmptyLines(order, rows[position.RowIndex], rows[position.RowIndex].EmptyLines - position.EmptyLinesAbove);
                InsertBefore(order, target, values);
                return;
            }

            // The first value of an empty overlay stays where the profile keeps it.
            var last = order.LastOrDefault(entry => OverlayRow.IsInOverlay(entry) && !values.Contains(entry));
            if (last == null)
                return;
            order.RemoveAll(values.Contains);
            order.InsertRange(order.IndexOf(last) + 1, values);
        }

        private static void InsertBefore(List<IOverlayEntry> order, IOverlayEntry target, IReadOnlyList<IOverlayEntry> values)
        {
            order.RemoveAll(values.Contains);
            order.InsertRange(order.IndexOf(target), values);
        }

        // Puts the values of a row next to each other, at the place of the entry the row begins with.
        private static void Gather(List<IOverlayEntry> order, IOverlayEntry place, IReadOnlyList<IOverlayEntry> values)
        {
            int index = order.IndexOf(place);
            index -= order.Take(index).Count(values.Contains);
            order.RemoveAll(values.Contains);
            order.InsertRange(index, values);
        }

        private static int IndexOf(IReadOnlyList<OverlayRow> rows, OverlayRow row)
        {
            for (int i = 0; row != null && i < rows.Count; i++)
            {
                if (rows[i].Entries.Contains(row.Entries[0]))
                    return i;
            }

            return -1;
        }

        private static OverlayRowPosition Clamp(IReadOnlyList<OverlayRow> rows, OverlayRowPosition position)
        {
            int index = Math.Clamp(position.RowIndex, 0, rows.Count);
            return new OverlayRowPosition(index,
                index == rows.Count ? 0 : Math.Clamp(position.EmptyLinesAbove, 0, rows[index].EmptyLines));
        }

        private static string GetFreeName(IReadOnlyList<IOverlayEntry> entries, IReadOnlyList<IOverlayEntry> added)
        {
            string description = string.IsNullOrWhiteSpace(added[0].Description) ? added[0].Identifier : added[0].Description;
            var used = entries.Except(added).Select(entry => entry.GroupName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // "CPU Package (°C)" becomes "CPU Package", with its unit only while that name is taken.
            int unit = description.LastIndexOf(" (", StringComparison.Ordinal);
            if (unit > 0 && description.EndsWith(')') && !used.Contains(description[..unit]))
                return description[..unit];
            if (!used.Contains(description))
                return description;
            return Enumerable.Range(2, entries.Count + 1).Select(number => $"{description} {number}").First(name => !used.Contains(name));
        }

        private static string GetFreeBlankName(IReadOnlyList<IOverlayEntry> entries)
        {
            var used = entries.Select(entry => entry.GroupName).ToHashSet(StringComparer.Ordinal);
            return Enumerable.Range(1, entries.Count + 1).Select(count => new string(' ', count)).First(name => !used.Contains(name));
        }
    }
}
