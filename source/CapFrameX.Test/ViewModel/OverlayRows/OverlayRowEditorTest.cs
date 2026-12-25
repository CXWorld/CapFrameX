using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Overlay;
using CapFrameX.ViewModel.OverlayRows;
using GongSolutions.Wpf.DragDrop;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using static CapFrameX.Test.ViewModel.OverlayRows.OverlayRowProfile;

namespace CapFrameX.Test.ViewModel.OverlayRows
{
    [STATestClass]
    public class OverlayRowEditorTest
    {
        [TestMethod]
        public void Items_ShowRowsAndEmptyLinesInOrder()
        {
            var editor = Create("A:a1 a2, _, _, B:b, (C:c)");

            Assert.AreEqual("A _ _ B", Items(editor));
            Assert.AreEqual("a1 a2", string.Join(" ", ((OverlayRowItem)editor.Items[0]).Values.Select(value => value.Entry.Identifier)));
            Assert.IsNull(editor.SelectedRow, "nothing is selected until the user picks a row");
        }

        [TestMethod]
        public void Items_HaveANameForScreenReaders()
        {
            // UI Automation takes ToString of an item, which is the name of the class by default.
            var editor = Create("A:a, _, B:b");
            var row = (OverlayRowItem)editor.Items[0];

            Assert.AreEqual(row.Label, row.ToString());
            Assert.AreEqual(row.Values[0].Label, row.Values[0].ToString());
            foreach (object item in editor.Items.Cast<object>().Concat(editor.CatalogItems))
                Assert.IsFalse(item.ToString().Contains("CapFrameX.ViewModel"), item.ToString());
        }

        [TestMethod]
        public void Arrows_AddAndRemoveEmptyLinesAboveTheRow()
        {
            var editor = Create("A:a, B:b, C:c", out var entries);
            var first = (OverlayRowItem)editor.Items[0];
            var row = (OverlayRowItem)editor.Items[1];
            Assert.IsFalse(first.CanAddEmptyLine, "nothing is above the first row");
            Assert.IsFalse(row.CanRemoveEmptyLine);

            editor.AddEmptyLineCommand.Execute(row);
            editor.AddEmptyLineCommand.Execute(row);

            Assert.AreEqual("A _ _ B C", Items(editor));
            Assert.AreEqual(2, entries[1].GroupSeparators);
            Assert.IsTrue(row.CanRemoveEmptyLine);
            Assert.AreSame(row, editor.Items[3], "the row stays the same item, so the list keeps its place");

            editor.RemoveEmptyLineCommand.Execute(row);
            Assert.AreEqual("A _ B C", Items(editor));
            editor.RemoveEmptyLineCommand.Execute(row);
            editor.RemoveEmptyLineCommand.Execute(row);
            Assert.AreEqual("A B C", Items(editor));
            Assert.AreEqual(0, entries[1].GroupSeparators);
        }

        [TestMethod]
        public void AnEmptyLine_IsRemovedByItself()
        {
            var editor = Create("A:a, _, _, B:b, _, C:c");
            Click(editor, "A");
            editor.RemoveSelection();
            Assert.AreEqual("_ _ B _ C", Items(editor));

            editor.RemoveThisEmptyLineCommand.Execute((OverlayEmptyLineItem)editor.Items[1]);
            Assert.AreEqual("_ B _ C", Items(editor));
            editor.RemoveThisEmptyLineCommand.Execute((OverlayEmptyLineItem)editor.Items[2]);
            Assert.AreEqual("_ B C", Items(editor));
            Assert.AreEqual("", Selected(editor), "Delete must not go on with a row the user did not click");

            editor.UndoCommand.Execute();
            Assert.AreEqual("_ B _ C", Items(editor));
        }

        [TestMethod]
        public void SelectingARow_SelectsItsFirstValueAndOpensItsSettings()
        {
            var editor = Create("A:a1 a2, B:b");
            var selected = new List<string>();
            editor.SelectedEntryChanged += entry => selected.Add(entry?.Identifier);
            editor.SelectedPane = 1;

            Click(editor, "A");
            Assert.AreEqual("a1", editor.SelectedValue.Entry.Identifier);
            Assert.AreEqual(0, editor.SelectedPane);

            Click(editor, "A", value: 1);
            Assert.AreEqual("a2", editor.SelectedValue.Entry.Identifier);
            CollectionAssert.AreEqual(new[] { "a1", "a2" }, selected);
            Assert.AreEqual("A", Selected(editor));
        }

        [TestMethod]
        public void Selection_FollowsClicksWithControlAndShift()
        {
            var editor = Create("A:a, _, B:b, C:c, _, D:d, E:e");

            Click(editor, "A");
            Click(editor, "D", control: true);
            Assert.AreEqual("A D", Selected(editor), "rows that are apart");
            Click(editor, "B", control: true);
            Click(editor, "A", control: true);
            Assert.AreEqual("B D", Selected(editor), "a second click takes a row out again");

            Click(editor, "B");
            Click(editor, "D", shift: true);
            Assert.AreEqual("B C D", Selected(editor), "a range, across the empty line");
            Click(editor, "A", shift: true);
            Assert.AreEqual("A B", Selected(editor), "Shift starts at the row clicked last");
            Click(editor, "E", control: true);
            Click(editor, "D", control: true, shift: true);
            Assert.AreEqual("A B D E", Selected(editor), "Control keeps the rest");

            Click(editor, "C");
            Assert.AreEqual("C", Selected(editor));
        }

        [TestMethod]
        public void PressingASelectedRow_KeepsTheSelectionUntilTheButtonComesUp()
        {
            var editor = Create("A:a, B:b, C:c");
            Click(editor, "A");
            Click(editor, "C", control: true);

            editor.Press(Row(editor, "C"));
            Assert.AreEqual("A C", Selected(editor), "otherwise the selection could not be dragged");
            editor.Release();
            Assert.AreEqual("C", Selected(editor));

            Click(editor, "A", control: true);
            editor.Press(Row(editor, "A"));
            editor.BeginDrag(Row(editor, "A"));
            editor.EndDrag();
            editor.Release();
            Assert.AreEqual("A C", Selected(editor), "a drag is no click");
        }

