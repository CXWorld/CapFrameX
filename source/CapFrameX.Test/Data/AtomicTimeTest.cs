using CapFrameX.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Net;
using System.Net.Sockets;

namespace CapFrameX.Test.Data
{
    [TestClass]
    public class AtomicTimeTest
    {
        [TestMethod]
        public void AServerThatAcceptsAndNeverAnswers_NeitherBlocksTheQueryNorKeepsTheProcessAlive()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var countdown = new Countdown(1);

                var query = AtomicTime.StartServerQuery("127.0.0.1", port, countdown);
                using var silentConnection = listener.AcceptTcpClient();

                Assert.IsTrue(query.IsBackground, "A query thread must not keep CapFrameX alive after its exit.");
                Assert.IsTrue(query.Join(AtomicTime.ServerTimeoutMs + 5000), "The query waited for the silent server without a timeout.");
                countdown.Wait();
            }
            finally
            {
                listener.Stop();
            }
        }
    }
}
