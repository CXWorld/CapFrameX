using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace CapFrameX.ViewModel
{
    internal static class OverlayEntryReorder
    {
        internal static void ApplyOrder<T>(
            ObservableCollection<T> items,
            IReadOnlyList<T> reorderedItems,
            Action<int, int> moveMirror)
        {
            if (items == null)
                throw new ArgumentNullException(nameof(items));
            if (reorderedItems == null)
                throw new ArgumentNullException(nameof(reorderedItems));
            if (items.Count != reorderedItems.Count)
                throw new ArgumentException("The reordered list must contain all current items.", nameof(reorderedItems));

            for (int targetIndex = 0; targetIndex < reorderedItems.Count; targetIndex++)
            {
                int sourceIndex = items.IndexOf(reorderedItems[targetIndex]);
                if (sourceIndex < 0)
                    throw new ArgumentException("The reordered list contains an unknown item.", nameof(reorderedItems));
                if (sourceIndex == targetIndex)
                    continue;

                moveMirror?.Invoke(sourceIndex, targetIndex);
                items.Move(sourceIndex, targetIndex);
            }
        }
    }
}
