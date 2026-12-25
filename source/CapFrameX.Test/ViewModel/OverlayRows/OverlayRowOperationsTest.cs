using System;
using System.Collections.Generic;
using System.Linq;
using CapFrameX.Contracts.Overlay;
using CapFrameX.ViewModel.OverlayRows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static CapFrameX.Test.ViewModel.OverlayRows.OverlayRowProfile;

namespace CapFrameX.Test.ViewModel.OverlayRows
{
    /// <summary>
    /// The row list of the overlay page edits rows and empty lines, the profile stores entries with a
    /// group name, a number of separators and an order.
    /// </summary>
    [TestClass]
    public class OverlayRowOperationsTest
    {
        [TestMethod]
        public void Rows_MergeByGroupNameAtTheirFirstEntry()
        {
            var entries = Parse("A:a1, B:b1, A:a2, (C:hidden), _, D:d1");

            Assert.AreEqual("A:a1 a2, B:b1, _, D:d1", Rows(entries));
        }

        [TestMethod]
        public void Rows_WithoutAGroupNameStaySeparate_ANameOfSpacesMerges()
        {
            var entries = new List<IOverlayEntry> { Create("a", ""), Create("b", ""), Create("c", " "), Create("d", " ") };

            CollectionAssert.AreEqual(new[] { "a", "b", "c d" },
                OverlayRow.GetRows(entries).Select(row => Order(row.Entries)).ToArray());
        }

        [TestMethod]
        public void Rows_KeepAGraphWithoutItsValue()
        {
            var entries = Parse("A:a1, B:b1");
            entries[1].ShowOnOverlay = false;
            Assert.AreEqual("A:a1", Rows(entries));

            entries[1].ShowGraph = true;
            Assert.AreEqual("A:a1, B:b1", Rows(entries));

            entries[1].ShowGraphIsEnabled = false;
            Assert.AreEqual("A:a1", Rows(entries), "an entry that cannot draw a graph leaves nothing");
        }

        // Index in the list with empty lines as items -> row index and empty lines that stay above.
        [TestMethod]
        [DataRow(0, 0, 0)]
        [DataRow(1, 1, 0)] // directly below A
        [DataRow(2, 1, 1)]
        [DataRow(3, 1, 2)] // directly above B
        [DataRow(4, 2, 0)]
        [DataRow(5, 3, 0)]
        [DataRow(99, 3, 0)]
        public void Position_CountsEmptyLines(int listIndex, int row, int above)
        {
            var rows = OverlayRow.GetRows(Parse("A:a, _, _, B:b, C:c"));

            Assert.AreEqual(new OverlayRowPosition(row, above), OverlayRowPosition.FromListIndex(rows, listIndex));
        }

        // The position is an index in the list with empty lines as items, as a drop reports it.
        [TestMethod]
        [DataRow("A:a, B:b, C:c", "A", 3, "B:b, C:c, A:a")]
        [DataRow("A:a, B:b, C:c", "C", 0, "C:c, A:a, B:b")]
        [DataRow("A:a, B:b, C:c", "B", 1, "A:a, B:b, C:c", DisplayName = "in front of itself")]
        [DataRow("A:a, B:b, C:c", "B", 2, "A:a, B:b, C:c", DisplayName = "behind itself")]
        [DataRow("A:a, _, B:b, C:c, D:d", "B", 4, "A:a, _, C:c, B:b, D:d", DisplayName = "the empty line stays")]
        [DataRow("A:a, _, B:b, _, C:c, D:d", "B", 6, "A:a, _, C:c, D:d, B:b", DisplayName = "two gaps become one")]
        [DataRow("A:a, _, B:b, _, _, C:c, D:d", "B", 7, "A:a, _, _, C:c, D:d, B:b", DisplayName = "the larger gap counts")]
        [DataRow("A:a, _, B:b, C:c", "B", 1, "A:a, B:b, _, C:c", DisplayName = "above its own empty line")]
        [DataRow("A:a, _, B:b, _, C:c", "B", 1, "A:a, B:b, _, C:c", DisplayName = "above its own empty line, next to another")]
        [DataRow("A:a, B:b, _, C:c", "B", 3, "A:a, _, B:b, C:c", DisplayName = "below the next empty line")]
        [DataRow("A:a, _, _, B:b, C:c", "C", 2, "A:a, _, C:c, _, B:b", DisplayName = "between two empty lines")]
        [DataRow("A:a, _, B:b, C:c", "C", 1, "A:a, C:c, _, B:b", DisplayName = "above an empty line")]
        [DataRow("A:a, _, B:b, C:c", "C", 2, "A:a, _, C:c, B:b", DisplayName = "below an empty line")]
        [DataRow("A:a, _, B:b, C:c", "A", 4, "B:b, C:c, A:a", DisplayName = "no empty line at the top")]
        [DataRow("A:a, B:b, _, C:c", "C", 0, "C:c, A:a, B:b", DisplayName = "no empty line at the bottom")]
        [DataRow("A:a1 a2, B:b, A:a3", "B", 0, "B:b, A:a1 a2 a3")]
        [DataRow("A:a1, B:b, A:a2, C:c", "A", 3, "B:b, C:c, A:a1 a2", DisplayName = "a scattered row moves as one")]
        public void MoveRow(string profile, string name, int listIndex, string expected)
        {
            var entries = Parse(profile);

            var order = OverlayRowOperations.MoveRow(entries, Row(entries, name),
                OverlayRowPosition.FromListIndex(OverlayRow.GetRows(entries), listIndex));

            Assert.AreEqual(expected, Rows(order));
            CollectionAssert.AreEquivalent(entries, order);
        }

