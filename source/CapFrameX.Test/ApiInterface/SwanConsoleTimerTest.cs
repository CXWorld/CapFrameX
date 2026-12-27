using CapFrameX.Remote;
using EmbedIO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Swan;
using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace CapFrameX.Test.ApiInterface
{
    /// <summary>
    /// The web server library starts a timer for console output, 15 ms for the rest of the process.
    /// The app has no console, so the host of the web server stops it: it cost about 1 % of a CPU core.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class SwanConsoleTimerTest
    {
        private const int PeriodMs = 15;

        [TestCleanup]
        public void LeaveTheTimerAsTheAppDoes()
        {
            if (Terminal.IsConsolePresent)
                SwanConsoleTimer.Find()?.Resume(PeriodMs);
            else
                SwanConsoleTimer.Find()?.Pause();
        }

        [TestMethod]
        public void TheLibraryStillHasTheTimer()
            => Assert.IsNotNull(SwanConsoleTimer.Find(),
                $"Swan.Terminal has no timer field '{SwanConsoleTimer.TimerFieldName}' any more. Check with the new version whether an idle web server still wakes up every 15 ms.");

        [TestMethod]
        public void WithoutAConsoleTheTimerStops()
        {
            SwanConsoleTimer.Find().Resume(PeriodMs);
            Assert.IsTrue(TimerRuns(), "The timer did not run before.");

            Assert.IsTrue(SwanConsoleTimer.Stop(isConsolePresent: false));

            Assert.IsFalse(TimerRuns());
        }

        [TestMethod]
        public void WithAConsoleTheTimerKeepsRunning()
        {
            SwanConsoleTimer.Find().Resume(PeriodMs);

            Assert.IsFalse(SwanConsoleTimer.Stop(isConsolePresent: true));

            Assert.IsTrue(TimerRuns());
        }

        [TestMethod]
        public async Task TheHostStopsTheTimerBeforeItCreatesTheServer()
        {
            SwanConsoleTimer.Find().Resume(PeriodMs);
            bool? runsAtCreation = null;
            var server = new Mock<IWebServer>();
            server.Setup(s => s.RunAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            using var host = new EmbeddedWebServerHost(_ =>
            {
                runsAtCreation = TimerRuns();
                return server.Object;
            }, null);

            await host.RunAsync();

            // A test host with a console window keeps the timer, as the app would.
            Assert.AreEqual(Terminal.IsConsolePresent, runsAtCreation);
        }

        /// <summary>
        /// Every run of the timer sets OutputDone while the queue is empty. A running timer does so in
        /// each window; a message of another web server may do it in one of them.
        /// </summary>
        private static bool TimerRuns()
        {
            var outputDone = (ManualResetEventSlim)typeof(Terminal)
                .GetField("OutputDone", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            for (var window = 0; window < 4; window++)
            {
                outputDone.Reset();
                if (!outputDone.Wait(TimeSpan.FromMilliseconds(250)))
                    return false;
            }

            return true;
        }
    }
}
