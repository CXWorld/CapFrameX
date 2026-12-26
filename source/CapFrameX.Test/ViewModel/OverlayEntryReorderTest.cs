using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.ViewModel
{
    [TestClass]
    public class OverlayEntryReorderTest
    {
        [TestMethod]
        public void ApplyOrder_UsesMoveNotificationsAndKeepsMirrorInSync()
        {
            var items = new ObservableCollection<string>(new[] { "A", "B", "C", "D" });
            var mirror = items.ToList();
            var collectionChanges = new List<NotifyCollectionChangedAction>();
            items.CollectionChanged += (_, args) => collectionChanges.Add(args.Action);

            var reorderedItems = new[] { "C", "A", "D", "B" };
            OverlayEntryReorder.ApplyOrder(
                items,
                reorderedItems,
                (sourceIndex, targetIndex) => Move(mirror, sourceIndex, targetIndex));

            CollectionAssert.AreEqual(reorderedItems, items.ToArray());
            CollectionAssert.AreEqual(reorderedItems, mirror.ToArray());
            Assert.IsTrue(collectionChanges.Count > 0);
            Assert.IsTrue(collectionChanges.All(action => action == NotifyCollectionChangedAction.Move),
                "Reordering must not reset the collection because that loses the viewport and selection.");
        }

        private static void Move<T>(IList<T> items, int sourceIndex, int targetIndex)
        {
            T item = items[sourceIndex];
            items.RemoveAt(sourceIndex);
            items.Insert(targetIndex, item);
        }
    }
}