        [TestMethod]
        public void MoveRow_LeavesHiddenEntriesAndTheirSettingsAlone()
        {
            var entries = Parse("A:a, (X:h1), B:b, (Y:h2), C:c");
            Entry(entries, "h1").Color = "FF123456";
            Entry(entries, "h2").GroupSeparators = 2;

            var order = OverlayRowOperations.MoveRow(entries, Row(entries, "A"), new OverlayRowPosition(3, 0));

            Assert.AreEqual("h1 b h2 c a", Order(order));
            Assert.AreEqual("FF123456", Entry(order, "h1").Color);
            Assert.AreEqual(2, Entry(order, "h2").GroupSeparators);
            Assert.IsFalse(Entry(order, "h2").ShowOnOverlay);
        }

        [TestMethod]
        [DataRow("A:a1, B:b1 b2, C:c", "a1", "B", 2, "B:b1 b2 a1, C:c")]
        [DataRow("A:a1, B:b1 b2, C:c", "a1", "B", 0, "B:a1 b1 b2, C:c")]
        [DataRow("A:a1, B:b1 b2, C:c", "a1", "B", 1, "B:b1 a1 b2, C:c")]
        [DataRow("A:a1 a2, B:b1", "a2", "B", 1, "A:a1, B:b1 a2")]
        [DataRow("A:a1 a2, B:b1, A:a3", "a1", "B", 1, "A:a2 a3, B:b1 a1", DisplayName = "a row stays when its first value leaves")]
        [DataRow("A:a1, B:b1, A:a2", "a1", "B", 1, "A:a2, B:b1 a1", DisplayName = "a scattered row stays, too")]
        [DataRow("A:a1, _, B:b1, C:c", "b1", "C", 1, "A:a1, _, C:c b1", DisplayName = "a joined row leaves its empty line")]
        [DataRow("A:a1, _, B:b1, _, _, C:c", "b1", "C", 1, "A:a1, _, _, C:c b1", DisplayName = "the larger gap counts")]
        [DataRow("A:a1, _, B:b1", "a1", "B", 1, "B:b1 a1", DisplayName = "no empty line at the top")]
        [DataRow("A:a1 a2 a3", "a3", "A", 0, "A:a3 a1 a2", DisplayName = "values change places")]
        [DataRow("A:a1 a2 a3", "a1", "A", 3, "A:a2 a3 a1", DisplayName = "values change places to the end")]
        [DataRow("A:a1, B:b1, A:a2", "a1", "A", 2, "A:a2 a1, B:b1", DisplayName = "the first of a scattered row to its end")]
        [DataRow("A:a1, (A:h), B:b1", "h", "B", 1, "A:a1, B:b1 h", DisplayName = "a hidden value is shown")]
        public void AddToRow(string profile, string value, string target, int index, string expected)
        {
            var entries = Parse(profile);

            var order = OverlayRowOperations.AddToRow(entries, new[] { Entry(entries, value) }, Row(entries, target), index);

            Assert.AreEqual(expected, Rows(order));
            CollectionAssert.AreEquivalent(entries, order);
        }

