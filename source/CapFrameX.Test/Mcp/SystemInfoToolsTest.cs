using CapFrameX.Contracts.Data;
using CapFrameX.Mcp.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.Mcp
{
    [TestClass]
    public class SystemInfoToolsTest
    {
        [TestMethod]
        [DataRow(EResizableBarStatus.NotApplicable, ESystemInfoTertiaryStatus.Error, "notApplicable", "notApplicable")]
        [DataRow(EResizableBarStatus.Enabled, ESystemInfoTertiaryStatus.Enabled, "enabled", "enabled")]
        [DataRow(EResizableBarStatus.Unknown, ESystemInfoTertiaryStatus.Error, "unknown", "unknown")]
        public void ResizableBar_IsOneAnswerWithItsParts(EResizableBarStatus status, ESystemInfoTertiaryStatus part, string answer, string partText)
        {
            var systemInfo = new Mock<ISystemInfo>();
            systemInfo.SetupGet(info => info.ResizableBarStatus).Returns(status);
            systemInfo.SetupGet(info => info.ResizableBarHardwareStatus).Returns(part);
            systemInfo.SetupGet(info => info.ResizableBarD3DStatus).Returns(part);
            systemInfo.SetupGet(info => info.ResizableBarVulkanStatus).Returns(part);

            var system = new SystemInfoTools(systemInfo.Object).GetCurrentSystem();

            Assert.AreEqual(answer, system.ResizableBar);
            Assert.AreEqual(partText, system.ResizableBarHardware);
            Assert.AreEqual(partText, system.ResizableBarD3D);
            Assert.AreEqual(partText, system.ResizableBarVulkan);
        }
    }
}
