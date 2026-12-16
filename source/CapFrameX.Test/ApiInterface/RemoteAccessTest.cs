using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using CapFrameX.ApiInterface;
using CapFrameX.Mcp.Tools;
using CapFrameX.Remote;
using EmbedIO;
using EmbedIO.Actions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.ApiInterface
{
    /// <summary>
    /// The embedded web server listens on every interface and the app runs elevated. Until 2026-12-16
    /// it answered any caller with CORS "*", so a website in the user's browser, a page that rebinds its
    /// DNS name to 127.0.0.1 and any host on the network could use it.
    /// </summary>
    [TestClass]
    public class RemoteAccessTest
    {
        [TestMethod]
        public void OnlyLoopbackCallersUnlessTheNetworkIsAllowed()
        {
            var local = new RemoteAccessPolicy(allowNetwork: false, "GAMING-PC");
            var network = new RemoteAccessPolicy(allowNetwork: true, "GAMING-PC");

            Assert.IsTrue(local.IsCallerAllowed(IPAddress.Loopback));
            Assert.IsTrue(local.IsCallerAllowed(IPAddress.IPv6Loopback));
            Assert.IsFalse(local.IsCallerAllowed(IPAddress.Parse("192.168.1.20")));
            Assert.IsTrue(network.IsCallerAllowed(IPAddress.Parse("192.168.1.20")));
        }

        [TestMethod]
        public void TheHostHasToNameThisMachineOrAnAddress()
        {
            var policy = new RemoteAccessPolicy(allowNetwork: true, "GAMING-PC", "gaming-pc.local");

            foreach (var host in new[] { "localhost:1337", "127.0.0.1:1337", "[::1]:1337", "192.168.1.5:1337", "gaming-pc:1337", "GAMING-PC.local" })
                Assert.IsTrue(policy.IsHostAllowed(host), host);

            foreach (var host in new[] { "rebind.example.com:1337", "gaming-pc.example.com", "", null })
                Assert.IsFalse(policy.IsHostAllowed(host), host ?? "null");
        }

        [TestMethod]
        public void BrowserPagesOnlyFromThisMachineOrTheLocalNetwork()
        {
            var local = new RemoteAccessPolicy(allowNetwork: false, "GAMING-PC");
            var network = new RemoteAccessPolicy(allowNetwork: true, "GAMING-PC");

            Assert.IsTrue(local.IsOriginAllowed(null), "Clients that are no browser page send no Origin.");
            Assert.IsTrue(local.IsOriginAllowed("http://localhost:8080"));
            Assert.IsTrue(local.IsOriginAllowed("http://127.0.0.1:3000"));
            Assert.IsFalse(local.IsOriginAllowed("http://192.168.1.5"));
            Assert.IsTrue(network.IsOriginAllowed("http://192.168.1.5"));

            foreach (var origin in new[] { "https://example.com", "http://203.0.113.7", "null", "file://", "chrome-extension://abc" })
            {
                Assert.IsFalse(local.IsOriginAllowed(origin), origin);
                Assert.IsFalse(network.IsOriginAllowed(origin), origin);
            }
        }

        [TestMethod]
        public async Task TheGuardRefusesForeignOriginsAndNamesTheAllowedOrigin()
        {
            int port = FreePort();
            using var server = new WebServer(options => options.WithUrlPrefix($"http://127.0.0.1:{port}/").WithMode(HttpListenerMode.EmbedIO))
                .WithModule(new RemoteAccessGuardModule(new RemoteAccessPolicy(allowNetwork: false)))
                .WithModule(new ActionModule("/", HttpVerbs.Any, context => context.SendStringAsync("ok", "text/plain", System.Text.Encoding.UTF8)));
            using var stop = new CancellationTokenSource();
            _ = server.RunAsync(stop.Token);
            Assert.IsTrue(SpinWait.SpinUntil(() => server.State == WebServerState.Listening, TimeSpan.FromSeconds(10)));

            using var http = new HttpClient();
            string url = $"http://127.0.0.1:{port}/api/osd";

            using (var plain = await http.GetAsync(url))
                Assert.AreEqual(HttpStatusCode.OK, plain.StatusCode);

            using (var website = await Send(http, url, request => request.Headers.Add("Origin", "https://example.com")))
            {
                Assert.AreEqual(HttpStatusCode.Forbidden, website.StatusCode);
                Assert.IsFalse(website.Headers.Contains("Access-Control-Allow-Origin"));
            }

            using (var localPage = await Send(http, url, request => request.Headers.Add("Origin", "http://localhost:8080")))
            {
                Assert.AreEqual(HttpStatusCode.OK, localPage.StatusCode);
                CollectionAssert.AreEqual(new[] { "http://localhost:8080" }, new System.Collections.Generic.List<string>(localPage.Headers.GetValues("Access-Control-Allow-Origin")));
            }

            stop.Cancel();
        }

        [TestMethod]
        public void ARemoteCaptureMayOnlyWriteBelowTheCaptureRoot()
        {
            const string root = @"C:\Users\Player\Documents\CapFrameX\Captures";

            Assert.IsTrue(CaptureController.IsAllowedRecordDirectory(null, root));
            Assert.IsTrue(CaptureController.IsAllowedRecordDirectory(root, root));
            Assert.IsTrue(CaptureController.IsAllowedRecordDirectory(root + @"\Benchmarks", root));
            Assert.IsFalse(CaptureController.IsAllowedRecordDirectory(@"C:\Windows\System32", root));
            Assert.IsFalse(CaptureController.IsAllowedRecordDirectory(root + @"\..\..\Desktop", root));
            Assert.IsFalse(CaptureController.IsAllowedRecordDirectory(@"\\attacker\share", root));
            Assert.IsFalse(CaptureController.IsAllowedRecordDirectory("Captures", root));
        }

        [TestMethod]
        public void McpRecordIdsAreLocalFilesOnly()
        {
            Assert.IsTrue(McpRecordPath.IsLocal(@"C:\Captures\CapFrameX-game.exe-2026-12-16.json"));
            Assert.IsFalse(McpRecordPath.IsLocal(@"\\attacker\share\x.json"));
            Assert.IsFalse(McpRecordPath.IsLocal(@"\\?\C:\Captures\x.json"));
            Assert.IsFalse(McpRecordPath.IsLocal("//attacker/share/x.json"));
            Assert.IsFalse(McpRecordPath.IsLocal(@"Captures\x.json"));
            Assert.IsFalse(McpRecordPath.Exists(@"\\localhost\C$\Windows\win.ini"));
        }

        private static async Task<HttpResponseMessage> Send(HttpClient http, string url, Action<HttpRequestMessage> configure)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            configure(request);
            return await http.SendAsync(request);
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }
}
