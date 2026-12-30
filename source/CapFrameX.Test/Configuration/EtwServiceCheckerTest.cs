using CapFrameX.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.ServiceProcess;

namespace CapFrameX.Test.Configuration
{
    [TestClass]
    public class EtwServiceCheckerTest
    {
        [TestMethod]
        public void ASession_IsFoundByItsName()
        {
            // Windows runs it from the start on; without rights to it the answer is "access denied".
            Assert.IsTrue(EtwSession.Exists("Eventlog-Security"));
            Assert.IsFalse(EtwSession.Exists("CfxTest-" + Guid.NewGuid().ToString("N")));
        }

        [TestMethod]
        public void ASessionThatIsNotThere_HasNoLostEvents()
        {
            Assert.IsNull(EtwSession.GetLostEvents("CfxTest-" + Guid.NewGuid().ToString("N")));
        }

        [TestMethod]
        public void ASessionThatIsNotThere_CountsAsEnded()
        {
            Assert.IsTrue(EtwSession.End("CfxTest-" + Guid.NewGuid().ToString("N")));
        }

        [TestMethod]
        public void OnlyAnInstalledServiceThatDoesNotRun_IsStopped()
        {
            var services = ServiceController.GetServices();
            string running = services.First(service => service.Status == ServiceControllerStatus.Running).ServiceName;
            string stopped = services.First(service => service.Status == ServiceControllerStatus.Stopped).ServiceName;

            Assert.IsFalse(EtwServiceChecker.IsServiceStopped(running), running);
            Assert.IsTrue(EtwServiceChecker.IsServiceStopped(stopped), stopped);
            Assert.IsFalse(EtwServiceChecker.IsServiceStopped("CfxTest-" + Guid.NewGuid().ToString("N")));
        }
    }
}
