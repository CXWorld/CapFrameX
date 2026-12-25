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
    /// Empty lines behave like rows of their own that stay where they are; only the user adds or removes
    /// them, with the arrows of a row or the x of an empty line. A row that moves away or is removed leaves
    /// its empty lines behind and takes along none; where it is dropped decides which ones are above it
    /// there. Their number changes in one case only: no row is left to store the ones below the last row.
    /// </para>
    /// </summary>
    internal static class OverlayRowOperations
    {
        /// <summary>
        /// Moves rows to an index of the list with empty lines (<see cref="OverlayRow.GetLines"/>). They
        /// arrive one below the other in their order, also when they were apart.
        /// </summary>
        public static List<IOverlayEntry> MoveRows(IReadOnlyList<IOverlayEntry> entries, IEnumerable<OverlayRow> moved, int listIndex)
        {
            var order = entries.ToList();
            var rows = OverlayRow.GetRows(entries);
            var selected = moved.Select(row => IndexOf(rows, row)).Where(index => index >= 0).Distinct().Order()
                .Select(index => rows[index]).ToList();
            if (selected.Count == 0)
                return order;

            var lines = OverlayRow.GetLines(rows);
            listIndex = Math.Clamp(listIndex, 0, lines.Count);
            listIndex -= lines.Take(listIndex).Count(selected.Contains);
            lines.RemoveAll(selected.Contains);
            lines.InsertRange(listIndex, selected);
            Place(order, rows, lines, selected);
            SetLines(order, lines);
            return order;
        }

        /// <summary>
        /// Moves the block of a row. Between two blocks the blocks change their order and the gaps stay
        /// as they are, first gap, second gap and so on: moved as single rows, the block would stick to
        /// its new neighbour and leave its gap where it was. Inside another block its rows join that one.
        /// </summary>
        public static List<IOverlayEntry> MoveBlock(IReadOnlyList<IOverlayEntry> entries, OverlayRow member, int listIndex)
        {
            var order = entries.ToList();
            var rows = OverlayRow.GetRows(entries);
            int row = IndexOf(rows, member);
            if (row < 0)
                return order;

            var blocks = OverlayRow.GetBlocks(rows);
            var block = blocks.Single(candidate => candidate.Contains(rows[row]));
            var lines = OverlayRow.GetLines(rows);
            listIndex = Math.Clamp(listIndex, 0, lines.Count);
            if (listIndex > 0 && listIndex < lines.Count && lines[listIndex - 1] != null && lines[listIndex] != null)
                return block.Contains(lines[listIndex]) ? order : MoveRows(entries, block, listIndex);

            int source = blocks.IndexOf(block);
            int target = blocks.Count(candidate => lines.IndexOf(candidate[0]) < listIndex);
            if (target == source || target == source + 1)
                return order;

            var gaps = blocks.Select(candidate => candidate[0].EmptyLines).ToList();
            blocks.RemoveAt(source);
            blocks.Insert(target > source ? target - 1 : target, block);
            lines = blocks.SelectMany((candidate, i) => Enumerable.Repeat<OverlayRow>(null, gaps[i]).Concat(candidate)).ToList();
            Place(order, rows, lines, block);
            SetLines(order, lines);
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

            var lines = TakeOut(order, rows, added, target);
            foreach (var entry in added)
            {
                Show(entry);
                if (entry.GroupName != name)
                    entry.GroupName = name;
                CopyLabelStyle(target.Head, entry);
            }

            Gather(order, target.Entries[0], sequence);
            SetLines(order, lines);
            return order;
        }

        /// <summary>
        /// Gives the values a row of their own at an index of the list with empty lines. Hidden values are
        /// shown. A name that is taken by the values left behind or by another row is replaced by a free one.
        /// </summary>
        public static List<IOverlayEntry> AddAsRow(IReadOnlyList<IOverlayEntry> entries, IReadOnlyList<IOverlayEntry> values, int listIndex)
        {
            var rows = OverlayRow.GetRows(entries);
            var added = values.Distinct().ToList();
            if (added.Count == 0)
                return entries.ToList();

            var whole = rows.FirstOrDefault(row => row.Entries.Count == added.Count && row.Entries.All(added.Contains));
            if (whole != null)
                return MoveRows(entries, new[] { whole }, listIndex);

            var order = entries.ToList();
            string name = added[0].GroupName ?? string.Empty;
            bool taken = rows.SelectMany(row => row.Entries).Except(added)
                .Any(entry => !string.IsNullOrEmpty(name) && entry.GroupName == name);
            if (taken || (name.Length == 0 && added.Count > 1))
                name = name.Length == 0 ? GetFreeBlankName(entries) : GetFreeName(entries, added);

            var former = OverlayRow.GetLines(rows);
            listIndex = Math.Clamp(listIndex, 0, former.Count);
            listIndex -= former.Take(listIndex).Count(row => row != null && row.Entries.All(added.Contains));
            var lines = TakeOut(order, rows, added, target: null);
            var remaining = lines.OfType<OverlayRow>().ToList();
            foreach (var entry in added)
            {
                Show(entry);
                if (entry.GroupName != name)
                    entry.GroupName = name;
                CopyLabelStyle(added[0], entry);
            }

            var created = new OverlayRow(added);
            lines.Insert(listIndex, created);
            Place(order, remaining, lines, new[] { created });
            SetLines(order, lines);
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
            SetEmptyLines(order, new OverlayRow(new[] { entry }), 0);
            return order;
        }

        /// <summary>Hides values. A row without values is gone, its empty lines stay where they are.</summary>
        public static List<IOverlayEntry> HideEntries(IReadOnlyList<IOverlayEntry> entries, IEnumerable<IOverlayEntry> values)
        {
            var order = entries.ToList();
            var hidden = values.Where(OverlayRow.IsInOverlay).Distinct().ToList();
            var lines = TakeOut(order, OverlayRow.GetRows(entries), hidden, target: null);
            foreach (var entry in hidden)
            {
                if (entry.ShowOnOverlay)
                    entry.ShowOnOverlay = false;
                // A graph left on would stay in the overlay without its value.
                if (entry.ShowGraph)
                    entry.ShowGraph = false;
            }

            SetLines(order, lines);
            return order;
        }

        /// <summary>
        /// Renames a row. The name of another row joins that row, as entries with one group name share a
        /// row. A row without a label gets a name of spaces of its own: it keeps several values together,
        /// and RTSS would draw all rows with an empty name in one line.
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
                name = GetFreeBlankName(entries);

            var target = rows.FirstOrDefault(candidate => candidate != row && candidate.Name == name);
            if (target != null && CanAddToRow(row.Entries, target))
                return AddToRow(entries, row.Entries, target, target.Entries.Count);

            foreach (var entry in row.Entries)
                entry.GroupName = name;
            // Hidden entries may have the new name already; a profile is loaded with the largest number
            // of empty lines of a group.
            SetEmptyLines(order, row, row.EmptyLines);
            return order;
        }

        /// <summary>
        /// Sets the empty lines above a row. The number belongs to the group name: every entry with that
        /// name gets it, hidden ones included, because loading a profile takes the largest of them.
        /// </summary>
        public static void SetEmptyLines(IReadOnlyList<IOverlayEntry> entries, OverlayRow row, int count)
        {
            bool isGroup = !string.IsNullOrEmpty(row.Name) && !row.IsRunHistory;
            // The setter clears a pending format change when the value stays the same.
            foreach (var entry in entries.Where(entry => row.Entries.Contains(entry) || (isGroup && entry.GroupName == row.Name))
                .Where(entry => entry.GroupSeparators != count).ToList())
                entry.GroupSeparators = Math.Max(0, count);
        }

        public static bool CanAddToRow(IEnumerable<IOverlayEntry> values, OverlayRow target)
            => !target.IsRunHistory && values.All(value => value.Identifier != OverlayRow.RunHistoryIdentifier);

        // Stores the empty lines of the list in the rows below them.
        private static void SetLines(IReadOnlyList<IOverlayEntry> order, IEnumerable<OverlayRow> lines)
        {
            int emptyLines = 0;
            foreach (var row in lines)
            {
                if (row == null)
                {
                    emptyLines++;
                    continue;
                }

                SetEmptyLines(order, row, emptyLines);
                emptyLines = 0;
            }
        }

        /// <summary>
        /// The lines without the given values. A row that keeps some stays where it begins now, one that
        /// keeps none is gone and leaves its empty lines. The target of the values stays as it is.
        /// </summary>
        private static List<OverlayRow> TakeOut(List<IOverlayEntry> order, IReadOnlyList<OverlayRow> rows,
            IReadOnlyCollection<IOverlayEntry> values, OverlayRow target)
        {
            var lines = OverlayRow.GetLines(rows);
            foreach (var row in rows.Where(row => row != target && row.Entries.Any(values.Contains)))
            {
                int index = lines.IndexOf(row);
                var remaining = row.Entries.Except(values).ToList();
                if (remaining.Count == 0)
                {
                    // Nor may a hidden entry of the group bring them back later.
                    SetEmptyLines(order, row, 0);
                    lines.RemoveAt(index);
                    continue;
                }

                if (values.Contains(row.Entries[0]))
                    Gather(order, row.Entries[0], remaining);
                lines[index] = new OverlayRow(remaining);
            }

            return lines;
        }

        // Puts the entries of moved rows in front of the row that follows them in the new lines, or behind
        // everything that is shown. The others, and with them the hidden entries, keep their places.
        private static void Place(List<IOverlayEntry> order, IReadOnlyList<OverlayRow> former, IReadOnlyList<OverlayRow> lines,
            IReadOnlyCollection<OverlayRow> moved)
        {
            var rows = lines.OfType<OverlayRow>().ToList();
            if (rows.SequenceEqual(former))
                return;

            var values = moved.SelectMany(row => row.Entries).ToList();
            var next = rows.SkipWhile(row => !moved.Contains(row)).FirstOrDefault(row => !moved.Contains(row));
            var last = next != null ? null : rows.Where(row => !moved.Contains(row)).SelectMany(row => row.Entries)
                .OrderBy(order.IndexOf).LastOrDefault();
            // The first value of an empty overlay stays where the profile keeps it.
            if (next == null && last == null)
                return;
            order.RemoveAll(values.Contains);
            order.InsertRange(next != null ? order.IndexOf(next.Entries[0]) : order.IndexOf(last) + 1, values);
        }

        // Puts the values of a row next to each other, at the place of the entry the row begins with.
        private static void Gather(List<IOverlayEntry> order, IOverlayEntry place, IReadOnlyList<IOverlayEntry> values)
        {
            int index = order.IndexOf(place);
            index -= order.Take(index).Count(values.Contains);
            order.RemoveAll(values.Contains);
            order.InsertRange(index, values);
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

        // Rows are read anew for every edit, so the same row is another object.
        private static int IndexOf(IReadOnlyList<OverlayRow> rows, OverlayRow row)
        {
            for (int i = 0; row != null && i < rows.Count; i++)
            {
                if (rows[i].Entries.Contains(row.Entries[0]))
                    return i;
            }

            return -1;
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