        [TestMethod]
        public void Keyboard_SelectsNeighboursAndRemoves()
        {
            var editor = Create("A:a, _, B:b, C:c, D:d");
            editor.SelectNeighbour(1, extend: false);
            Assert.AreEqual("A", Selected(editor));
            editor.SelectNeighbour(1, extend: false);
            editor.SelectNeighbour(1, extend: true);
            editor.SelectNeighbour(1, extend: true);
            Assert.AreEqual("B C D", Selected(editor));
            editor.SelectNeighbour(-1, extend: true);
            Assert.AreEqual("B C", Selected(editor));

            editor.RemoveSelection();
            Assert.AreEqual("A _ D", Items(editor));
            editor.SelectAll();
            Assert.AreEqual("A D", Selected(editor));
        }

        [TestMethod]
        public void Delete_RemovesTheClickedValueAndSelectsItsNeighbour()
        {
            var editor = Create("A:a1 a2 a3, B:b");
            Click(editor, "A", value: 1);
            Assert.AreEqual("a2", Picked(editor));

            editor.RemoveSelection();
            Assert.AreEqual("A:a1 a3, B:b", Values(editor));
            Assert.AreEqual("a3", Picked(editor));
            editor.RemoveSelection();
            Assert.AreEqual("A:a1, B:b", Values(editor));
            Assert.AreEqual("a1", Picked(editor), "nothing is behind the last value");
            editor.RemoveSelection();
            Assert.AreEqual("B:b", Values(editor), "a row without values is gone");

            editor.UndoCommand.Execute();
            editor.UndoCommand.Execute();
            Assert.AreEqual("A:a1 a3, B:b", Values(editor), "one step for each value");
        }

        [TestMethod]
        public void Delete_RemovesTheRowWhenNoValueWasClicked()
        {
            var editor = Create("A:a1 a2, B:b1 b2, C:c1 c2, D:d1 d2");
            Click(editor, "A");
            Assert.AreEqual("a1", editor.SelectedValue.Entry.Identifier, "the settings on the right need a value");
            Assert.AreEqual("", Picked(editor));
            editor.RemoveSelection();
            Assert.AreEqual("B:b1 b2, C:c1 c2, D:d1 d2", Values(editor));

            Click(editor, "B", value: 1);
            Click(editor, "B");
            Assert.AreEqual("", Picked(editor), "a click on the name means the row again");
            Click(editor, "B", value: 1);
            Click(editor, "C", control: true);
            Assert.AreEqual("", Picked(editor));
            editor.RemoveSelection();
            Assert.AreEqual("D:d1 d2", Values(editor));
        }

        [TestMethod]
        public void KeysAndEditsOfTheRow_PickNoValue()
        {
            var editor = Create("A:a1 a2, B:b1 b2");
            Click(editor, "B", value: 1);
            editor.SelectNeighbour(1, extend: false);
            Assert.AreEqual("", Picked(editor));
            editor.AddEmptyLineCommand.Execute(Row(editor, "B"));
            editor.SelectedRow.Name = "C";
            editor.SelectedValue.GraphMode = 1;
            Assert.AreEqual("", Picked(editor));

            Click(editor, "A", value: 0);
            editor.SelectedRow.Name = "D";
            Assert.AreEqual("a1", Picked(editor), "nor do they take the choice away");
        }

        [TestMethod]
        public void AValueThatIsChosenDroppedOrAdded_IsPicked()
        {
            var editor = Create("A:a1 a2, B:b1, (B:b2)");
            editor.SelectValueCommand.Execute(Row(editor, "A").Values[1]);
            Assert.AreEqual("a2", Picked(editor));

            Press(editor, "A");
            Drag(editor, Row(editor, "A").Values[0], Row(editor, "B"), 1, y: 12);
            Assert.AreEqual("a1", Picked(editor));

            editor.CatalogSearchText = "b2";
            Toggle(editor, "b2");
            Assert.AreEqual("b2", Picked(editor));
        }

        [TestMethod]
        public void RemovingTheSelectedValueOnTheRight_SelectsItsNeighbour()
        {
            var editor = Create("A:a1 a2 a3");
            Click(editor, "A", value: 1);
            editor.RemoveValueCommand.Execute(editor.SelectedValue);
            Assert.AreEqual("a3", editor.SelectedValue.Entry.Identifier);

            editor.RemoveValueCommand.Execute(Row(editor, "A").Values[0]);
            Assert.AreEqual("a3", editor.SelectedValue.Entry.Identifier, "another value leaves the selected one alone");
        }

        [TestMethod]
        public void RemovingTheSelectedRow_SelectsTheNextOne()
        {
            var editor = Create("A:a, _, B:b, C:c");
            Click(editor, "B");

            editor.RemoveRowCommand.Execute(editor.SelectedRow);
            Assert.AreEqual("A _ C", Items(editor));
            Assert.AreEqual("C", editor.SelectedRow.Name);

            editor.RemoveRowCommand.Execute(editor.SelectedRow);
            Assert.AreEqual("A", Items(editor));
            Assert.AreEqual("A", editor.SelectedRow.Name);

            editor.RemoveRowCommand.Execute(editor.SelectedRow);
            Assert.IsNull(editor.SelectedRow);
            Assert.IsNull(editor.SelectedValue);
            Assert.IsFalse(editor.HasSelection);
            Assert.IsFalse(editor.HasRows);
        }

        [TestMethod]
        public void SeveralRowsThatAreApart_AreDraggedRemovedAndUndoneTogether()
        {
            var editor = Create("A:a, _, B:b, C:c, _, D:d, E:e");
            editor.Reset();
            Click(editor, "D");
            Click(editor, "B", control: true);

            Drag(editor, Row(editor, "D"), Row(editor, "A"), 0, y: 2);
            Assert.AreEqual("B D A _ C _ E", Items(editor));
            Assert.AreEqual("B D", Selected(editor), "the moved rows stay selected");
            editor.UndoCommand.Execute();
            Assert.AreEqual("A _ B C _ D E", Items(editor), "one step, however many rows");
            Assert.AreEqual("B D", Selected(editor));
            Assert.IsFalse(editor.UndoCommand.CanExecute());

            editor.RemoveRowCommand.Execute(Row(editor, "B"));
            Assert.AreEqual("A _ C _ E", Items(editor), "one of the selected rows stands for all");
            editor.UndoCommand.Execute();
            Assert.AreEqual("A _ B C _ D E", Items(editor));
        }

