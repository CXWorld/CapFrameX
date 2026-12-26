using System.Reactive.Subjects;

namespace CapFrameX.Monitoring.Contracts
{
    public interface IProcessService
    {
        ISubject<int> ProcessIdStream { get; }

        /// <summary>
        /// Number of entries in the capture process list. Unlike <see cref="ProcessIdStream"/>,
        /// which stays 0 while several processes are detected and none is selected, this tells
        /// whether anything was detected at all.
        /// </summary>
        ISubject<int> ProcessCountStream { get; }

        /// <summary>
        /// The overlay preview CapFrameX started, 0 without one. The user opened it to see the overlay
        /// in it, so the automatic target selection prefers it.
        /// </summary>
        int PreviewProcessId { get; set; }
    }
}
