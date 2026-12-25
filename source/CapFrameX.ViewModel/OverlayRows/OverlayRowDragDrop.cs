using CapFrameX.Contracts.Localization;
using CapFrameX.Contracts.Overlay;
using GongSolutions.Wpf.DragDrop;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace CapFrameX.ViewModel.OverlayRows
{
    /// <summary>What is being dragged: a value, one or several rows, or a block of rows.</summary>
    public sealed class OverlayRowDrag
    {
        private OverlayRowDrag(string text) => Text = text;

        /// <summary>Shown at the mouse: the name of what is dragged, or the number of rows.</summary>
        public string Text { get; }

        internal IReadOnlyList<IOverlayEntry> Values { get; private init; }

        /// <summary>The dragged rows, null for a value.</summary>
        internal IReadOnlyList<OverlayRowItem> Rows { get; private init; }

        internal bool IsBlock { get; private init; }

        /// <summary>One row can join another one. Several would pile up in it, so they only go between rows.</summary>
        internal bool CanJoin => Rows == null || (Rows.Count == 1 && !IsBlock);

        internal static OverlayRowDrag ForValue(IOverlayEntry entry, string label) => new(label) { Values = new[] { entry } };

        internal static OverlayRowDrag ForRows(IReadOnlyList<OverlayRowItem> rows, bool isBlock = false) => new(GetText(rows))
        {
            Rows = rows,
            IsBlock = isBlock,
            Values = rows.SelectMany(row => row.Row.Entries).ToList()
        };

        internal static OverlayRowDrag ForBlock(IReadOnlyList<OverlayRowItem> rows) => ForRows(rows, isBlock: true);

        private static string GetText(IReadOnlyList<OverlayRowItem> rows)
            => rows.Count > 1 ? CxLang.Format("OverlayRows_DragRows", rows.Count)
                : string.IsNullOrWhiteSpace(rows[0].Label) ? rows[0].Values[0].Label : rows[0].Label;
    }

    /// <summary>Rows, single values and values of the catalog can be dragged; empty lines and headers cannot.</summary>
    public sealed class OverlayRowDragHandler : DefaultDragHandler
    {
        private readonly OverlayRowEditor _editor;

        internal OverlayRowDragHandler(OverlayRowEditor editor) => _editor = editor;

        public override bool CanStartDrag(IDragInfo dragInfo) => dragInfo?.SourceItem switch
        {
            OverlayRowItem or OverlayValueItem => true,
            OverlayCatalogItem item => item.IsValue && item.CanToggle,
            _ => false
        };

        public override void StartDrag(IDragInfo dragInfo)
        {
            dragInfo.Data = _editor.BeginDrag(dragInfo.SourceItem);
            dragInfo.Effects = dragInfo.Data == null ? DragDropEffects.None : DragDropEffects.Move;
        }

        // Called after a drop and after Esc alike.
        public override void DragDropOperationFinished(DragDropEffects operationResult, IDragInfo dragInfo) => _editor.EndDrag();

        public override void DragCancelled() => _editor.EndDrag();
    }

    /// <summary>
    /// Drops on the list "In overlay". On the middle of a row a value or a single row joins it, in front
    /// of the value below the mouse. Everywhere else the drop goes between rows and empty lines.
    /// </summary>
    public sealed class OverlayRowDropHandler : IDropTarget
    {
        private readonly OverlayRowEditor _editor;
        private OverlayRowItem _markedRow;

        internal OverlayRowDropHandler(OverlayRowEditor editor) => _editor = editor;

        void IDropTarget.DragOver(IDropInfo dropInfo)
        {
            if (dropInfo?.Data is not OverlayRowDrag drag)
                return;

            dropInfo.Effects = DragDropEffects.Move;
            if (GetJoinedRow(dropInfo, drag) is OverlayRowItem row)
            {
                Mark(row, GetValueIndex(dropInfo));
                dropInfo.DropTargetAdorner = null;
            }
            else
            {
                ClearMarks();
                dropInfo.DropTargetAdorner = DropTargetAdorners.Insert;
            }
        }

        void IDropTarget.DragLeave(IDropInfo dropInfo) => ClearMarks();

        void IDropTarget.Drop(IDropInfo dropInfo)
        {
            ClearMarks();
            if (dropInfo?.Data is not OverlayRowDrag drag)
                return;

            if (GetJoinedRow(dropInfo, drag) is OverlayRowItem row)
                _editor.AddToRow(drag.Values, row, GetValueIndex(dropInfo));
            else if (drag.IsBlock)
                _editor.MoveBlock(drag.Rows[0], dropInfo.InsertIndex);
            else if (drag.Rows != null)
                _editor.MoveRows(drag.Rows, dropInfo.InsertIndex);
            else
                _editor.AddAsRow(drag.Values, dropInfo.InsertIndex);
        }

        internal void ClearMarks() => Mark(null, 0);

        private static OverlayRowItem GetJoinedRow(IDropInfo dropInfo, OverlayRowDrag drag)
            => drag.CanJoin && dropInfo.TargetItem is OverlayRowItem row
                && IsOnMiddle(dropInfo)
                && !row.Row.Entries.All(drag.Values.Contains)
                && OverlayRowOperations.CanAddToRow(drag.Values, row.Row) ? row : null;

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
            for (int i = 0; i < row.Values.Count; i++)
            {
                row.Values[i].IsInsertBefore = i == valueIndex;
                row.Values[i].IsInsertAfter = i == row.Values.Count - 1 && i < valueIndex;
            }
        }
    }
}
