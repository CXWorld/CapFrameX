using CapFrameX.Contracts.Data;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Subjects;
using System.Text;
using System.Threading.Tasks;

namespace CapFrameX.Data
{
    public class ApplicationState
    {
        public IList<IFileRecordInfo> SelectedRecords { get; set; }

        /// <summary>
        /// Whether the observed folder has no records. A page created later gets the current value too.
        /// </summary>
        public BehaviorSubject<bool> RecordListIsEmptyStream { get; } = new BehaviorSubject<bool>(false);
    }
}