        [TestMethod]
        public void RemovingOrDraggingAnotherRow_LeavesTheSelectionAlone()
        {
            var editor = Create("A:a, B:b, C:c, D:d");
            Click(editor, "A");
            Click(editor, "C", control: true);

            editor.RemoveRowCommand.Execute(Row(editor, "B"));
            Assert.AreEqual("A C D", Items(editor));
            Assert.AreEqual("A C", Selected(editor));

            Press(editor, "D");
            Drag(editor, Row(editor, "D"), Row(editor, "A"), 0, y: 2);
            Assert.AreEqual("D A C", Items(editor), "only the row below the mouse");
        }

        [TestMethod]
        public void SeveralRows_ShareColorsAndSizes_AndOnlyTheTouchedPropertyChanges()
        {
            var editor = Create("A:a, B:b1 b2, C:c", out var entries);
            entries[0].Color = "FF000001";
            entries[1].Color = "FF000002";
            entries[2].ValueFontSize = 80;
            entries[1].UnitSuperscript = true;
            Pump();
            editor.Reset();
            var others = OverlayProfileSnapshot.Take(entries);
            Click(editor, "A");
            Click(editor, "B", control: true);

            Assert.IsTrue(editor.IsMultiSelection);
            Assert.IsNull(editor.SelectedRow);
            Assert.IsNull(editor.SelectedValue, "a limit belongs to one value");
            Assert.IsTrue(editor.IsValueColorMixed && editor.IsNameColorMixed);
            Assert.IsNull(editor.SelectionValueSize);
            Assert.AreEqual("100", editor.SelectionNameSize);
            Assert.IsNull(editor.SelectionSmallUnit);

            editor.SelectionValueColor = "FF112233";
            Assert.IsTrue(entries.Take(3).All(entry => entry.Color == "FF112233"));
            Assert.IsFalse(editor.IsValueColorMixed);
            Assert.IsTrue(editor.IsNameColorMixed, "the other settings keep their differences");
            Assert.AreEqual(80, entries[2].ValueFontSize);
            Assert.AreNotEqual("FF112233", entries[3].Color);

            editor.UndoCommand.Execute();
            Assert.IsTrue(others.Equals(OverlayProfileSnapshot.Take(entries)), "one step for all rows");

            editor.SelectionNameSize = "70";
            editor.SelectionValueSize = "";
            editor.SelectionSmallUnit = false; // what a check box makes of "different"
            Assert.IsTrue(entries.Take(3).All(entry => entry.GroupFontSize == 70 && entry.UnitSuperscript));
            Assert.AreEqual(80, entries[2].ValueFontSize, "an empty field changes nothing");
            Assert.AreEqual(100, entries[3].GroupFontSize);
        }

        [TestMethod]
        public void Arrows_ActOnTheClickedRowOnly()
        {
            var editor = Create("A:a, B:b, C:c, D:d");
            Click(editor, "B");
            Click(editor, "C", control: true);

            editor.AddEmptyLineCommand.Execute(Row(editor, "C"));
            Assert.AreEqual("A B _ C D", Items(editor));
            editor.AddEmptyLineCommand.Execute(Row(editor, "D"));
            Assert.AreEqual("A B _ C _ D", Items(editor));
            Assert.AreEqual("B C", Selected(editor));
        }

        [TestMethod]
        public void ABlock_IsSelectedByItsHandleAndDraggedAsOne()
        {
            var editor = Create("A:a, _, B:b, C:c, _, D:d");
            editor.Reset();
            CollectionAssert.AreEqual(new[] { "A", "B", "D" }, editor.Items.OfType<OverlayRowItem>().Where(row => row.IsFirstInBlock).Select(row => row.Name).ToArray());
            CollectionAssert.AreEqual(new[] { "A", "C", "D" }, editor.Items.OfType<OverlayRowItem>().Where(row => row.IsLastInBlock).Select(row => row.Name).ToArray());
            editor.HoverBlock(Row(editor, "C"));
            Assert.AreEqual("B C", string.Join(" ", editor.Items.OfType<OverlayRowItem>().Where(row => row.IsBlockHot).Select(row => row.Name)));
            editor.HoverBlock(null);
            Assert.IsFalse(editor.Items.OfType<OverlayRowItem>().Any(row => row.IsBlockHot));

            editor.PressBlock(Row(editor, "C"));
            Assert.AreEqual("B C", Selected(editor));
            Drag(editor, Row(editor, "C"), Row(editor, "A"), 0, y: 2);
            Assert.AreEqual("B C _ A _ D", Items(editor));
            editor.UndoCommand.Execute();
            Assert.AreEqual("A _ B C _ D", Items(editor));
            Assert.IsFalse(editor.UndoCommand.CanExecute());

            // The same rows, dragged by one of them, follow the rule of the rows.
            Click(editor, "B");
            Click(editor, "C", shift: true);
            Press(editor, "C");
            Drag(editor, Row(editor, "C"), Row(editor, "A"), 0, y: 2);
            Assert.AreEqual("B C A _ _ D", Items(editor));
        }

        [TestMethod]
        public void MoveUpAndDown_PassOneLineOfTheListAtATime()
        {
            var editor = Create("A:a, _, B:b, C:c, D:d");
            var revealed = new List<OverlayListItem>();
            editor.RevealRequested += revealed.Add;
            Click(editor, "C");

            foreach (string expected in new[] { "A _ C B D", "A C _ B D", "C A _ B D" })
            {
                editor.MoveUpCommand.Execute();
                Assert.AreEqual(expected, Items(editor));
                Assert.AreEqual("C", Selected(editor));
            }

            Assert.IsFalse(editor.MoveUpCommand.CanExecute(), "the first line");
            CollectionAssert.AreEqual(new[] { Row(editor, "C"), Row(editor, "C"), Row(editor, "C") }, revealed);

            foreach (string expected in new[] { "A C _ B D", "A _ C B D", "A _ B C D", "A _ B D C" })
            {
                Assert.IsTrue(editor.MoveDownCommand.CanExecute());
                editor.MoveDownCommand.Execute();
                Assert.AreEqual(expected, Items(editor));
            }

            Assert.IsFalse(editor.MoveDownCommand.CanExecute(), "the last line");
            editor.UndoCommand.Execute();
            Assert.AreEqual("A _ B C D", Items(editor), "each step on its own");
            Assert.IsTrue(editor.MoveDownCommand.CanExecute());
        }

