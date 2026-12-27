using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using CapFrameX.Contracts.Data;
using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.ViewModel
{
    [TestClass]
    public class StateViewModelAdapterStatusTest
    {
        // Switching the graphics adapter asks for the status again. The running update may have read
        // the former adapter already, so the request must not get lost.
        [TestMethod]
        public void ARefreshDuringARunningOne_FollowsIt()
        {
            using var started = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            int updates = 0;
            var systemInfo = new Mock<ISystemInfo>();
            systemInfo.Setup(info => info.SetSystemInfosStatus()).Callback(() =>
            {
                Interlocked.Increment(ref updates);
                started.Set();
                release.Wait(TimeSpan.FromSeconds(4));
            });
            var bar = (StateViewModel)RuntimeHelpers.GetUninitializedObject(typeof(StateViewModel));
            typeof(StateViewModel).GetField("_systemInfo", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(bar, systemInfo.Object);

            bar.RefreshSystemInfo();
            Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(4)));
            bar.RefreshSystemInfo();
            bar.RefreshSystemInfo();
            Assert.AreEqual(1, Volatile.Read(ref updates));
            release.Set();

            Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref updates) == 2, TimeSpan.FromSeconds(4)));
            Assert.IsFalse(SpinWait.SpinUntil(() => Volatile.Read(ref updates) > 2, TimeSpan.FromMilliseconds(200)));
        }
    }
}
