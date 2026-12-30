using CapFrameX.Configuration;
using Serilog;
using System;
using System.Reactive.Concurrency;
using System.Reactive.Linq;

namespace CapFrameX.Data
{
    /// <summary>
    /// Notices that PresentMon gets no frames because the orphaned trace session of Intel's service blocks it
    /// (<see cref="EtwServiceChecker.IsIntelSessionOrphaned"/>). The sign is that Windows drops the events of PresentMon.
    /// Missing frames are none: maybe nothing is drawn, and a few still get through a blockade. The session alone is none
    /// either: it blocks nothing before its buffers are full.
    /// </summary>
    public sealed class FrameDeliveryMonitor : IDisposable
    {
        internal static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(5);

        /// <summary>Checks in a row that decide, for the start of a blockade as for its end.</summary>
        internal const int DecidingChecks = 2;

        private readonly Func<uint?> _getLostEvents;
        private readonly Func<bool> _isSessionOrphaned;
        private readonly Func<bool> _endSession;
        private readonly object _checkLock = new object();
        private readonly IDisposable _checks;

        private uint? _lostEvents;
        private int _differingChecks;
        private volatile bool _isBlocked;

        public FrameDeliveryMonitor()
            : this(EtwServiceChecker.GetLostPresentMonEvents, EtwServiceChecker.IsIntelSessionOrphaned,
                EtwServiceChecker.EndOrphanedIntelSession, TaskPoolScheduler.Default)
        {
        }

        internal FrameDeliveryMonitor(Func<uint?> getLostEvents, Func<bool> isSessionOrphaned, Func<bool> endSession, IScheduler scheduler)
        {
            _getLostEvents = getLostEvents;
            _isSessionOrphaned = isSessionOrphaned;
            _endSession = endSession;
            _checks = Observable.Interval(CheckInterval, scheduler).Subscribe(_ => Check());
        }

        /// <summary>
        /// Whether the orphaned session keeps the frames away.
        /// </summary>
        public bool IsBlocked => _isBlocked;

        /// <summary>
        /// Ends the orphaned session. PresentMon needs no restart: the frames come at once, also those of a game that
        /// started during the blockade.
        /// </summary>
        /// <returns>False if the session is still there.</returns>
        public bool EndBlockingSession()
        {
            if (!_endSession())
                return false;

            lock (_checkLock)
            {
                _isBlocked = false;
                _differingChecks = 0;
            }

            return true;
        }

        public void Dispose() => _checks.Dispose();

        private void Check()
        {
            try
            {
                lock (_checkLock)
                {
                    uint? before = _lostEvents;
                    _lostEvents = _getLostEvents();
                    bool areEventsLost = _lostEvents > before;

                    _differingChecks = areEventsLost == _isBlocked ? 0 : _differingChecks + 1;
                    if (_differingChecks < DecidingChecks)
                        return;

                    // Looked up last: events get lost without the session as well, in a very fast game for example.
                    _isBlocked = areEventsLost && _isSessionOrphaned();
                    _differingChecks = 0;
                }
            }
            catch (Exception ex)
            {
                Log.Logger.Warning(ex, "The check for a blocking trace session failed");
            }
        }
    }
}