        [TestMethod]
        public void AddToRow_TakesOverTheLabelStyle_ButKeepsTheFormatOfTheValue()
        {
            // RTSS merges by the formatted name: another color or size would make a second row.
            var entries = Parse("A:a, _, B:b");
            var value = Entry(entries, "a");
            var target = Entry(entries, "b");
            value.Color = "FF00FF00";
            value.UpperLimitValue = "85";
            target.GroupFontSize = 80;

            OverlayRowOperations.AddToRow(entries, new[] { value }, Row(entries, "B"), 1);

            Assert.AreEqual("B", value.GroupName);
            Assert.AreEqual(target.GroupColor, value.GroupColor);
            Assert.AreEqual(80, value.GroupFontSize);
            Assert.AreEqual(target.GroupSeparators, value.GroupSeparators);
            Assert.AreEqual("FF00FF00", value.Color);
            Assert.AreEqual("85", value.UpperLimitValue);
        }

        [TestMethod]
        public void AddToRow_WithoutALabel_KeepsTheValuesTogether()
        {
            var entries = new List<IOverlayEntry> { Create("a", ""), Create("b", ""), Create("c", " ") };

            var order = OverlayRowOperations.AddToRow(entries, new[] { entries[1] }, OverlayRow.GetRows(entries)[0], 1);

            var rows = OverlayRow.GetRows(order);
            CollectionAssert.AreEqual(new[] { "a b", "c" }, rows.Select(row => Order(row.Entries)).ToArray());
            Assert.IsTrue(string.IsNullOrWhiteSpace(rows[0].Name), "the row still has no label");
        }

        [TestMethod]
        public void AddToRow_RefusesTheRunHistory()
        {
            // Its runs are rows with labels of their own.
            var entries = Parse("A:a, B:RunHistory");

            OverlayRowOperations.AddToRow(entries, new[] { entries[1] }, Row(entries, "A"), 1);
            OverlayRowOperations.AddToRow(entries, new[] { entries[0] }, Row(entries, "B"), 1);

            Assert.AreEqual("A:a, B:RunHistory", Rows(entries));
        }

        [TestMethod]
        [DataRow("A:a1 a2, B:b", "a2", 2, "A:a1, B:b, a2:a2")]
        [DataRow("A:a1 a2, B:b", "a2", 0, "a2:a2, A:a1, B:b")]
        [DataRow("A:a1 a2, B:b", "a1", 0, "a1:a1, A:a2, B:b", DisplayName = "the first value in front of its row")]
        [DataRow("A:a1 a2, B:b", "a1", 1, "A:a2, a1:a1, B:b", DisplayName = "the first value behind its row")]
        [DataRow("A:a1 a2, _, B:b", "a2", 2, "A:a1, _, a2:a2, B:b", DisplayName = "below an empty line")]
        [DataRow("A:a1 a2, _, B:b", "a2", 1, "A:a1, a2:a2, _, B:b", DisplayName = "above an empty line")]
        [DataRow("A:a, _, B:b, C:c", "b", 4, "A:a, _, C:c, B:b", DisplayName = "the only value moves its row")]
        [DataRow("A:a, (X:h), B:b", "h", 1, "A:a, X:h, B:b", DisplayName = "a hidden value keeps a free name")]
        [DataRow("A:a, (A:h), B:b", "h", 2, "A:a, B:b, h:h", DisplayName = "a hidden value whose name is taken")]
        public void AddAsRow(string profile, string value, int listIndex, string expected)
        {
            var entries = Parse(profile);

            var order = OverlayRowOperations.AddAsRow(entries, new[] { Entry(entries, value) },
                OverlayRowPosition.FromListIndex(OverlayRow.GetRows(entries), listIndex));

            Assert.AreEqual(expected, Rows(order));
            CollectionAssert.AreEquivalent(entries, order);
        }

