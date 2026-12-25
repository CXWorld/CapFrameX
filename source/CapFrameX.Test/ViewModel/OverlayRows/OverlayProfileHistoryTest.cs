using System;
using System.Linq;
using CapFrameX.Contracts.Overlay;
using CapFrameX.ViewModel.OverlayRows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static CapFrameX.Test.ViewModel.OverlayRows.OverlayRowProfile;

namespace CapFrameX.Test.ViewModel.OverlayRows
{
    [TestClass]
    public class OverlayProfileHistoryTest
    {
        private static readonly DateTime Start = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);

        [TestMethod]
        public void Restore_BringsBackEverySetting()
        {
            var entries = Parse("A:a, _, B:b, (C:c)");
            var before = OverlayProfileSnapshot.Take(entries);
            foreach (var entry in entries)
            {
                entry.ShowOnOverlay = !entry.ShowOnOverlay;
                entry.ShowGraph = !entry.ShowGraph;
                entry.GroupName += "x";
                entry.GroupSeparators += 1;
                entry.GroupColor = "FF010203";
                entry.GroupFontSize = 77;
                entry.Color = "FF040506";
                entry.ValueFontSize = 66;
                entry.UnitSuperscript = !entry.UnitSuperscript;
                entry.ValueDisplayMode = EOverlayValueDisplayMode.Bar;
                entry.UpperLimitValue = "90";
                entry.LowerLimitValue = "10";
                entry.UpperLimitColor = "FF070809";
                entry.LowerLimitColor = "FF0A0B0C";
            }

            entries.Reverse();
            Assert.IsFalse(before.Equals(OverlayProfileSnapshot.Take(entries)));

            var order = before.Restore(entries);

            Assert.AreEqual("a b c", Order(order));
            Assert.IsTrue(before.Equals(OverlayProfileSnapshot.Take(order)));
        }

        [TestMethod]
        public void Restore_FindsReplacedEntriesAndKeepsNewOnes()
        {
            // A template replaces the entry objects, a connected display adds one.
            var before = OverlayProfileSnapshot.Take(Parse("A:a, B:b, C:c"));
            var entries = Parse("C:c, A:a, (N:new), X:b");

            var order = before.Restore(entries);

            Assert.AreEqual("a new b c", Order(order));
            Assert.AreEqual("A:a, B:b, C:c", Rows(order));
        }

        [TestMethod]
        public void UndoAndRedo_StepThroughTheEdits()
        {
            var entries = Parse("A:a, B:b");
            var history = new OverlayProfileHistory();
            history.Record(OverlayProfileSnapshot.Take(entries), Start);
            entries[0].GroupName = "X";
            history.Record(OverlayProfileSnapshot.Take(entries), Start);
            entries[1].ShowOnOverlay = false;
            history.Record(OverlayProfileSnapshot.Take(entries), Start);
            history.Record(OverlayProfileSnapshot.Take(entries), Start);

            Assert.AreEqual("X:a, B:b", Rows(history.Undo().Restore(entries)));
            Assert.AreEqual("A:a, B:b", Rows(history.Undo().Restore(entries)));
            Assert.IsFalse(history.CanUndo);
            Assert.IsNull(history.Undo());
            Assert.AreEqual("X:a, B:b", Rows(history.Redo().Restore(entries)));
            Assert.IsTrue(history.CanRedo);

            entries[0].GroupName = "Y";
            history.Record(OverlayProfileSnapshot.Take(entries), Start);

            Assert.IsFalse(history.CanRedo, "a new edit ends the redo");
            Assert.AreEqual("X:a, B:b", Rows(history.Undo().Restore(entries)));
        }

        [TestMethod]
        public void DraggingAColor_IsOneStep()
        {
            var entries = Parse("A:a, B:b");
            var history = new OverlayProfileHistory();
            history.Reset(OverlayProfileSnapshot.Take(entries));
            string original = entries[0].Color;
            for (int i = 0; i < 20; i++)
            {
                entries[0].Color = "FF0000" + i.ToString("X2");
                history.Record(OverlayProfileSnapshot.Take(entries), Start.AddMilliseconds(100 * i));
            }

            entries[1].Color = "FF123456";
            history.Record(OverlayProfileSnapshot.Take(entries), Start.AddMilliseconds(2000));
            entries[1].Color = "FF654321";
            history.Record(OverlayProfileSnapshot.Take(entries), Start.AddSeconds(10));

            history.Undo().Restore(entries);
            Assert.AreEqual("FF123456", entries[1].Color, "a later change of the same color is a step of its own");
            history.Undo().Restore(entries);
            Assert.AreEqual("FF000013", entries[0].Color);
            history.Undo().Restore(entries);
            Assert.AreEqual(original, entries[0].Color);
            Assert.IsFalse(history.CanUndo);
        }

        [TestMethod]
        public void AnotherProfile_StartsWithoutSteps()
        {
            var entries = Parse("A:a, B:b");
            var history = new OverlayProfileHistory();
            history.Reset(OverlayProfileSnapshot.Take(entries));
            entries[0].ShowOnOverlay = false;
            history.Record(OverlayProfileSnapshot.Take(entries), Start);

            history.Reset(OverlayProfileSnapshot.Take(Parse("Z:z")));

            Assert.IsFalse(history.CanUndo);
            Assert.IsFalse(history.CanRedo);
        }
    }
}
