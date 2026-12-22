using CapFrameX.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;

namespace CapFrameX.Test.Data
{
    [TestClass]
    public class AtomicTimeTest
    {
        [TestMethod]
        public void AServerThatAcceptsAndNeverAnswers_NeitherBlocksTheQueryNorKeepsTheProcessAlive()
        {
            // A time another test already got would end the query before it connects.
            var currentTime = typeof(AtomicTime).GetField("_currentAtomicTime", BindingFlags.NonPublic | BindingFlags.Static);
            var previousTime = currentTime.GetValue(null);
            currentTime.SetValue(null, DateTime.MinValue);

            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var countdown = new Countdown(1);

                var query = AtomicTime.StartServerQuery("127.0.0.1", port, countdown);

                Assert.IsTrue(query.IsBackground, "A query thread must not keep CapFrameX alive after its exit.");
                Assert.IsTrue(query.Join(AtomicTime.ServerTimeoutMs + 5000), "The query waited for the silent server without a timeout.");
                countdown.Wait();
            }
            finally
            {
                listener.Stop();
                currentTime.SetValue(null, previousTime);
            }
        }
    }
}
