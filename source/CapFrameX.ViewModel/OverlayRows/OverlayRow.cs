using CapFrameX.Contracts.Overlay;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CapFrameX.ViewModel.OverlayRows
{
    /// <summary>
    /// A row of the overlay as the renderers draw it: the shown entries with the same group name, at
    /// the place of the first one, below <see cref="EmptyLines"/> empty lines.
    /// </summary>
    internal sealed class OverlayRow
    {
        /// <summary>
        /// The run history takes one line per run, each with a label of its own, so it never shares a row.
        /// </summary>
        internal const string RunHistoryIdentifier = "RunHistory";

        public OverlayRow(IReadOnlyList<IOverlayEntry> entries)
        {
            Entries = entries ?? throw new ArgumentNullException(nameof(entries));
            Head = entries.FirstOrDefault(entry => entry.ShowOnOverlay) ?? entries[0];
            EmptyLines = Math.Max(0, entries.Max(entry => entry.GroupSeparators));
        }

        public IReadOnlyList<IOverlayEntry> Entries { get; }

        /// <summary>The entry the renderers take the label with its color and size from.</summary>
        public IOverlayEntry Head { get; }

        public string Name => Head.GroupName ?? string.Empty;

        public int EmptyLines { get; }

        public bool IsRunHistory => Entries.Any(entry => entry.Identifier == RunHistoryIdentifier);

        /// <summary>
        /// Whether the profile shows the entry: as a value, or as a graph without its value. The
        /// current renderer may still not support it (<see cref="IOverlayEntry.IsEntryEnabled"/>).
        /// </summary>
        public static bool IsInOverlay(IOverlayEntry entry)
            => entry.ShowOnOverlay || (entry.ShowGraph && entry.ShowGraphIsEnabled);

        /// <summary>
        /// The rows of a profile. Entries merge by their exact group name; an empty name never
        /// merges, one of spaces does (classic-rows.md).
        /// </summary>
        public static IReadOnlyList<OverlayRow> GetRows(IEnumerable<IOverlayEntry> entries)
        {
            var rows = new List<List<IOverlayEntry>>();
            var byName = new Dictionary<string, List<IOverlayEntry>>(StringComparer.Ordinal);
            foreach (var entry in entries.Where(entry => entry != null && IsInOverlay(entry)))
            {
                bool merges = !string.IsNullOrEmpty(entry.GroupName) && entry.Identifier != RunHistoryIdentifier;
                if (merges && byName.TryGetValue(entry.GroupName, out var row))
                {
                    row.Add(entry);
                    continue;
                }

                row = new List<IOverlayEntry> { entry };
                rows.Add(row);
                if (merges)
                    byName.Add(entry.GroupName, row);
            }

            return rows.Select(row => new OverlayRow(row)).ToList();
        }
    }

    /// <summary>
    /// A place between rows: in front of the row with the index <see cref="RowIndex"/> (the number of
    /// rows for the end), with <see cref="EmptyLinesAbove"/> of that row's empty lines staying above.
    /// </summary>
    internal readonly record struct OverlayRowPosition(int RowIndex, int EmptyLinesAbove)
    {
        /// <summary>The place an insert index means in the list that shows empty lines as items.</summary>
        public static OverlayRowPosition FromListIndex(IReadOnlyList<OverlayRow> rows, int listIndex)
        {
            int start = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (listIndex <= start + rows[i].EmptyLines)
                    return new OverlayRowPosition(i, Math.Max(0, listIndex - start));
                start += rows[i].EmptyLines + 1;
            }

            return new OverlayRowPosition(rows.Count, 0);
        }
    }
}