        [TestMethod]
        public void AddAsRow_NamesTheRowAfterTheValue()
        {
            var watts = Create("w", "CPU Package");
            var degrees = Create("t", "CPU Package");
            watts.Description = "CPU Package (W)";
            degrees.Description = "CPU Package (°C)";
            var entries = new List<IOverlayEntry> { watts, degrees };

            OverlayRowOperations.AddAsRow(entries, new[] { degrees }, new OverlayRowPosition(1, 0));
            Assert.AreEqual("CPU Package (°C)", degrees.GroupName, "the short name belongs to the row left behind");

            watts.GroupName = "Power";
            degrees.GroupName = "Power";
            OverlayRowOperations.AddAsRow(entries, new[] { degrees }, new OverlayRowPosition(1, 0));
            Assert.AreEqual("CPU Package", degrees.GroupName);
        }

        [TestMethod]
        public void AddAsRow_IntoAnEmptyOverlay()
        {
            var entries = Parse("(A:a), (B:b), (C:c)");

            var order = OverlayRowOperations.AddAsRow(entries, new[] { entries[1] }, new OverlayRowPosition(0, 0));

            Assert.AreEqual("B:b", Rows(order));
            Assert.AreEqual("a b c", Order(order));
        }

        [TestMethod]
        [DataRow("A:a, (X:h), B:b", "h", "A:a, X:h, B:b")]
        [DataRow("A:a, _, B:b, (B:h)", "h", "A:a, _, B:b h", DisplayName = "joins the row of its name")]
        [DataRow("(B:h), A:a, B:b", "h", "A:a, B:h b", DisplayName = "and leaves that row where it is")]
        [DataRow("A:a, (X:h), _, B:b", "h", "A:a, X:h, _, B:b")]
        public void ShowEntry(string profile, string value, string expected)
        {
            var entries = Parse(profile);

            Assert.AreEqual(expected, Rows(OverlayRowOperations.ShowEntry(entries, Entry(entries, value))));
        }

        [TestMethod]
        public void ShowEntry_BringsNoForgottenEmptyLine()
        {
            var entries = Parse("A:a, (X:h), B:b");
            Entry(entries, "h").GroupSeparators = 2;

            Assert.AreEqual("A:a, X:h, B:b", Rows(OverlayRowOperations.ShowEntry(entries, Entry(entries, "h"))));
        }

        [TestMethod]
        [DataRow("A:a, _, B:b, C:c", "b", "A:a, _, C:c", DisplayName = "the empty line stays")]
        [DataRow("A:a, _, B:b, _, _, C:c", "b", "A:a, _, _, C:c", DisplayName = "the larger gap counts")]
        [DataRow("A:a, _, B:b", "b", "A:a", DisplayName = "no empty line at the bottom")]
        [DataRow("A:a, _, B:b", "a", "B:b", DisplayName = "no empty line at the top")]
        [DataRow("A:a, _, B:b1 b2, C:c", "b1", "A:a, _, B:b2, C:c", DisplayName = "the row keeps its other value")]
        [DataRow("A:a1, B:b, A:a2", "a1", "A:a2, B:b", DisplayName = "a scattered row keeps its place")]
        [DataRow("A:a, _, B:b, _, _, C:c, D:d", "b c", "A:a, _, _, D:d", DisplayName = "two rows at once")]
        public void HideEntries(string profile, string values, string expected)
        {
            var entries = Parse(profile);

            var order = OverlayRowOperations.HideEntries(entries, values.Split(' ').Select(value => Entry(entries, value)).ToList());

            Assert.AreEqual(expected, Rows(order));
        }

        [TestMethod]
        public void HideEntries_AlsoSwitchesTheGraphOff()
        {
            var entries = Parse("A:a, B:b");
            entries[1].ShowGraph = true;

            OverlayRowOperations.HideEntries(entries, new[] { entries[1] });

            Assert.AreEqual("A:a", Rows(entries), "the graph alone would stay in the overlay");
        }

