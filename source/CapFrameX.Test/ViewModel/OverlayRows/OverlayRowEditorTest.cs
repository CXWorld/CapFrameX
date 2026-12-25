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
        public void SelectingARow_SelectsItsFirstValueAndOpensItsSettings()
        {
            var editor = Create("A:a1 a2, B:b");
            var selected = new List<string>();
            editor.SelectedEntryChanged += entry => selected.Add(entry?.Identifier);
            editor.SelectedPane = 1;

            editor.SelectedItem = editor.Items[0];
            Assert.AreEqual("a1", editor.SelectedValue.Entry.Identifier);
            Assert.AreEqual(0, editor.SelectedPane);

            editor.SelectValueCommand.Execute(editor.SelectedRow.Values[1]);
            editor.SelectedItem = null; // what a list reports while its items move
            Assert.AreEqual("a2", editor.SelectedValue.Entry.Identifier);
            CollectionAssert.AreEqual(new[] { "a1", "a2" }, selected);
            Assert.AreEqual(1, editor.Items.OfType<OverlayRowItem>().Count(row => row.IsSelected));
        }

        [TestMethod]
        public void RemovingTheSelectedRow_SelectsTheNextOne()
        {
            var editor = Create("A:a, _, B:b, C:c");
            editor.SelectedItem = editor.Items[2];

            editor.RemoveRowCommand.Execute(editor.SelectedRow);
            Assert.AreEqual("A _ C", Items(editor));
            Assert.AreEqual("C", editor.SelectedRow.Name);

            editor.RemoveRowCommand.Execute(editor.SelectedRow);
            Assert.AreEqual("A", Items(editor));
            Assert.AreEqual("A", editor.SelectedRow.Name);

            editor.RemoveRowCommand.Execute(editor.SelectedRow);
            Assert.IsNull(editor.SelectedRow);
            Assert.IsNull(editor.SelectedValue);
            Assert.IsFalse(editor.HasRows);
        }

        [TestMethod]
        public void RowProperties_ApplyToEveryValueOfTheRow()
        {
            var editor = Create("A:a1 a2, B:b", out var entries);
            editor.SelectedItem = editor.Items[0];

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
            editor.MoveRow((OverlayRowItem)editor.Items[0], new OverlayRowPosition(2, 0));
            Assert.AreEqual("C A", Items(editor));

            editor.UndoCommand.Execute();
            Assert.AreEqual("A _ C", Items(editor));
            editor.UndoCommand.Execute();
            Assert.AreEqual("A _ B C", Items(editor));
            Assert.AreEqual("a b c", Order(entries));
            Assert.IsFalse(editor.UndoCommand.CanExecute());

            editor.RedoCommand.Execute();
            editor.RedoCommand.Execute();
            Assert.AreEqual("C A", Items(editor));
            Assert.IsFalse(editor.RedoCommand.CanExecute());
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
            Assert.AreEqual("B X", Items(editor));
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

            Drop(editor, row, editor.Items[3], insertIndex, y);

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

            ((IDropTarget)editor.DropHandler).Drop(DropInfo(((OverlayRowItem)editor.Items[0]).Values[0], target, 1, new Point(x, 12), panel).Object);

            Assert.AreEqual(expected, string.Join(" ", editor.SelectedRow.Values.Select(value => value.Entry.Identifier)));
        }

        [TestMethod]
        public void DraggingOverARow_MarksItUntilTheMouseLeaves()
        {
            var editor = Create("A:a, B:b");
            var target = (OverlayRowItem)editor.Items[1];
            var info = DropInfo(((OverlayRowItem)editor.Items[0]).Values[0], target, 2, new Point(100, 12), new Border { DataContext = target.Values[0], Width = 20, HorizontalAlignment = HorizontalAlignment.Left });

            ((IDropTarget)editor.DropHandler).DragOver(info.Object);
            Assert.IsTrue(target.IsDropTarget && target.IsDropAtEnd);
            Assert.AreEqual(DragDropEffects.Move, info.Object.Effects);
            Assert.IsNull(info.Object.DropTargetAdorner);

            ((IDropTarget)editor.DropHandler).DragLeave(info.Object);
            Assert.IsFalse(target.IsDropTarget || target.IsDropAtEnd);
        }

        [TestMethod]
        public void DroppingACatalogValue_WorksWhileSearching()
        {
            var editor = Create("A:a, B:b, (C:c)");
            editor.CatalogSearchText = "c";
            var value = editor.CatalogItems.Single(item => item.IsValue);

            Drop(editor, value, editor.Items[0], 1, 22);

            Assert.AreEqual("A C B", Items(editor));
        }

        [TestMethod]
        public void EmptyLinesAndHeaders_CannotBeDragged()
        {
            var editor = Create("A:a, _, B:b");
            bool CanDrag(object item) => new OverlayRowDragHandler().CanStartDrag(Mock.Of<IDragInfo>(info => info.SourceItem == item));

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
            Assert.AreEqual(expected, OverlayValueItem.FormatValue(entry));

            entry.IsNumeric = false;
            Assert.AreEqual(string.Empty, OverlayValueItem.FormatValue(entry));
        }

        private static void Drop(OverlayRowEditor editor, object data, OverlayListItem target, int insertIndex, double y)
        {
            var values = new Border { DataContext = (target as OverlayRowItem)?.Values[0] };
            ((IDropTarget)editor.DropHandler).Drop(DropInfo(data, target, insertIndex, new Point(1, y), values).Object);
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

        private static OverlayRowEditor Create(IEnumerable<IOverlayEntry> profile, out ObservableCollection<IOverlayEntry> entries)
        {
            var collection = new ObservableCollection<IOverlayEntry>(profile);
            entries = collection;
            var editor = new OverlayRowEditor(collection, order =>
            {
                for (int i = 0; i < order.Count; i++)
                    collection.Move(collection.IndexOf(order[i]), i);
            });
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

        private static string Labels(OverlayRowEditor editor) => string.Join(" | ", editor.CatalogItems.Select(item => item.Label));

        private static IEnumerable<string> Rows(OverlayRowEditor editor) => editor.Items.OfType<OverlayRowItem>().Select(row => row.Name);

        private static string Items(OverlayRowEditor editor)
            => string.Join(" ", editor.Items.Select(item => item is OverlayRowItem row ? row.Name : "_"));

        private static void Pump()
            => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
    }
}
