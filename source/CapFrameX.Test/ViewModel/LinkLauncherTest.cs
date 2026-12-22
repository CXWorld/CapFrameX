using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.ViewModel
{
    [TestClass]
    public class LinkLauncherTest
    {
        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("capframex.com")]
        [DataRow("http://example.invalid/")]
        [DataRow("file:///C:/Windows/System32/calc.exe")]
        [DataRow(@"C:\Windows\System32\calc.exe")]
        [DataRow(@"\\host\share\setup.exe")]
        [DataRow("search-ms:query=x")]
        public void OnlyHttpsAddressesReachTheShell(string url)
        {
            Assert.IsFalse(LinkLauncher.TryGetWebAddress(url, out _));
        }

        [TestMethod]
        public void AnAddressKeepsItsQuery()
        {
            const string url = "https://example.invalid/authorize?scope=openid%20profile&redirect_uri=http%3A%2F%2F127.0.0.1%3A5000%2F&state=a,b";

            Assert.IsTrue(LinkLauncher.TryGetWebAddress(url, out string address));
            Assert.AreEqual(url, address);
        }
    }
}