        [TestMethod]
        public void MoveUpAndDown_KeepSeveralRowsTogether()
        {
            var editor = Create("A:a, B:b, C:c, _, D:d, E:e");
            Assert.IsFalse(editor.MoveUpCommand.CanExecute() || editor.MoveDownCommand.CanExecute(), "nothing is selected");
            var revealed = new List<OverlayListItem>();
            editor.RevealRequested += revealed.Add;
            Click(editor, "B");
            Click(editor, "C", shift: true);

            editor.MoveDownCommand.Execute();
            Assert.AreEqual("A _ B C D E", Items(editor));
            editor.MoveDownCommand.Execute();
            Assert.AreEqual("A _ D B C E", Items(editor));
            Assert.AreSame(Row(editor, "C"), revealed[^1], "the end that moves ahead stays in view");
            editor.MoveUpCommand.Execute();
            Assert.AreEqual("A _ B C D E", Items(editor));
            Assert.AreSame(Row(editor, "B"), revealed[^1]);
            Assert.AreEqual("B C", Selected(editor));
        }

        [TestMethod]
        public void JoinWithTheRowAbove_AppendsTheValues()
        {
            var editor = Create("A:a1 a2, _, B:b1 b2, C:c");
            Click(editor, "A");
            Assert.IsFalse(editor.JoinRowAboveCommand.CanExecute(), "nothing is above");
            Click(editor, "C");
            editor.JoinRowAboveCommand.Execute();
            Assert.AreEqual("A:a1 a2, _, B:b1 b2 c", Values(editor));
            Assert.AreEqual("B", Selected(editor));
            Assert.AreEqual("c", Picked(editor));

            Click(editor, "B");
            editor.JoinRowAboveCommand.Execute();
            Assert.AreEqual("A:a1 a2 b1 b2 c", Values(editor));
            Assert.AreEqual("A", Selected(editor));
            Assert.AreEqual("", Picked(editor), "Delete must not take one of the joined values");

            editor.UndoCommand.Execute();
            Assert.AreEqual("A:a1 a2, _, B:b1 b2 c", Values(editor));
        }

        [TestMethod]
        public void JoinWithTheRowAbove_NeedsOneRowWithALabel()
        {
            var editor = Create($"A:a, H:{OverlayRow.RunHistoryIdentifier}, B:b, C:c");
            Click(editor, "C");
            Assert.IsTrue(editor.JoinRowAboveCommand.CanExecute());
            Click(editor, "B", shift: true);
            Assert.IsFalse(editor.JoinRowAboveCommand.CanExecute(), "several rows would pile up");
            Click(editor, "B");
            Assert.IsFalse(editor.JoinRowAboveCommand.CanExecute(), "the run history shares no row");
            Click(editor, "H");
            Assert.IsFalse(editor.JoinRowAboveCommand.CanExecute());
            Assert.IsTrue(editor.MoveUpCommand.CanExecute());
        }

        [TestMethod]
        public void SeveralRowsAndBlocks_NeverJoinARow()
        {
            var editor = Create("A:a, B:b, C:c, _, D:d");
            Click(editor, "A");
            Click(editor, "B", control: true);
            Drag(editor, Row(editor, "A"), Row(editor, "C"), 3, y: 14);
            Assert.AreEqual("C A B _ D", Items(editor));

            editor.PressBlock(Row(editor, "D"));
            Drag(editor, Row(editor, "D"), Row(editor, "C"), 1, y: 14);
            Assert.AreEqual("C D A B", Items(editor));
        }

        [TestMethod]
        public void TheMouse_ShowsWhatIsDragged()
        {
            var editor = Create("A:a, B:b, C:c");
            Assert.AreEqual("A", editor.BeginDrag(Row(editor, "A")).Text);
            Assert.AreEqual("b", editor.BeginDrag(Row(editor, "B").Values[0]).Text);
            editor.SelectAll();
            Assert.AreEqual("3 rows", editor.BeginDrag(Row(editor, "B")).Text);
            Assert.IsTrue(editor.Items.OfType<OverlayRowItem>().All(row => row.IsDragged));

            // Esc ends in the same call as a drop.
            editor.DragHandler.DragCancelled();
            Assert.IsFalse(editor.Items.OfType<OverlayRowItem>().Any(row => row.IsDragged));
            Assert.AreEqual("A B C", Items(editor));
        }

        [TestMethod]
        public void RowProperties_ApplyToEveryValueOfTheRow()
        {
            var editor = Create("A:a1 a2, B:b", out var entries);
            Click(editor, "A");

            editor.SelectedRow.Color = "FF112233";
            editor.SelectedRow.FontSize = 80;
            editor.SelectedRow.Name = "X";

            Assert.AreEqual("X B", Items(editor));
            Assert.IsTrue(entries.Take(2).All(entry => entry.GroupColor == "FF112233" && entry.GroupFontSize == 80));
            Assert.AreNotEqual("FF112233", entries[2].GroupColor);
        }

        [TestMethod]
        public void GraphMode_KnowsTheGraphWithoutItsValue()
        {
            var editor = Create("A:a, B:b", out var entries);
            var value = ((OverlayRowItem)editor.Items[0]).Values[0];

            value.GraphMode = 2;
            Assert.AreEqual("A B", Items(editor), "the graph is still in the overlay");
            Assert.IsFalse(entries[0].ShowOnOverlay);
            Assert.IsTrue(entries[0].ShowGraph);
            value.GraphMode = 1;
            Assert.IsTrue(entries[0].ShowOnOverlay && entries[0].ShowGraph);
            value.GraphMode = 0;
            Assert.IsTrue(entries[0].ShowOnOverlay && !entries[0].ShowGraph);
        }

        [TestMethod]
        public void Undo_BringsBackARemovedRowWithItsEmptyLine()
        {
            var editor = Create("A:a, _, B:b, C:c", out var entries);
            editor.Reset();
            Assert.IsFalse(editor.UndoCommand.CanExecute());

            editor.RemoveRowCommand.Execute((OverlayRowItem)editor.Items[2]);
            editor.MoveRows(new[] { (OverlayRowItem)editor.Items[0] }, 3);
            Assert.AreEqual("_ C A", Items(editor));

            editor.UndoCommand.Execute();
            Assert.AreEqual("A _ C", Items(editor));
            editor.UndoCommand.Execute();
            Assert.AreEqual("A _ B C", Items(editor));
            Assert.AreEqual("a b c", Order(entries));
            Assert.IsFalse(editor.UndoCommand.CanExecute());

            editor.RedoCommand.Execute();
            editor.RedoCommand.Execute();
            Assert.AreEqual("_ C A", Items(editor));
            Assert.IsFalse(editor.RedoCommand.CanExecute());
        }

