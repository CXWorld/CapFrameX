using CapFrameX.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Reactive.Concurrency;

namespace CapFrameX.Test.Data
{
    /// <summary>
    /// On 2026-12-29 a crashed service of Intel left its trace session behind, and no PresentMon got a frame until the
    /// session was ended. Windows dropped thousands of PresentMon's events per second meanwhile.
    /// </summary>
    [TestClass]
    public class FrameDeliveryMonitorTest
    {
        private readonly HistoricalScheduler _clock = new HistoricalScheduler();
        private FrameDeliveryMonitor _monitor;
        private uint? _lostEvents = 0;
        private bool _isSessionOrphaned;
        private bool _canEndSession = true;
        private int _lookups;

        [TestInitialize]
        public void Setup()
        {
            _monitor = new FrameDeliveryMonitor(() => _lostEvents, IsSessionOrphaned, EndSession, _clock);
            Check(lost: 0);
        }

        [TestCleanup]
        public void Cleanup() => _monitor.Dispose();

        [TestMethod]
        public void LostEventsBesideAnOrphanedSession_AreABlockade()
        {
            _isSessionOrphaned = true;

            Check(lost: 5000);
            Assert.IsFalse(_monitor.IsBlocked, "One bad moment is no blockade.");
            Check(lost: 5000);

            Assert.IsTrue(_monitor.IsBlocked);
        }

        // A very fast game can lose events, too.
        [TestMethod]
        public void LostEventsAlone_AreNoBlockade()
        {
            Check(lost: 5000, count: 10);

            Assert.IsFalse(_monitor.IsBlocked);
        }

        // It blocks nothing before its buffers are full, or another program of Intel reads it.
        [TestMethod]
        public void AnOrphanedSessionAlone_IsNoBlockade()
        {
            _isSessionOrphaned = true;

            Check(lost: 0, count: 10);

            Assert.IsFalse(_monitor.IsBlocked);
            Assert.AreEqual(0, _lookups, "The service and the session were looked up without need.");
        }

        [TestMethod]
        public void WithoutLostEvents_TheBlockadeEnds()
        {
            StartBlockade();

            Check(lost: 0);
            Assert.IsTrue(_monitor.IsBlocked, "One quiet moment does not end it: maybe nothing was drawn.");
            Check(lost: 0);

            Assert.IsFalse(_monitor.IsBlocked);
        }

        [TestMethod]
        public void EndingTheSession_EndsTheBlockadeAtOnce()
        {
            StartBlockade();

            Assert.IsTrue(_monitor.EndBlockingSession());

            Assert.IsFalse(_monitor.IsBlocked);
            Check(lost: 0, count: 10);
            Assert.IsFalse(_monitor.IsBlocked);
        }

        [TestMethod]
        public void ASessionThatCannotBeEnded_StaysABlockade()
        {
            StartBlockade();
            _canEndSession = false;

            Assert.IsFalse(_monitor.EndBlockingSession());

            Assert.IsTrue(_monitor.IsBlocked);
        }

        // Windows restarted the service, or somebody else ended the session.
        [TestMethod]
        public void ASessionThatIsNoLongerOrphaned_IsNoBlockade()
        {
            StartBlockade();

            _isSessionOrphaned = false;
            Check(lost: 0, count: 2);

            Assert.IsFalse(_monitor.IsBlocked);
        }

        // A restarted PresentMon counts from zero again, and while it is away there is no number at all.
        [TestMethod]
        public void ARestartOfPresentMon_IsNoLossAndNoError()
        {
            _isSessionOrphaned = true;
            _lostEvents = 100000;
            Check(lost: 0);

            _lostEvents = null;
            Check(lost: 0);
            _lostEvents = 0;
            Check(lost: 0);
            Assert.IsFalse(_monitor.IsBlocked);

            Check(lost: 5000, count: 2);
            Assert.IsTrue(_monitor.IsBlocked);
        }

        [TestMethod]
        public void AFailedLookup_DoesNotEndTheChecks()
        {
            int lookups = 0;
            using var monitor = new FrameDeliveryMonitor(() => _lostEvents,
                () => ++lookups == 1 ? throw new InvalidOperationException() : true, EndSession, _clock);

            Check(lost: 5000, count: 3);
            Assert.IsFalse(monitor.IsBlocked);
            Check(lost: 5000);

            Assert.IsTrue(monitor.IsBlocked);
        }

        private void StartBlockade()
        {
            _isSessionOrphaned = true;
            Check(lost: 5000, count: 2);
            Assert.IsTrue(_monitor.IsBlocked);
        }

        private bool IsSessionOrphaned()
        {
            _lookups++;
            return _isSessionOrphaned;
        }

        private bool EndSession()
        {
            if (_canEndSession)
                _isSessionOrphaned = false;
            return _canEndSession;
        }

        private void Check(uint lost, int count = 1)
        {
            for (int i = 0; i < count; i++)
            {
                _lostEvents += lost;
                _clock.AdvanceBy(FrameDeliveryMonitor.CheckInterval);
            }
        }
    }
}
