using System;
using System.Collections.Generic;
using System.Linq;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Overlay;
using CapFrameX.ViewModel.OverlayRows;

namespace CapFrameX.Test.ViewModel.OverlayRows
{
    /// <summary>
    /// Short notation for overlay profiles: "A:a1 a2, _, B:b1, (A:h)" is a row A with two values, an empty
    /// line, a row B, and a hidden entry with the group name A. An identifier listed again continues its row.
    /// </summary>
    internal static class OverlayRowProfile
    {
        public static List<IOverlayEntry> Parse(string text)
        {
            var entries = new List<IOverlayEntry>();
            int emptyLines = 0;
            foreach (string part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (part == "_")
                {
                    emptyLines++;
                    continue;
                }

                bool shown = !part.StartsWith('(');
                string[] nameAndValues = part.Trim('(', ')').Split(':');
                foreach (string identifier in nameAndValues[1].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    entries.Add(Create(identifier, nameAndValues[0], shown, shown ? emptyLines : 0));
                if (shown)
                    emptyLines = 0;
            }

            // A group has one number of empty lines, as after loading a profile.
            foreach (var group in entries.Where(entry => entry.GroupName.Length > 0).GroupBy(entry => entry.GroupName))
            {
                int count = group.Max(entry => entry.GroupSeparators);
                foreach (var entry in group)
                    entry.GroupSeparators = count;
            }

            return entries;
        }

        public static OverlayEntryWrapper Create(string identifier, string groupName, bool shown = true, int emptyLines = 0)
            => new(identifier)
            {
                Description = identifier,
                GroupName = groupName,
                ShowOnOverlay = shown,
                ShowOnOverlayIsEnabled = true,
                ShowGraphIsEnabled = true,
                GroupSeparators = emptyLines,
                GroupColor = "FF" + (identifier.GetHashCode() & 0xFFFFFF).ToString("X6"),
                IsNumeric = true
            };

        /// <summary>The rows and empty lines as the list shows them, in the notation of <see cref="Parse"/>.</summary>
        public static string Rows(IEnumerable<IOverlayEntry> entries)
            => string.Join(", ", OverlayRow.GetRows(entries).SelectMany(row => Enumerable.Repeat("_", row.EmptyLines)
                .Append(row.Name + ":" + string.Join(" ", row.Entries.Select(entry => entry.Identifier)))));

        public static OverlayRow Row(IEnumerable<IOverlayEntry> entries, string name)
            => OverlayRow.GetRows(entries).Single(row => row.Name == name);

        public static IOverlayEntry Entry(IEnumerable<IOverlayEntry> entries, string identifier)
            => entries.Single(entry => entry.Identifier == identifier);

        public static string Order(IEnumerable<IOverlayEntry> entries) => string.Join(" ", entries.Select(entry => entry.Identifier));
    }
}