        [TestMethod]
        public void TwoClicksOnAnArrow_AreTwoSteps()
        {
            var editor = Create("A:a, B:b");
            editor.Reset();
            editor.AddEmptyLineCommand.Execute(Row(editor, "B"));
            editor.AddEmptyLineCommand.Execute(Row(editor, "B"));
            Assert.AreEqual("A _ _ B", Items(editor), "the first empty line stays, another one is added");

            editor.UndoCommand.Execute();
            Assert.AreEqual("A _ B", Items(editor));
        }

        [TestMethod]
        public void ChangesFromAnotherThread_ReachTheListAndCanBeUndone()
        {
            // As cfx_set_overlay_entry of an MCP client does it.
            var editor = Create("A:a, B:b, (C:c)", out var entries);
            editor.Reset();

            Task.Run(() =>
            {
                entries[2].ShowOnOverlay = true;
                entries[1].GroupSeparators = 1;
            }).Wait();
            Pump();

            Assert.AreEqual("A _ B C", Items(editor));
            editor.UndoCommand.Execute();
            Assert.AreEqual("A B", Items(editor));
        }

        [TestMethod]
        public void NewEntries_ReplaceTheOldOnes()
        {
            var editor = Create("A:a, B:b", out var entries);
            var former = entries[0];
            entries.Clear();
            foreach (var entry in Parse("X:x, _, Y:y"))
                entries.Add(entry);
            editor.Reset();
            Assert.AreEqual("X _ Y", Items(editor));

            former.GroupName = "old";
            Pump();
            Assert.AreEqual("X _ Y", Items(editor));
            Assert.IsFalse(editor.UndoCommand.CanExecute());
        }

        [TestMethod]
        public void Catalog_AddsAndRemovesValues()
        {
            var editor = Create("A:a, _, B:b, (B:h), (X:x)", out _);
            foreach (var category in editor.CatalogItems.ToList())
                editor.ToggleCatalogExpandedCommand.Execute(category);

            Toggle(editor, "h");
            Assert.AreEqual("A _ B", Items(editor));
            Assert.AreEqual("h", editor.SelectedValue.Entry.Identifier, "the new value is selected");
            Toggle(editor, "x");
            Assert.AreEqual("A _ B X", Items(editor));
            Toggle(editor, "a");
            Assert.AreEqual("_ B X", Items(editor), "the empty line stays");
        }

        [TestMethod]
        public void Catalog_ShowsFamiliesWithOneCommand()
        {
            var entries = Enumerable.Range(1, 3).SelectMany(core => new IOverlayEntry[]
            {
                CreateCore(core, "clock", "MHz"), CreateCore(core, "load", "%")
            }).Append(CreateCpu("/cpu/power/0", "CPU Package (W)", "CPU Package", "3_0")).ToList();
            var editor = Create(entries, out _);
            Assert.AreEqual("CPU", Labels(editor));
            editor.ToggleCatalogExpandedCommand.Execute(editor.CatalogItems[0]);
            Assert.AreEqual("CPU | CPU Package (W) | CPU core loads | CPU core clocks", Labels(editor));

            var clocks = editor.CatalogItems[3];
            editor.ToggleCatalogFamilyCommand.Execute(clocks);
            Assert.AreEqual("Core #1, Core #2, Core #3", string.Join(", ", Rows(editor)));
            Assert.IsTrue(clocks.IsFamilyInOverlay);

            editor.ToggleCatalogFamilyCommand.Execute(editor.CatalogItems[2]);
            Assert.AreEqual(3, editor.Items.Count, "the loads join the rows of their cores");
            Assert.AreEqual(2, ((OverlayRowItem)editor.Items[0]).Values.Count);

            editor.ToggleCatalogFamilyCommand.Execute(clocks);
            Assert.IsFalse(clocks.IsFamilyInOverlay);
            Assert.IsTrue(editor.Items.OfType<OverlayRowItem>().All(row => row.Values.Count == 1));
        }

        [TestMethod]
        public void Catalog_PutsTheCommandOfAWholeCategoryOnItsHeader()
        {
            var ram = new OverlayEntryWrapper("/ram/data/0")
            {
                Description = "RAM Used (GB)", GroupName = "RAM", OverlayEntryType = EOverlayEntryType.RAM, ShowOnOverlayIsEnabled = true
            };
            var editor = Create(new List<IOverlayEntry> { ram }, out _);

            Assert.IsTrue(editor.CatalogItems.Single().HasFamilyCommand);
            editor.ToggleCatalogFamilyCommand.Execute(editor.CatalogItems.Single());
            Assert.IsTrue(ram.ShowOnOverlay);
        }

        [TestMethod]
        public void Catalog_SearchFindsValuesInCollapsedCategories()
        {
            var editor = Create(new List<IOverlayEntry>
            {
                CreateCpu("/cpu/power/0", "CPU Package (W)", "Power", "1"), CreateCpu("/cpu/load/0", "CPU Total (%)", "Load", "2")
            }, out _);

            editor.CatalogSearchText = "pack";
            Assert.AreEqual("CPU | CPU Package (W)", Labels(editor));
            editor.CatalogSearchText = "load";
            Assert.AreEqual("CPU | CPU Total (%)", Labels(editor), "group name and identifier are searched, too");
            editor.CatalogSearchText = "";
            Assert.AreEqual("CPU", Labels(editor));
        }

        [TestMethod]
        public void Catalog_SaysWhenTheSearchFindsNothing()
        {
            var editor = Create("A:a, B:b", out var entries);
            // What the page knows: it reads the property only when it is reported.
            bool shown = false;
            editor.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(OverlayRowEditor.IsCatalogSearchEmpty))
                    shown = editor.IsCatalogSearchEmpty;
            };

            editor.CatalogSearchText = "b";
            Assert.IsFalse(shown);
            entries.RemoveAt(1);
            Pump();
            Assert.IsTrue(shown, "the value is gone while its name is still searched");

