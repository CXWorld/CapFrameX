using CapFrameX;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Threading;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// A second start looked for the main window of the running CapFrameX from outside. It found the
    /// overlay window instead, or none at all while CapFrameX was in the tray.
    /// </summary>
    [TestClass]
    public class InstanceActivationTest
    {
        private readonly string _name = "cfx-test-" + Guid.NewGuid().ToString("N");

        [TestMethod]
        public void WithoutARunningInstance_NobodyIsAsked()
        {
            Assert.IsFalse(InstanceActivation.RequestFromRunningInstance(_name));
        }

        [TestMethod]
        public void EveryRequest_ReachesTheRunningInstance()
        {
            using var requested = new AutoResetEvent(false);
            using var activation = new InstanceActivation(_name);
            activation.Listen(() => requested.Set());

            for (int i = 0; i < 2; i++)
            {
                Assert.IsTrue(InstanceActivation.RequestFromRunningInstance(_name));
                Assert.IsTrue(requested.WaitOne(5000));
            }
        }

        [TestMethod]
        public void ARequestDuringTheStartup_IsAnsweredOnceTheWindowIsThere()
        {
            using var requested = new AutoResetEvent(false);
            using var activation = new InstanceActivation(_name);

            Assert.IsTrue(InstanceActivation.RequestFromRunningInstance(_name));
            activation.Listen(() => requested.Set());

            Assert.IsTrue(requested.WaitOne(5000));
        }

        [TestMethod]
        public void AfterTheExit_NobodyIsAsked()
        {
            var activation = new InstanceActivation(_name);
            activation.Listen(() => { });
            activation.Dispose();

            Assert.IsFalse(InstanceActivation.RequestFromRunningInstance(_name));
        }
    }
}
