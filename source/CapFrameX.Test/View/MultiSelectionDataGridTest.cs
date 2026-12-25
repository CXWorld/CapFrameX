using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using CapFrameX.Contracts.Configuration;
using CapFrameX.View.Controls;
using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The selection of a list grouped by game. Deleting and moving act on the selected records, so
    /// none of them may be in a collapsed group.
    /// </summary>
    [STATestClass]
    public class MultiSelectionDataGridTest
    {
        private readonly Item[] _items =
        [
            new Item("A1", "Game A"), new Item("A2", "Game A"),
            new Item("B1", "Game B"), new Item("B2", "Game B"),
            new Item("C1", "Game C")
        ];

        private RecordGroups _groups;
        private MultiSelectionDataGrid _grid;
        private RecordListCollectionView _view;

        [TestInitialize]
        public void Initialize()
        {
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupAllProperties();
            _groups = new RecordGroups(configuration.Object);

            _view = new RecordListCollectionView(new ObservableCollection<Item>(_items));
            _view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Item.GameName), _groups));

            _grid = new MultiSelectionDataGrid
            {
                AutoGenerateColumns = false,
                CanUserAddRows = false,
                IsItemHidden = item => !_groups.Of(((Item)item).GameName).IsExpanded,
                RevealItem = item => _groups.Of(((Item)item).GameName).IsExpanded = true,
                ItemsSource = _view
            };
            _grid.Columns.Add(new DataGridTextColumn { Binding = new Binding(nameof(Item.Name)) });
            _groups.ExpansionChanged += (_, _) => _grid.DeselectHiddenItems();
        }

        [TestMethod]
        public void SelectAll_LeavesOutTheRecordsOfACollapsedGroup()
        {
            _groups.Of("Game B").IsExpanded = false;

            _grid.SelectAll();
            Pump();

            AssertSelected("A1", "A2", "C1");
            Assert.IsFalse(_groups.Of("Game B").IsExpanded);
        }

        [TestMethod]
        public void SelectAll_SelectsNothingWhenEveryGroupIsCollapsed()
        {
            _groups.SetExpanded(_items.Select(item => item.GameName), false);

            _grid.SelectAll();
            Pump();

            AssertSelected();
            Assert.IsNull(_grid.SelectedItem);
        }

        [TestMethod]
        public void Collapsing_DeselectsTheRecordsOfTheGroupOnly()
        {
            _grid.SelectAll();

            _groups.Of("Game A").IsExpanded = false;
            AssertSelected("B1", "B2", "C1");

            _groups.Of("Game A").IsExpanded = true;
            AssertSelected("B1", "B2", "C1");
        }

        [TestMethod]
        public void SelectingOneHiddenRecord_ExpandsItsGroup()
        {
            _groups.Of("Game B").IsExpanded = false;

            _grid.SelectedItem = _items[3];
            Pump();

            AssertSelected("B2");
            Assert.IsTrue(_groups.Of("Game B").IsExpanded);
        }

        [TestMethod]
        public void RenamingTheSelectedRecordIntoACollapsedGroup_ExpandsTheGroup()
        {
            _groups.Of("Game B").IsExpanded = false;
            _grid.SelectedItem = _items[0];

            _items[0].GameName = "Game B";
            _view.Refresh();
            Pump();

            AssertSelected("A1");
            Assert.IsTrue(_groups.Of("Game B").IsExpanded);
        }

        [TestMethod]
        public void RenamingSelectedRecordsIntoACollapsedGroup_DeselectsThem()
        {
            _groups.Of("Game B").IsExpanded = false;
            _grid.SelectAll();

            _items[0].GameName = "Game B";
            _view.Refresh();
            Pump();

            AssertSelected("A2", "C1");
            Assert.IsFalse(_groups.Of("Game B").IsExpanded);
        }

        [TestMethod]
        public void RenamingTheOnlyRecordOfAGame_KeepsTheSelectionVisible()
        {
            _groups.Of("Game B").IsExpanded = false;
            _grid.SelectedItem = _items[4];

            _items[4].GameName = "Game B";
            _view.Refresh();
            Pump();

            AssertSelected("C1");
            Assert.IsTrue(_groups.Of("Game B").IsExpanded);
            Assert.HasCount(2, _view.Groups);
        }

        [TestMethod]
        public void KeepSelectionVisible_ShowsOneRecordAndDeselectsSeveral()
        {
            _groups.SetExpanded(["Game A", "Game B"], false);
            _groups.IsSearching = true;
            _grid.SelectedItem = _items[0];
            _groups.IsSearching = false;

            _grid.KeepSelectionVisible();
            AssertSelected("A1");
            Assert.IsTrue(_groups.Of("Game A").IsExpanded);

            _groups.IsSearching = true;
            _grid.SelectAll();
            _groups.IsSearching = false;

            _grid.KeepSelectionVisible();
            AssertSelected("A1", "A2", "C1");
            Assert.IsFalse(_groups.Of("Game B").IsExpanded);
        }

        [TestMethod]
        public void EditingARecord_KeepsItSelected()
        {
            _grid.SelectedItem = _items[1];
            int changes = 0;
            _grid.SelectionChanged += (_, _) => changes++;

            IEditableCollectionView items = _grid.Items;
            items.EditItem(_items[1]);
            items.CommitEdit();
            Pump();

            Assert.IsFalse(items.IsEditingItem);
            Assert.AreEqual(0, changes);
            AssertSelected("A2");
            Assert.AreEqual(1, _view.IndexOf(_items[1]));
        }

        [TestMethod]
        public void EditingTheGameName_MovesTheRecordAndKeepsItSelected()
        {
            _grid.SelectedItem = _items[0];

            IEditableCollectionView items = _grid.Items;
            items.EditItem(_items[0]);
            _items[0].GameName = "Game B";
            items.CommitEdit();
            Pump();

            AssertSelected("A1");
            CollectionAssert.AreEqual(new[] { 1, 3, 1 },
                _view.Groups.Cast<CollectionViewGroup>().Select(group => group.ItemCount).ToArray());
        }

        // What the commands read: the list of the grid and the ordered one.
        private void AssertSelected(params string[] names)
        {
            CollectionAssert.AreEquivalent(names, _grid.SelectedItems.Cast<Item>().Select(item => item.Name).ToArray());
            CollectionAssert.AreEquivalent(names,
                (_grid.SelectedItemsList?.Cast<Item>() ?? []).Select(item => item.Name).ToArray());
        }

        private static void Pump()
            => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

        private sealed class Item(string name, string gameName)
        {
            public string Name { get; } = name;

            public string GameName { get; set; } = gameName;
        }
    }
}
