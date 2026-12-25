using CapFrameX.Contracts.Overlay;
using GongSolutions.Wpf.DragDrop;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace CapFrameX.ViewModel.OverlayRows
{
    /// <summary>Rows, single values and values of the catalog can be dragged; empty lines and headers cannot.</summary>
    public sealed class OverlayRowDragHandler : DefaultDragHandler
    {
        public override bool CanStartDrag(IDragInfo dragInfo) => OverlayRowDropHandler.GetValues(dragInfo?.SourceItem).Count > 0;
    }

    /// <summary>
    /// Drops on the list "In overlay". On the middle of a row the values join it, in front of the value
    /// below the mouse; near the edges of a row and on an empty line they become a row there.
    /// </summary>
    public sealed class OverlayRowDropHandler : IDropTarget
    {
        private readonly OverlayRowEditor _editor;
        private OverlayRowItem _markedRow;

        internal OverlayRowDropHandler(OverlayRowEditor editor) => _editor = editor;

        void IDropTarget.DragOver(IDropInfo dropInfo)
        {
            var values = GetValues(dropInfo?.Data);
            if (values.Count == 0)
                return;

            dropInfo.Effects = DragDropEffects.Move;
            if (GetJoinedRow(dropInfo, values) is OverlayRowItem row)
            {
                Mark(row, GetValueIndex(dropInfo));
                dropInfo.DropTargetAdorner = null;
            }
            else
            {
                Mark(null, 0);
                dropInfo.DropTargetAdorner = DropTargetAdorners.Insert;
            }
        }

        void IDropTarget.DragLeave(IDropInfo dropInfo) => Mark(null, 0);

        void IDropTarget.Drop(IDropInfo dropInfo)
        {
            Mark(null, 0);
            var values = GetValues(dropInfo?.Data);
            if (values.Count == 0)
                return;

            if (GetJoinedRow(dropInfo, values) is OverlayRowItem row)
                _editor.AddToRow(values, row, GetValueIndex(dropInfo));
            else
                _editor.AddAsRow(values, OverlayRowPosition.FromListIndex(_editor.Rows, dropInfo.InsertIndex));
        }

        internal static IReadOnlyList<IOverlayEntry> GetValues(object data) => data switch
        {
            OverlayRowItem row => row.Row.Entries,
            OverlayValueItem value => new[] { value.Entry },
            OverlayCatalogItem { IsValue: true, CanToggle: true } item => item.Entries,
            _ => Array.Empty<IOverlayEntry>()
        };

        private static OverlayRowItem GetJoinedRow(IDropInfo dropInfo, IReadOnlyList<IOverlayEntry> values)
            => dropInfo.TargetItem is OverlayRowItem row
                && IsOnMiddle(dropInfo)
                && !row.Row.Entries.All(values.Contains)
                && OverlayRowOperations.CanAddToRow(values, row.Row) ? row : null;

        // The library reports TargetItemCenter for tree view items only. A quarter of the height at
        // both edges is left for dropping between rows.
        private static bool IsOnMiddle(IDropInfo dropInfo)
        {
            if (dropInfo.VisualTargetItem is not FrameworkElement item || dropInfo.VisualTarget == null)
                return false;
            double share = dropInfo.VisualTarget.TranslatePoint(dropInfo.DropPosition, item).Y / item.ActualHeight;
            return share > 0.25 && share < 0.75;
        }

        // The number of values whose middle is left of the mouse.
        private static int GetValueIndex(IDropInfo dropInfo)
            => FindValues(dropInfo.VisualTargetItem)
                .Count(element => element.TranslatePoint(new Point(element.ActualWidth / 2, 0), dropInfo.VisualTarget).X < dropInfo.DropPosition.X);

        // The outermost element of each value.
        private static IEnumerable<FrameworkElement> FindValues(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is FrameworkElement { DataContext: OverlayValueItem } element)
                {
                    yield return element;
                    continue;
                }

                foreach (var nested in FindValues(child))
                    yield return nested;
            }
        }

        private void Mark(OverlayRowItem row, int valueIndex)
        {
            if (_markedRow != null && _markedRow != row)
                SetMarks(_markedRow, -1);
            _markedRow = row;
            if (row != null)
                SetMarks(row, valueIndex);
        }

        private static void SetMarks(OverlayRowItem row, int valueIndex)
        {
            row.IsDropTarget = valueIndex >= 0;
            row.IsDropAtEnd = valueIndex >= row.Values.Count;
            for (int i = 0; i < row.Values.Count; i++)
                row.Values[i].IsInsertBefore = i == valueIndex;
        }
    }
}