        [TestMethod]
        [DataRow("A:a, _, B:b, C:c", "B", "X", "A:a, _, X:b, C:c")]
        [DataRow("A:a, _, B:b, C:c", "B", "C", "A:a, _, C:c b", DisplayName = "the name of another row joins it")]
        [DataRow("A:a, B:b1 b2", "B", "A", "A:a b1 b2")]
        [DataRow("A:a, _, B:b, (X:h)", "B", "X", "A:a, _, X:b")]
        public void RenameRow(string profile, string name, string newName, string expected)
        {
            var entries = Parse(profile);

            Assert.AreEqual(expected, Rows(OverlayRowOperations.RenameRow(entries, Row(entries, name), newName)));
        }

        [TestMethod]
        public void RenameRow_ToNothing_KeepsSeveralValuesInOneRow()
        {
            var entries = Parse("A:a1 a2, B:b");

            var order = OverlayRowOperations.RenameRow(entries, Row(entries, "A"), "");
            order = OverlayRowOperations.RenameRow(order, Row(order, "B"), "  ");

            var rows = OverlayRow.GetRows(order);
            CollectionAssert.AreEqual(new[] { "a1 a2", "b" }, rows.Select(row => Order(row.Entries)).ToArray());
            Assert.IsTrue(rows.All(row => string.IsNullOrWhiteSpace(row.Name)));
        }

        [TestMethod]
        public void SetEmptyLines_CoversHiddenEntriesOfTheGroup()
        {
            // Loading a profile gives every entry of a group the largest number in it.
            var entries = Parse("A:a, _, B:b, (B:h)");

            OverlayRowOperations.SetEmptyLines(entries, Row(entries, "B"), 0);

            Assert.AreEqual(0, entries.Max(entry => entry.GroupSeparators));
        }

        [TestMethod]
        public void RandomEdits_NeverLoseAnEntryOrLeaveAnEmptyLineAtTheTop()
        {
            var random = new Random(20261225);
            var entries = Parse("A:a1 a2, (A:h1), _, B:b, C:c1, _, _, D:d1 d2, (E:h2), C:c2, F:f, (B:h3), _, G:g");
            var all = entries.ToList();
            for (int i = 0; i < 3000; i++)
            {
                var rows = OverlayRow.GetRows(entries);
                int items = rows.Sum(row => row.EmptyLines + 1);
                var value = entries[random.Next(entries.Count)];
                var row = rows.Count == 0 ? null : rows[random.Next(rows.Count)];
                string before = Rows(entries);
                int action = rows.Count < 3 ? 5 : random.Next(6);
                var position = OverlayRowPosition.FromListIndex(rows, random.Next(items + 1));
                int gapsBefore = rows.Sum(candidate => candidate.EmptyLines);
                entries = action switch
                {
                    0 => OverlayRowOperations.MoveRow(entries, row, position),
                    1 => OverlayRowOperations.AddToRow(entries, new[] { value }, row, random.Next(3)),
                    2 => OverlayRowOperations.AddAsRow(entries, new[] { value }, position),
                    3 => OverlayRowOperations.HideEntries(entries, new[] { value }),
                    4 => OverlayRowOperations.RenameRow(entries, row, "ABCDEFGHIJ"[random.Next(10)].ToString()),
                    _ => OverlayRowOperations.ShowEntry(entries, value)
                };

                string message = $"step {i}, action {action}, value {value.Identifier}, row {row?.Name}, {position}: {before} -> {Rows(entries)}";
                var after = OverlayRow.GetRows(entries);
                CollectionAssert.AreEquivalent(all, entries, message);
                Assert.IsTrue(after.Count == 0 || after[0].EmptyLines == 0, message);
                Assert.IsTrue(after.Sum(candidate => candidate.EmptyLines) <= gapsBefore, "an edit added an empty line, " + message);
                foreach (var shown in after)
                    Assert.AreEqual(1, shown.Entries.Select(entry => entry.GroupSeparators).Distinct().Count(), message);
                // Loading takes the largest number of a group, hidden entries included.
                foreach (var shown in after.Where(candidate => candidate.Name.Length > 0))
                    Assert.AreEqual(shown.EmptyLines, entries.Where(entry => entry.GroupName == shown.Name).Max(entry => entry.GroupSeparators), message);
                if (i % 7 == 0 && after.Count > 1)
                    OverlayRowOperations.SetEmptyLines(entries, after[1], random.Next(3));
            }
        }
    }
}