            editor.CatalogSearchText = "a";
            Assert.IsFalse(shown);
            editor.CatalogSearchText = "xyz";
            Assert.IsTrue(shown);
            editor.CatalogSearchText = " ";
            Assert.IsFalse(shown);
        }

        [TestMethod]
        public void AnEntryTwiceInTheProfile_IsEditedLikeAnyOther()
        {
            var editor = Create("A:a, B:b, _, C:c a, (D:b)", out var entries);
            entries[3].GroupSeparators = 1;
            Pump();
            foreach (var category in editor.CatalogItems.ToList())
                editor.ToggleCatalogExpandedCommand.Execute(category);
            Assert.AreEqual("a a b b c", CatalogValues(editor));
            var shown = editor.CatalogItems.ToList();

            editor.RemoveRowCommand.Execute(Row(editor, "A"));

            Assert.AreEqual("B _ C", Items(editor));
            Assert.AreEqual("C", string.Join(" ", entries.Where(entry => entry.Identifier == "a" && entry.ShowOnOverlay).Select(entry => entry.GroupName)));
            CollectionAssert.AreEqual(shown, editor.CatalogItems, "the lines stay the same, so the catalog keeps its place");

            editor.UndoCommand.Execute();
            Assert.AreEqual("A B _ C", Items(editor));
            editor.RedoCommand.Execute();
            Assert.AreEqual("B _ C", Items(editor));

            editor.CatalogSearchText = "a";
            Assert.AreEqual("a a", CatalogValues(editor));
            var hidden = editor.CatalogItems.Single(item => item.IsValue && !item.IsInOverlay);
            editor.ToggleCatalogValueCommand.Execute(hidden);
            Assert.IsTrue(entries.Where(entry => entry.Identifier == "a").All(entry => entry.ShowOnOverlay));
        }

        [TestMethod]
        public void Catalog_DoesNotAddAValueTheRendererCannotShow()
        {
            var editor = Create("A:a, (B:b)", out var entries);
            entries[1].ShowOnOverlayIsEnabled = false;
            Pump();
            editor.ToggleCatalogExpandedCommand.Execute(editor.CatalogItems[0]);

            Toggle(editor, "b");

            Assert.AreEqual("A", Items(editor));
        }

        [TestMethod]
        [DataRow(3, 3, "A _ B C", "b", DisplayName = "upper edge: between the rows")]
        [DataRow(8, 3, "A _ C", "b c1 c2", DisplayName = "middle, left of the values: joins at the front")]
        [DataRow(16, 4, "A _ C", "b c1 c2", DisplayName = "middle, lower half")]
        [DataRow(21, 4, "A _ C B", "b", DisplayName = "lower edge: between the rows")]
        public void DroppingARow(double y, int insertIndex, string expected, string values)
        {
            var editor = Create("A:a, _, B:b, C:c1 c2");
            var row = editor.Items.OfType<OverlayRowItem>().Single(item => item.Name == "B");

            Click(editor, "B");
            Drag(editor, row, editor.Items[3], insertIndex, y);

            Assert.AreEqual(expected, Items(editor));
            Assert.AreEqual(values, string.Join(" ", editor.SelectedRow.Values.Select(value => value.Entry.Identifier)));
        }

        [TestMethod]
        [DataRow(5, "b c1 c2")]
        [DataRow(80, "c1 b c2")]
        [DataRow(190, "c1 c2 b")]
        public void DroppingOnARow_InsertsAtTheMouse(double x, string expected)
        {
            var editor = Create("B:b, C:c1 c2");
            var target = (OverlayRowItem)editor.Items[1];
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var value in target.Values)
                panel.Children.Add(new Border { Width = 60, Height = 24, DataContext = value });

            ((IDropTarget)editor.DropHandler).Drop(DropInfo(editor.BeginDrag(((OverlayRowItem)editor.Items[0]).Values[0]), target, 1, new Point(x, 12), panel).Object);

            Assert.AreEqual(expected, string.Join(" ", editor.SelectedRow.Values.Select(value => value.Entry.Identifier)));
        }

        [TestMethod]
        public void DraggingOverARow_MarksItUntilTheMouseLeaves()
        {
            var editor = Create("A:a, B:b");
            var target = (OverlayRowItem)editor.Items[1];
            var info = DropInfo(editor.BeginDrag(((OverlayRowItem)editor.Items[0]).Values[0]), target, 2, new Point(100, 12), new Border { DataContext = target.Values[0], Width = 20, HorizontalAlignment = HorizontalAlignment.Left });

            ((IDropTarget)editor.DropHandler).DragOver(info.Object);
            Assert.IsTrue(target.IsDropTarget);
            Assert.AreEqual("b|", InsertionMarks(target));
            Assert.AreEqual(DragDropEffects.Move, info.Object.Effects);
            Assert.IsNull(info.Object.DropTargetAdorner);

            ((IDropTarget)editor.DropHandler).DragLeave(info.Object);
            Assert.IsFalse(target.IsDropTarget);
            Assert.AreEqual("b", InsertionMarks(target));
        }

        [TestMethod]
        [DataRow(5, "|c1 c2")]
        [DataRow(80, "c1 |c2")]
        [DataRow(190, "c1 c2|")]
        public void DraggingOverARow_MarksThePlaceNextToAValue(double x, string expected)
        {
            var editor = Create("B:b, C:c1 c2");
            var target = (OverlayRowItem)editor.Items[1];
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var value in target.Values)
                panel.Children.Add(new Border { Width = 60, Height = 24, DataContext = value });
            var info = DropInfo(editor.BeginDrag(((OverlayRowItem)editor.Items[0]).Values[0]), target, 1, new Point(x, 12), panel);

            // A mark left from the last position would show two places.
            foreach (double position in new[] { 5, 80, 190, x })
            {
                info.SetupGet(drop => drop.DropPosition).Returns(new Point(position, 12));
                ((IDropTarget)editor.DropHandler).DragOver(info.Object);
            }

            Assert.AreEqual(expected, InsertionMarks(target));
        }

        private static string InsertionMarks(OverlayRowItem row) => string.Join(" ", row.Values.Select(value
            => (value.IsInsertBefore ? "|" : "") + value.Entry.Identifier + (value.IsInsertAfter ? "|" : "")));

        [TestMethod]
        public void DroppingACatalogValue_WorksWhileSearching()
        {
            var editor = Create("A:a, B:b, (C:c)");
            editor.CatalogSearchText = "c";
            var value = editor.CatalogItems.Single(item => item.IsValue);

            Drag(editor, value, editor.Items[0], 1, 22);

            Assert.AreEqual("A C B", Items(editor));
        }

        [TestMethod]
        public void EmptyLinesAndHeaders_CannotBeDragged()
        {
            var editor = Create("A:a, _, B:b");
            bool CanDrag(object item) => editor.DragHandler.CanStartDrag(Mock.Of<IDragInfo>(info => info.SourceItem == item));

            Assert.IsTrue(CanDrag(editor.Items[0]));
            Assert.IsFalse(CanDrag(editor.Items[1]));
            Assert.IsFalse(CanDrag(editor.CatalogItems[0]));
        }

        [TestMethod]
        [DataRow(71.26, "{0,5:F1}", "71.3")]
        [DataRow(71f, null, "71")]
        [DataRow(double.NaN, "{0,5:F0}", "–")]
        [DataRow(null, "{0,5:F0}", "–")]
        public void Value_IsFormattedLikeInTheOverlay(object reading, string format, string expected)
        {
            var entry = OverlayRowProfile.Create("a", "A");
            entry.Value = reading;
            entry.ValueAlignmentAndDigits = format;
            Assert.AreEqual(expected, OverlayValueItem.FormatValue(entry, entry.Value));

            entry.IsNumeric = false;
            Assert.AreEqual(string.Empty, OverlayValueItem.FormatValue(entry, entry.Value));
        }

        [TestMethod]
        [DataRow("{0,5:F0}", "%  ", 9.0, "000")]
        [DataRow("{0,5:F0}", "MHz", 800.0, "0000")]
        [DataRow("{0,5:F1}", "ms ", 7.1, "000.0")]
        [DataRow("{0,5:F3}", "V  ", 1.05, "00.000")]
        [DataRow(null, null, 71.5, "00.0")]
        [DataRow("{0,5:F0}", "°C ", null, "000")]
        [DataRow("{0,5:F0}", "FPS", 12345.0, "00000")]
        public void AValue_ReservesTheRoomOfItsUsualReadings(string format, string unit, object reading, string expected)
        {
            var editor = Create("A:a", out var entries);
            entries[0].ValueAlignmentAndDigits = format;
            entries[0].ValueUnitFormat = unit;
            entries[0].Value = reading;
            editor.RefreshValues();
            var value = Row(editor, "A").Values[0];
            Assert.AreEqual(expected, value.ReservedText);

            entries[0].Value = 1.0;
            editor.RefreshValues();
            Assert.AreEqual(expected, value.ReservedText, "it never gets narrower");

            entries[0].IsNumeric = false;
            editor.RefreshValues();
            Assert.AreEqual(string.Empty, value.ReservedText, "a text has no reading");
        }

        [TestMethod]
        public void AValue_ShowsWhatTheOverlayDraws()
        {
            // With the CapFrameX renderers only the drawn copies hold the frame values; the entry of the
            // profile holds those of RTSS, which are 0 without it.
            var drawn = Array.Empty<IOverlayEntry>();
            var editor = Create(Parse("A:Framerate, B:b"), out var entries, () => drawn);
            entries[0].Value = 0.0;
            entries[1].Value = 7.0;
            editor.RefreshValues();
            Assert.AreEqual("0", Row(editor, "A").Values[0].ValueText, "nothing was drawn yet");

            var copy = entries[0].Clone();
            copy.Value = 60.0;
            drawn = new[] { copy, null };
            editor.RefreshValues();
            Assert.AreEqual("60", Row(editor, "A").Values[0].ValueText);
            Assert.AreEqual("7", Row(editor, "B").Values[0].ValueText, "a value that is not drawn keeps its own reading");

            editor.AddEmptyLineCommand.Execute(Row(editor, "B"));
            Assert.AreEqual("60", Row(editor, "A").Values[0].ValueText, "an edit does not fall back to the profile");

            drawn = null;
            editor.RefreshValues();
            Assert.AreEqual("0", Row(editor, "A").Values[0].ValueText);
        }

        [TestMethod]
        [DataRow("CPU Package (W)", "CPU Package", " (W)")]
        [DataRow("DRAM (MT/s)", "DRAM", " (MT/s)")]
        [DataRow("VRAM (Hot Spot) (°C)", "VRAM (Hot Spot)", " (°C)")]
        [DataRow("Custom CPU Name", "Custom CPU Name", "")]
        [DataRow("Latency (click to photon)", "Latency (click to photon)", "")]
        [DataRow("(W)", "(W)", "")]
        [DataRow("", "", "")]
        public void AValue_KeepsItsUnitApartFromItsName(string label, string name, string unit)
        {
            var entry = OverlayRowProfile.Create("a", "A");
            entry.Description = label;
            var value = Create(new[] { entry }, out _).Items.OfType<OverlayRowItem>().Single().Values[0];

            Assert.AreEqual((name, unit), (value.LabelName, value.LabelUnit));
        }

        [TestMethod]
        public void AValueThatIsThereTwice_HasTheNameOfItsOwnRow()
        {
            var drawn = Array.Empty<IOverlayEntry>();
            var editor = Create(Parse("<APP>:Framerate, B:b, Second <APP>:Framerate"), out var entries, () => drawn);

            drawn = entries.Select(entry => entry.Clone()).ToArray();
            foreach (var copy in drawn)
                copy.GroupName = copy.GroupName.Replace("<APP>", "D3D12");
            editor.RefreshValues();

            Assert.AreEqual("D3D12", Row(editor, "<APP>").Label);
            Assert.AreEqual("Second D3D12", Row(editor, "Second <APP>").Label);
        }

        [TestMethod]
        public void TheAppRow_HasTheNameTheOverlayDraws()
        {
            var drawn = Array.Empty<IOverlayEntry>();
            var editor = Create(Parse("<APP>:Framerate, B:b"), out var entries, () => drawn);
            var row = Row(editor, "<APP>");
            Assert.AreEqual("<APP>", row.Label, "RTSS puts the name in by itself");

            var copies = entries.Select(entry => entry.Clone()).ToArray();
            copies[0].GroupName = "D3D12";
            copies[1].GroupName = "Former name";
            drawn = copies;
            var raised = new List<string>();
            row.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
            editor.RefreshValues();
            editor.RefreshValues();

            Assert.AreEqual("D3D12", row.Label);
            Assert.AreEqual("<APP>", row.Name, "the profile keeps the placeholder");
            Assert.AreEqual(1, raised.Count(name => name == nameof(OverlayRowItem.Label)));
            Assert.IsTrue(row.HasAppName);
            Assert.AreEqual("B", Row(editor, "B").Label, "only the placeholder is replaced");
            Assert.IsFalse(Row(editor, "B").HasAppName);

            editor.AddEmptyLineCommand.Execute(Row(editor, "B"));
            Assert.AreEqual("D3D12", row.Label);
        }

        [TestMethod]
        [DataRow("CustomCPU")]
        [DataRow("CustomGPU")]
        [DataRow("CustomRAM")]
        [DataRow("Mainboard")]
        [DataRow("OS")]
        [DataRow("GPUDriver")]
        public void ASystemInfo_ShowsItsText(string identifier)
        {
            var editor = Create($"A:{identifier}", out var entries);
            var value = Row(editor, "A").Values[0];
            entries[0].IsNumeric = false;
            entries[0].Value = "Core i3-13100F ";
            editor.RefreshValues();

            Assert.AreEqual("Core i3-13100F", value.ValueText);
            Assert.AreEqual(string.Empty, value.ReservedText, "the text does not change, so it needs no spare room");
            Assert.AreEqual($"{identifier}: Core i3-13100F", value.FullText);

            entries[0].Value = null;
            editor.RefreshValues();
            Assert.AreEqual(string.Empty, value.ValueText);
            Assert.AreEqual(identifier, value.FullText);
        }

        [TestMethod]
        public void AChangingText_IsNotShown()
        {
            // The capture status is a sentence with the name of the game and would move the values behind it.
            var editor = Create("A:CaptureServiceStatus", out var entries);
            entries[0].IsNumeric = false;
            entries[0].Value = "\"Game\" ready to capture...";
            editor.RefreshValues();

            Assert.AreEqual(string.Empty, Row(editor, "A").Values[0].ValueText);
        }

        private static OverlayRowItem Row(OverlayRowEditor editor, string name)
            => editor.Items.OfType<OverlayRowItem>().Single(row => row.Name == name);

        private static string Selected(OverlayRowEditor editor)
        {
            CollectionAssert.AreEqual(editor.SelectedRows.ToList(), editor.Items.OfType<OverlayRowItem>().Where(row => row.IsSelected).ToList());
            return string.Join(" ", editor.SelectedRows.Select(row => row.Name));
        }

        // The highlighted value, which Delete removes alone.
        private static string Picked(OverlayRowEditor editor) => string.Join(" ", editor.Items.OfType<OverlayRowItem>()
            .SelectMany(row => row.Values).Where(value => value.IsPicked).Select(value => value.Entry.Identifier));

        private static string Values(OverlayRowEditor editor)
            => OverlayRowProfile.Rows(editor.Items.OfType<OverlayRowItem>().SelectMany(row => row.Row.Entries));

        private static void Press(OverlayRowEditor editor, string name) => editor.Press(Row(editor, name));

        private static void Click(OverlayRowEditor editor, string name, bool control = false, bool shift = false, int value = -1)
        {
            editor.Press(Row(editor, name), control, shift);
            editor.Release(value < 0 ? null : Row(editor, name).Values[value]);
        }

        // From the start of the drag to its end; the insert index is what the library makes of the mouse.
        private static void Drag(OverlayRowEditor editor, object item, OverlayListItem target, int insertIndex, double y)
        {
            object data = editor.BeginDrag(item);
            var values = new Border { DataContext = (target as OverlayRowItem)?.Values[0] };
            ((IDropTarget)editor.DropHandler).Drop(DropInfo(data, target, insertIndex, new Point(1, y), values).Object);
            editor.EndDrag();
        }

        // The item is a real element of 200x24, as the handler reads the place of the mouse and the values.
        private static Mock<IDropInfo> DropInfo(object data, OverlayListItem target, int insertIndex, Point position, UIElement content)
        {
            var element = new Grid { Width = 200, Height = 24 };
            element.Children.Add(content);
            element.Measure(new Size(200, 24));
            element.Arrange(new Rect(0, 0, 200, 24));
            var info = new Mock<IDropInfo>();
            info.SetupAllProperties();
            info.Setup(drop => drop.Data).Returns(data);
            info.SetupGet(drop => drop.TargetItem).Returns(target);
            info.SetupGet(drop => drop.InsertIndex).Returns(insertIndex);
            info.SetupGet(drop => drop.VisualTarget).Returns(element);
            info.SetupGet(drop => drop.VisualTargetItem).Returns(element);
            info.SetupGet(drop => drop.DropPosition).Returns(position);
            info.Object.DropTargetAdorner = typeof(object);
            return info;
        }

        private static OverlayRowEditor Create(string profile) => Create(profile, out _);

        private static OverlayRowEditor Create(string profile, out ObservableCollection<IOverlayEntry> entries)
            => Create(Parse(profile), out entries);

        private static OverlayRowEditor Create(IEnumerable<IOverlayEntry> profile, out ObservableCollection<IOverlayEntry> entries,
            Func<IReadOnlyList<IOverlayEntry>> getDrawnEntries = null)
        {
            var collection = new ObservableCollection<IOverlayEntry>(profile);
            entries = collection;
            var editor = new OverlayRowEditor(collection, order =>
            {
                for (int i = 0; i < order.Count; i++)
                    collection.Move(collection.IndexOf(order[i]), i);
            }, getDrawnEntries);
            editor.Reset();
            return editor;
        }

        private static OverlayEntryWrapper CreateCore(int core, string sensorType, string unit)
            => CreateCpu($"/cpu/{sensorType}/{core}", $"Core #{core} ({unit})", $"Core #{core}", $"{(sensorType == "clock" ? 0 : 1)}_{core}");

        private static OverlayEntryWrapper CreateCpu(string identifier, string description, string groupName, string sortKey) => new(identifier)
        {
            StableIdentifier = identifier,
            Description = description,
            GroupName = groupName,
            SortKey = sortKey,
            OverlayEntryType = EOverlayEntryType.CPU,
            ShowOnOverlayIsEnabled = true
        };

        private static void Toggle(OverlayRowEditor editor, string identifier)
            => editor.ToggleCatalogValueCommand.Execute(editor.CatalogItems.Single(item => item.IsValue && item.Label == identifier));

        private static string CatalogValues(OverlayRowEditor editor)
            => string.Join(" ", editor.CatalogItems.Where(item => item.IsValue).Select(item => item.Label));

        private static string Labels(OverlayRowEditor editor) => string.Join(" | ", editor.CatalogItems.Select(item => item.Label));

        private static IEnumerable<string> Rows(OverlayRowEditor editor) => editor.Items.OfType<OverlayRowItem>().Select(row => row.Name);

        private static string Items(OverlayRowEditor editor)
            => string.Join(" ", editor.Items.Select(item => item is OverlayRowItem row ? row.Name : "_"));

        private static void Pump()
            => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
    }
}
