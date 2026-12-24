using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Data;

namespace CapFrameX.View.Controls
{
    /// <summary>
    /// A view that keeps an edited item selected while it is grouped. A grouped
    /// <see cref="ListCollectionView"/> removes and adds the item at the end of an edit, which
    /// deselects it. This one reports a reset instead, which keeps the selection.
    /// </summary>
    public class RecordListCollectionView : ListCollectionView, IEditableCollectionView
    {
        private bool _isCommittingEdit;
        private bool _hasChanged;

        public RecordListCollectionView(IList list) : base(list)
        {
        }

        void IEditableCollectionView.CommitEdit()
        {
            _isCommittingEdit = true;
            _hasChanged = false;
            try
            {
                CommitEdit();
            }
            finally
            {
                _isCommittingEdit = false;
            }

            if (_hasChanged)
                OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }

        protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs args)
        {
            if (_isCommittingEdit)
                _hasChanged = true;
            else
                base.OnCollectionChanged(args);
        }
    }
}
